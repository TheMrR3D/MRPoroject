using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

/// <summary>
/// The settings panel the user sees on their right: one entry for the skin take-apart, one for the
/// turbofan. Points with the right controller and pulls the trigger.
///
/// The buttons are colliders, not UGUI raycast targets on purpose: XR UI input needs an
/// EventSystem + XRUIInputModule + GraphicRaycaster, and every one of those is a place for the
/// panel to silently stop responding on device. A collider under the button image plus our own
/// short raycast has no such dependency and uses the same controller pose XRI already tracks.
/// </summary>
[DisallowMultipleComponent]
public class AircraftMenu : MonoBehaviour
{
    [Serializable]
    public class Entry
    {
        public AircraftMode mode;
        public Collider hitBox;
        public Image background;

        [NonSerialized] public Color idleColor;
        [NonSerialized] public Color hoverColor;
    }

    [Header("Wiring")]
    public Transform head;
    [Tooltip("Right controller transform from the XR rig - its pose is the aim ray.")]
    public Transform rayOrigin;
    [Tooltip("XR Origin. Only used if rayOrigin is missing: the aim ray then comes straight from " +
             "the tracked device pose, transformed by this rig.")]
    public Transform trackingOrigin;
    public AircraftViewMode viewMode;

    [Header("Placement")]
    [Tooltip("Keep the panel hanging in front of the user. OFF is the default: the panel is put " +
             "in place once, slightly above eye level, and then stays put in the room - looking " +
             "around no longer drags it along.")]
    public bool followHead = false;

    [Tooltip("How far in front of the user the fixed panel sits, in metres.")]
    public float fixedDistanceMeters = 0.80f;
    [Tooltip("How far above eye level the fixed panel sits, in metres.")]
    public float fixedHeightMeters = 0.34f;
    [Tooltip("Hang the panel again in front of the new viewpoint whenever the mode changes. The " +
             "modes teleport the rig, so a panel that stayed at the old spot would be left behind.")]
    public bool reanchorOnModeChange = true;

    [Tooltip("Earliest the panel may be placed. The headset reports the rig's start pose for the " +
             "first moment rather than where the user is really looking, so placing on frame one " +
             "parked the panel off to one side.")]
    public float placeDelaySeconds = 1.2f;

    [Tooltip("The head has to hold still for this long before the panel is placed, so the pose it " +
             "is measured from is the one the user is actually wearing the headset in.")]
    public float settleSeconds = 0.4f;

    [Tooltip("Head movement below this counts as holding still, in metres.")]
    public float settleMoveMeters = 0.03f;

    [Tooltip("Head rotation below this counts as holding still, in degrees.")]
    public float settleTurnDegrees = 8f;

    [Tooltip("Hard deadline: after this long the panel is placed regardless of head movement, so a " +
             "user who never stops moving still gets a menu.")]
    public float maxPlaceDelaySeconds = 6f;

    [Tooltip("Same idea after a subject switch, but short: the user is already wearing the headset, " +
             "so the panel only waits for the teleported rig to settle.")]
    public float reanchorDelaySeconds = 0.25f;

    [Tooltip("Only used when followHead is on.")]
    public float followDistanceMeters = 0.55f;
    [Tooltip("Only used when followHead is on.")]
    public float rightOffsetMeters = 0.20f;
    [Tooltip("Only used when followHead is on.")]
    public float downOffsetMeters = 0.03f;
    [Tooltip("Higher follows the head more tightly. Low values let the panel settle instead of " +
             "swimming after every small head turn.")]
    public float followSharpness = 6f;

    [Header("Aim")]
    public float rayLengthMeters = 4f;
    public XRNode hand = XRNode.RightHand;
    [Tooltip("Optional visual aim ray.")]
    public LineRenderer pointer;

    public Entry[] entries;

    /// <summary>
    /// True while the aim ray is on one of the buttons. Read by the overview's look-around so the
    /// trigger that presses a button never also spins the airframe.
    /// </summary>
    public bool IsPointingAtPanel => hovered != null;

    readonly List<InputDevice> devices = new List<InputDevice>();

    Entry hovered;
    RaycastHit hoverHit;
    bool wasPressed;
    bool placed;

