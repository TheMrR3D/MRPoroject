using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// demo: the whole-airframe overview can be examined from every angle.
///
/// Two ways in, on purpose, because they fail in different hands:
///   * grab  - pull the trigger while pointing at the airframe and turn the wrist. The model takes
///             the hand's rotation one to one about its own centre and keeps spinning a little
///             when it is let go, the way a turntable would.
///   * sticks - the right stick yaws and pitches it, the left stick scales it in and out.
/// The primary button on the right controller puts it back the way <see cref="AircraftSpawn"/>
/// left it, so nobody has to hunt for the original angle.
///
/// Only the overview: the component lives on the airframe, which <see cref="AircraftViewMode"/>
/// switches off for either take-apart, and the mode is checked again every frame because the
/// trigger over a part belongs to the part, not to this.
/// </summary>
[DisallowMultipleComponent]
public class OverviewLookAround : MonoBehaviour
{
    [Header("Wiring")]
    public AircraftViewMode view;
    [Tooltip("The airframe that is turned. Defaults to the view mode's overview assembly.")]
    public Transform target;
    public Transform head;
    public Transform rightHand;
    public Transform leftHand;
    public Transform trackingOrigin;
    [Tooltip("Only used to stay out of the button clicks: while the aim ray is on a button the " +
             "trigger belongs to the panel, not to the airframe.")]
    public AircraftMenu menu;

    [Header("Grab to turn")]
    [Tooltip("How far the aim ray may reach to find the airframe, in metres.")]
    public float grabRayLengthMeters = 12f;
    [Tooltip("How fast the spin bleeds off after the hand lets go. Higher stops sooner.")]
    public float inertiaDampingPerSecond = 2.4f;
    [Tooltip("Ceiling on the throw, in degrees per second - a flick should not send it spinning.")]
    public float maxInertiaDegreesPerSecond = 260f;

    [Header("Sticks")]
    public float yawDegreesPerSecond = 95f;
    public float pitchDegreesPerSecond = 60f;
    [Tooltip("Exponential zoom rate: the stick unit is one e-fold per this many seconds.")]
    public float zoomPerSecond = 0.9f;
    public float minZoom = 0.55f;
    [Tooltip("How far in the model may be pulled, as a multiple of the size AircraftSpawn gave it. " +
             "4x is close enough to read the panel lines; the stick is the only thing that gets " +
             "there, so nobody is dropped inside the airframe by accident.")]
    public float maxZoom = 4f;
    [Tooltip("Stick deflection below this is ignored, so a resting stick cannot creep the model.")]
    public float stickDeadZone = 0.18f;

    [Header("Diagnostics")]
    public bool logDiagnostics = true;

    // The pose AircraftSpawn settled on. Everything below is expressed as a delta from it, so the
    // reset button is a single assignment and the placement maths never fights the spawner.
    bool baseCaptured;
    Vector3 baseLocalScale = Vector3.one;
    Quaternion baseRotation = Quaternion.identity;
    Vector3 localCentre;
    Vector3 pitchAxis = Vector3.right;
    Rigidbody body;
    AircraftSpawn spawn;

    Vector3 lastSeenPosition;
    Quaternion lastSeenRotation = Quaternion.identity;
    Vector3 lastSeenScale = Vector3.one;
    int stillFrames;

    Quaternion orbit = Quaternion.identity;
    float zoom = 1f;
    Vector3 angularVelocity;              // world space, degrees per second

    bool dragging;
    Quaternion lastHandRotation = Quaternion.identity;

    // The airframe is only written when the user actually moved it. Nothing on the input side may
    // be able to change the spawn pose just by running, which is what "the initial size has to be
    // the same as before" comes down to.
    bool poseDirty;

    readonly List<InputDevice> devices = new List<InputDevice>();
    InputDevice rightDevice;
    InputDevice leftDevice;
    bool devicesRead;