    // The canvas is switched off until the panel has been placed, so the user never sees it hang at
    // the rig origin for the first couple of seconds.
    Canvas canvas;
    float startTime;
    float settleTimer;
    Vector3 settlePos;
    Quaternion settleRot;

    // Minimum wait before the next placement: placeDelaySeconds the first time, the much shorter
    // reanchorDelaySeconds after a subject switch.
    float waitSeconds;

    // The pose the fixed panel is pinned to. Kept so the panel can be put back if anything else in
    // the scene ever nudges it - "does not follow the head" has to be true without exceptions.
    Vector3 lockedPos;
    Quaternion lockedRot;
    bool locked;
    bool warnedDrift;

    void Awake()
    {
        // The builder usually wires the XR rig's own camera, which is not necessarily Camera.main
        // on this project's rig; falling back keeps the panel in front of the user either way.
        if (head == null)
        {
            var cam = Camera.main;
            if (cam != null) head = cam.transform;
        }

        if (entries != null)
        {
            foreach (var e in entries)
            {
                if (e == null || e.background == null) continue;
                e.idleColor = e.background.color;
                e.hoverColor = Color.Lerp(e.idleColor, Color.white, 0.35f);
                e.hoverColor.a = e.idleColor.a;
            }
        }

        if (pointer != null) pointer.enabled = false;

        canvas = GetComponent<Canvas>();
        if (canvas != null) canvas.enabled = false;
        startTime = Time.unscaledTime;
        waitSeconds = placeDelaySeconds;
        if (head != null)
        {
            settlePos = head.position;
            settleRot = head.rotation;
        }
    }

    void OnEnable()
    {
        if (viewMode != null) viewMode.ModeChanged += OnModeChanged;
    }

    void OnDisable()
    {
        if (viewMode != null) viewMode.ModeChanged -= OnModeChanged;
    }

    void LateUpdate()
    {
        if (!placed)
        {
            // Deliberately not on frame one: for the first moment the runtime still reports the
            // rig's start pose, so a panel placed that early hangs wherever the rig happened to
            // face. The canvas stays hidden until it is placed, so there is no jump to watch.
            if (!ReadyToPlace()) return;
            PlaceOnce();
            return;
        }

        // World-locked mode: once the panel is up it belongs to the room, so head turns and small
        // steps must not drag it around. Only the follow branch below keeps chasing the head.
        if (!followHead)
        {
            EnforceLock();
            return;
        }

        if (!TryFollowPose(out Vector3 pos, out Quaternion rot)) return;

        float k = 1f - Mathf.Exp(-followSharpness * Time.unscaledDeltaTime);
        transform.position = Vector3.Lerp(transform.position, pos, k);
        transform.rotation = Quaternion.Slerp(transform.rotation, rot, k);
    }

    /// <summary>
    /// True once the panel may be hung: past the minimum delay, and either the head has held still
    /// long enough to trust its pose or the hard deadline has passed. Unscaled time throughout, so a
    /// stopped clock can never leave the menu hidden for good.
    /// </summary>
    bool ReadyToPlace()
    {
        float elapsed = Time.unscaledTime - startTime;
        if (elapsed < waitSeconds) return false;
        if (elapsed >= maxPlaceDelaySeconds) return true;
        if (head == null) return true;

        settleTimer += Time.unscaledDeltaTime;
        if (settleTimer < settleSeconds) return false;

        bool still = Vector3.Distance(head.position, settlePos) <= settleMoveMeters &&
                     Quaternion.Angle(head.rotation, settleRot) <= settleTurnDegrees;

        settleTimer = 0f;
        settlePos = head.position;
        settleRot = head.rotation;
        return still;
    }

    /// <summary>
    /// Puts the panel where it should hang and marks it placed. Only the very first call (and any
    /// explicit <see cref="Reanchor"/>) does this in fixed mode, which is what keeps a world-locked
    /// panel from drifting with the headset.
    /// </summary>
    void PlaceOnce()
    {
        if (!TryTargetPose(out Vector3 pos, out Quaternion rot))
        {
            // No head pose at all (rig not wired the way this project expects). Show the panel where
            // the scene left it instead of leaving the user with no menu - a menu in the wrong place
            // beats no menu, and the log says so.
            placed = true;
            if (canvas != null) canvas.enabled = true;
            Debug.LogWarning("[AircraftMenu] no head pose - panel shown at its scene position");
            return;
        }

        transform.SetPositionAndRotation(pos, rot);
        placed = true;
        if (canvas != null) canvas.enabled = true;

        locked = !followHead;
        if (locked)
        {
            lockedPos = pos;
            lockedRot = rot;
            warnedDrift = false;
            Debug.Log($"[AircraftMenu] panel pinned at {pos.ToString("F3")} " +
                      $"({fixedDistanceMeters:F2} m ahead, {fixedHeightMeters:F2} m up) - it will " +
                      "not follow the head");
        }
    }