    void Awake()
    {
        if (view == null) view = FindAnyObjectByType<AircraftViewMode>();
        if (view != null)
        {
            if (target == null) target = view.overviewAssembly;
            if (trackingOrigin == null) trackingOrigin = view.xrOrigin;
        }
        if (target == null) target = transform;
        if (trackingOrigin == null) trackingOrigin = transform.root;
        if (head == null && Camera.main != null) head = Camera.main.transform;
        if (rightHand == null) rightHand = FindChild(trackingOrigin, "Right Controller");
        if (leftHand == null) leftHand = FindChild(trackingOrigin, "Left Controller");
        if (menu == null) menu = FindAnyObjectByType<AircraftMenu>();

        body = GetComponentInParent<Rigidbody>();
        spawn = FindAnyObjectByType<AircraftSpawn>();

        Debug.Log("[OverviewLookAround] wiring: target=" + (target != null ? target.name : "NULL") +
                  ", head=" + (head != null ? head.name : "NULL") +
                  ", right=" + (rightHand != null ? rightHand.name : "NULL") +
                  ", left=" + (leftHand != null ? leftHand.name : "NULL") +
                  ", menu=" + (menu != null ? menu.name : "NULL"));
    }

    static Transform FindChild(Transform root, string name)
    {
        if (root == null) return null;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t != null && t.name == name) return t;
        return null;
    }

    bool IsActive =>
        target != null &&
        target.gameObject.activeInHierarchy &&
        (view == null || view.Current == AircraftMode.Overview);

    void Update()
    {
        if (!IsActive)
        {
            EndDrag();
            return;
        }

        if (!baseCaptured)
        {
            WatchForBasePose();
            return;
        }

        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (dt <= 0f) return;

        ReadDevices();

        bool stickTouched = ApplySticks(dt);
        bool grabbed = ApplyGrab();
        if (!grabbed) ApplyInertia(stickTouched, dt);

        if (!poseDirty) return;
        poseDirty = false;
        ApplyPose();
    }

    /// <summary>
    /// AircraftSpawn places the airframe from a coroutine once the head has settled, which is well
    /// after Start. Rather than guessing a delay, the base pose is taken from the first pose that
    /// holds still for a dozen frames once the app has been up for a moment.
    /// </summary>
    void WatchForBasePose()
    {
        // AircraftSpawn knows when it is done; anything captured before that is the raw import
        // pose, and taking that as the base is exactly what made the model come out at the wrong
        // size the moment it was touched.
        if (Time.realtimeSinceStartup < 1.0f) return;
        if (spawn == null) spawn = FindAnyObjectByType<AircraftSpawn>();
        if (spawn != null && !spawn.IsPlaced) return;

        Vector3 p = target.position;
        Quaternion r = target.rotation;
        Vector3 s = target.localScale;

        bool same = (p - lastSeenPosition).sqrMagnitude < 1e-10f &&
                    Quaternion.Angle(r, lastSeenRotation) < 0.05f &&
                    (s - lastSeenScale).sqrMagnitude < 1e-10f;
        stillFrames = same ? stillFrames + 1 : 0;

        lastSeenPosition = p;
        lastSeenRotation = r;
        lastSeenScale = s;

        if (stillFrames < 12) return;

        baseRotation = r;
        baseLocalScale = s;
        MeasureCentre();

        if (head != null)
        {
            pitchAxis = head.right;
            pitchAxis.y = 0f;
            if (pitchAxis.sqrMagnitude < 1e-4f) pitchAxis = Vector3.right;
            pitchAxis.Normalize();
        }
        else
        {
            pitchAxis = Vector3.right;
        }

        baseCaptured = true;
        if (logDiagnostics)
            Debug.Log("[OverviewLookAround] base pose captured: " + p.ToString("F3") +
                      ", scale " + s.ToString("F3") + ", centre " + WorldCentre().ToString("F3"));
    }

    /// <summary>Geometry centre of what is drawn, expressed in the airframe's own space.</summary>
    void MeasureCentre()
    {
        bool any = false;
        Bounds bounds = default(Bounds);
        foreach (var r in target.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || !r.enabled) continue;
            if (!r.gameObject.activeInHierarchy) continue;
            if (!any) { bounds = r.bounds; any = true; }
            else bounds.Encapsulate(r.bounds);
        }

        localCentre = any ? target.InverseTransformPoint(bounds.center) : Vector3.zero;
        if (logDiagnostics && !any)
            Debug.LogWarning("[OverviewLookAround] no renderer under " + target.name +
                             " - turning around the pivot instead of the centre");
    }

    Vector3 WorldCentre() => target.TransformPoint(localCentre);

    // ---------------------------------------------------------------- sticks

    void ReadDevices()
    {
        devicesRead = true;

        devices.Clear();
        InputDevices.GetDevicesAtXRNode(XRNode.RightHand, devices);
        rightDevice = devices.Count > 0 ? devices[0] : default;

        devices.Clear();
        InputDevices.GetDevicesAtXRNode(XRNode.LeftHand, devices);
        leftDevice = devices.Count > 0 ? devices[0] : default;
    }

    static Vector2 Stick(InputDevice device)
    {
        if (!device.isValid) return Vector2.zero;
        return device.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 v) ? v : Vector2.zero;
    }

    static bool ButtonDown(InputDevice device, InputFeatureUsage<bool> usage)
    {
        return device.isValid && device.TryGetFeatureValue(usage, out bool pressed) && pressed;
    }

    /// <summary>Right stick yaw/pitch, left stick zoom. Returns true while the model is being driven.</summary>
    bool ApplySticks(float dt)
    {
        bool touched = false;

        Vector2 right = Stick(rightDevice);
        if (Mathf.Abs(right.x) > stickDeadZone || Mathf.Abs(right.y) > stickDeadZone)
        {
            touched = true;
            poseDirty = true;
            if (Mathf.Abs(right.x) > stickDeadZone)
                orbit = Quaternion.AngleAxis(-right.x * yawDegreesPerSecond * dt, Vector3.up) * orbit;
            if (Mathf.Abs(right.y) > stickDeadZone)
                orbit = Quaternion.AngleAxis(right.y * pitchDegreesPerSecond * dt, pitchAxis) * orbit;
            angularVelocity = Vector3.zero;
        }

        // Pushed up = pulled in. The other way round the stick felt broken at the top of its travel,
        // which is where "it will not come any closer" came from.
        Vector2 left = Stick(leftDevice);
        if (Mathf.Abs(left.y) > stickDeadZone)
        {
            touched = true;
            poseDirty = true;
            zoom = Mathf.Clamp(zoom * Mathf.Exp(left.y * zoomPerSecond * dt), minZoom, maxZoom);
        }

        if (ButtonDown(rightDevice, CommonUsages.primaryButton)) ResetView();

        return touched;
    }

    // ---------------------------------------------------------------- grab

    /// <summary>Returns true while the hand owns the rotation, so the inertia does not also run.</summary>
    bool ApplyGrab()
    {
        if (!TryGetHandPose(out Vector3 handPosition, out Quaternion handRotation, out bool triggerHeld))
        {
            EndDrag();
            return false;
        }

        if (!dragging)
        {
            if (!triggerHeld) return false;
            if (menu != null && menu.IsPointingAtPanel) return false;
            if (!RayHitsAirframe(handPosition, handRotation * Vector3.forward)) return false;

            dragging = true;
            lastHandRotation = handRotation;
            angularVelocity = Vector3.zero;
            if (logDiagnostics) Debug.Log("[OverviewLookAround] grab: turning the airframe by hand");
            return true;
        }

        if (!triggerHeld)
        {
            EndDrag();
            return false;
        }

        Quaternion delta = Quaternion.Inverse(lastHandRotation) * handRotation;
        lastHandRotation = handRotation;

        orbit = delta * orbit;
        poseDirty = true;

        // Remember how fast it was turned so the release carries some of that energy.
        delta.ToAngleAxis(out float degrees, out Vector3 axis);
        if (degrees > 180f) degrees -= 360f;
        float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
        Vector3 velocity = axis * (degrees / dt);
        if (velocity.magnitude > maxInertiaDegreesPerSecond)
            velocity = velocity.normalized * maxInertiaDegreesPerSecond;
        angularVelocity = velocity;

        return true;
    }

    void ApplyInertia(bool stickTouched, float dt)
    {
        if (stickTouched) return;

        float speed = angularVelocity.magnitude;
        if (speed < 1f)
        {
            angularVelocity = Vector3.zero;
            return;
        }

        orbit = Quaternion.AngleAxis(speed * dt, angularVelocity / speed) * orbit;
        angularVelocity *= Mathf.Exp(-inertiaDampingPerSecond * dt);
        poseDirty = true;
    }

    void EndDrag()
    {
        if (!dragging) return;
        dragging = false;
        if (logDiagnostics) Debug.Log("[OverviewLookAround] release: inertia " +
                                     angularVelocity.magnitude.ToString("F0") + " deg/s");
    }

    bool TryGetHandPose(out Vector3 position, out Quaternion rotation, out bool triggerHeld)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        triggerHeld = false;

        if (rightHand != null)
        {
            position = rightHand.position;
            rotation = rightHand.rotation;
        }
        else if (rightDevice.isValid)
        {
            if (!rightDevice.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 p)) return false;
            if (!rightDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion q)) return false;
            if (trackingOrigin != null)
            {
                position = trackingOrigin.TransformPoint(p);
                rotation = trackingOrigin.rotation * q;
            }
            else
            {
                position = p;
                rotation = q;
            }
        }
        else
        {
            return false;
        }

        triggerHeld = rightDevice.isValid &&
                      (ButtonDown(rightDevice, CommonUsages.triggerButton) ||
                       (rightDevice.TryGetFeatureValue(CommonUsages.trigger, out float value) && value > 0.6f));

        return true;
    }

    bool RayHitsAirframe(Vector3 origin, Vector3 direction)
    {
        var ray = new Ray(origin, direction);

        // The airframe carries real colliders, so a hit is the honest test: pointing past the model
        // must not grab it. The bounds check is only the fallback for a view without colliders.
        var hits = Physics.RaycastAll(ray, grabRayLengthMeters, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < hits.Length; i++)
            if (hits[i].transform != null && hits[i].transform.IsChildOf(target))
                return true;

        if (TryWorldBounds(out Bounds bounds))
            return bounds.IntersectRay(ray) || bounds.Contains(origin);

        return false;
    }

    bool TryWorldBounds(out Bounds bounds)
    {
        bool any = false;
        bounds = default(Bounds);
        foreach (var r in target.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || !r.enabled) continue;
            if (!r.gameObject.activeInHierarchy) continue;
            if (!any) { bounds = r.bounds; any = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return any;
    }

    // ---------------------------------------------------------------- pose

    void ResetView()
    {
        if (orbit == Quaternion.identity && Mathf.Approximately(zoom, 1f) && angularVelocity == Vector3.zero)
            return;

        orbit = Quaternion.identity;
        zoom = 1f;
        angularVelocity = Vector3.zero;
        poseDirty = true;
        if (logDiagnostics) Debug.Log("[OverviewLookAround] reset to the spawn pose");
    }

    void ApplyPose()
    {
        if (target == null || !baseCaptured) return;

        Vector3 before = WorldCentre();

        target.rotation = orbit * baseRotation;
        target.localScale = baseLocalScale * zoom;

        // Turning about the measured centre and scaling about it both move the pivot, so the body is
        // slid back by whatever the two operations cost. Without this the airframe drifts across the
        // room while it is being looked at.
        Vector3 after = WorldCentre();
        target.position += before - after;

        if (body != null && body.isKinematic)
        {
            body.position = target.position;
            body.rotation = target.rotation;
        }
    }
}