    /// <summary>
    /// Holds the panel on the pose it was pinned to. Nothing in this project moves it, so this only
    /// ever fires if some other component or a stale scene transform does - and then the log says so
    /// instead of the panel quietly sliding after the head.
    /// </summary>
    void EnforceLock()
    {
        if (!locked) return;

        float drift = Vector3.Distance(transform.position, lockedPos);
        if (drift < 0.001f && Quaternion.Angle(transform.rotation, lockedRot) < 0.1f) return;

        if (!warnedDrift)
        {
            warnedDrift = true;
            Debug.LogWarning($"[AircraftMenu] panel had drifted {drift:F3} m off its anchor - " +
                             "something else is moving it. Pinning it back.");
        }

        transform.SetPositionAndRotation(lockedPos, lockedRot);
    }

    void OnModeChanged(AircraftMode mode)
    {
        // Each mode teleports the rig to the part in a single frame. The panel follows the user to
        // the new spot, but only once the head has settled there: measuring the pose on the same
        // frame as the teleport hangs the panel where the user was a moment ago, and leaving it
        // where it was is worse - the rig has moved, so a world-locked panel ends up behind the
        // shoulder. That is exactly the "it jumped to my right rear" report.
        if (!reanchorOnModeChange) return;
        ScheduleReanchor();
    }

    /// <summary>
    /// Re-hangs the panel in front of the current head pose. Call it after a recentre or when the
    /// user walks away from where the panel was left.
    /// </summary>
    public void Reanchor()
    {
        placed = false;
        PlaceOnce();
    }

    /// <summary>
    /// Re-hangs the panel, but through the same "wait until the head is where it will stay" gate the
    /// first placement uses - only with a shorter minimum delay, because the user is already in the
    /// headset and looking at the part.
    /// </summary>
    void ScheduleReanchor()
    {
        placed = false;
        waitSeconds = reanchorDelaySeconds;
        startTime = Time.unscaledTime;
        settleTimer = 0f;
        if (head != null)
        {
            settlePos = head.position;
            settleRot = head.rotation;
        }
    }

    void Update()
    {
        // The canvas is off until the panel is placed: nothing on it may react before that, or a
        // trigger pull at the rig origin would press a button nobody can see.
        if (canvas != null && !canvas.enabled)
        {
            hovered = null;
            if (pointer != null && pointer.enabled) pointer.enabled = false;
            wasPressed = ReadTrigger();
            return;
        }

        hovered = FindHovered(out hoverHit);
        ApplyHighlight();
        UpdatePointer();

        bool pressed = ReadTrigger();
        if (pressed && !wasPressed && hovered != null) Activate(hovered);
        wasPressed = pressed;
    }

    bool TryTargetPose(out Vector3 pos, out Quaternion rot)
    {
        return followHead ? TryFollowPose(out pos, out rot) : TryFixedPose(out pos, out rot);
    }

    /// <summary>
    /// Fixed placement: hang the panel ahead of the user and clearly above eye level, tilted down
    /// towards the face so it reads like a sign mounted overhead. Evaluated against the head pose at
    /// the moment of placement only - the result is then frozen in world space.
    /// </summary>
    bool TryFixedPose(out Vector3 pos, out Quaternion rot)
    {
        pos = transform.position;
        rot = transform.rotation;

        if (head == null) return false;

        Vector3 fwd = FlattenedForward();
        pos = head.position + fwd * fixedDistanceMeters + Vector3.up * fixedHeightMeters;

        // Forward must point AWAY from the eye, not towards it. A world-space canvas is read from
        // its minus-Z side, so pointing the panel at the user makes every label come out mirrored;
        // this way the readable face is turned back at the user, tilted down by the height offset.
        Vector3 away = pos - head.position;
        rot = away.sqrMagnitude > 1e-6f
            ? Quaternion.LookRotation(away, Vector3.up)
            : Quaternion.LookRotation(fwd, Vector3.up);
        return true;
    }

    /// <summary>Head-relative follow pose, kept for rigs that want the panel glued to the view.</summary>
    bool TryFollowPose(out Vector3 pos, out Quaternion rot)
    {
        pos = transform.position;
        rot = transform.rotation;

        if (head == null) return false;

        Vector3 fwd = FlattenedForward();
        Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

        pos = head.position
              + fwd * followDistanceMeters
              + right * rightOffsetMeters
              - Vector3.up * downOffsetMeters;

        rot = Quaternion.LookRotation(pos - head.position, Vector3.up);
        return true;
    }

    /// <summary>Yaw-only head forward, so leaning or looking up never tips the panel placement.</summary>
    Vector3 FlattenedForward()
    {
        Vector3 fwd = head.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        return fwd.normalized;
    }

    Entry FindHovered(out RaycastHit hit)
    {
        hit = default;
        if (entries == null) return null;
        if (!TryGetRayPose(out Vector3 rayPosition, out Vector3 rayForward)) return null;

        var ray = new Ray(rayPosition, rayForward);

        Entry best = null;
        float bestDistance = float.MaxValue;

        foreach (var e in entries)
        {
            if (e == null || e.hitBox == null) continue;
            if (!e.hitBox.Raycast(ray, out RaycastHit h, rayLengthMeters)) continue;
            if (h.distance >= bestDistance) continue;
            bestDistance = h.distance;
            best = e;
            hit = h;
        }
        return best;
    }

    void ApplyHighlight()
    {
        if (entries == null) return;
        foreach (var e in entries)
        {
            if (e == null || e.background == null) continue;
            e.background.color = ReferenceEquals(e, hovered) ? e.hoverColor : e.idleColor;
        }
    }

    void UpdatePointer()
    {
        if (pointer == null) return;

        // Evaluated up front: the pose call must not sit behind a && and be skipped.
        bool hasPose = TryGetRayPose(out Vector3 rayPosition, out _);
        bool show = hovered != null && hasPose;
        if (pointer.enabled != show) pointer.enabled = show;
        if (!show) return;

        pointer.positionCount = 2;
        pointer.SetPosition(0, rayPosition);
        pointer.SetPosition(1, hoverHit.point);
    }

    /// <summary>
    /// Controller pose for the aim ray. Uses the rig's controller transform when it was wired at
    /// build time; otherwise reads the device pose directly, which keeps the panel usable even if
    /// the rig is laid out differently than the builder expected.
    /// </summary>
    bool TryGetRayPose(out Vector3 position, out Vector3 forward)
    {
        if (rayOrigin != null)
        {
            position = rayOrigin.position;
            forward = rayOrigin.forward;
            return true;
        }

        devices.Clear();
        InputDevices.GetDevicesAtXRNode(hand, devices);

        for (int i = 0; i < devices.Count; i++)
        {
            var d = devices[i];
            if (!d.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 p)) continue;
            if (!d.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion q)) continue;

            if (trackingOrigin != null)
            {
                position = trackingOrigin.TransformPoint(p);
                forward = trackingOrigin.rotation * (q * Vector3.forward);
            }
            else
            {
                position = p;
                forward = q * Vector3.forward;
            }
            return true;
        }

        position = Vector3.zero;
        forward = Vector3.forward;
        return false;
    }

    bool ReadTrigger()
    {
        devices.Clear();
        InputDevices.GetDevicesAtXRNode(hand, devices);

        for (int i = 0; i < devices.Count; i++)
        {
            var d = devices[i];
            if (d.TryGetFeatureValue(CommonUsages.triggerButton, out bool button) && button) return true;
            if (d.TryGetFeatureValue(CommonUsages.trigger, out float value) && value > 0.6f) return true;
        }
        return false;
    }

    void Activate(Entry entry)
    {
        if (viewMode == null)
        {
            Debug.LogWarning("[AircraftMenu] no AircraftViewMode wired to the menu.");
            return;
        }

        Debug.Log($"[AircraftMenu] button pressed -> {entry.mode}");
        viewMode.SetMode(entry.mode);
    }
}
