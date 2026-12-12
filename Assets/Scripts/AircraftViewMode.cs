using System;
using System.Collections;
using UnityEngine;

public enum AircraftMode
{
    Overview = 0,
    SkinDisassembly = 1,
    EngineDisassembly = 2,
}

/// <summary>
/// Owns the three states of the demo and the camera move between them.
///
/// Overview   - the whole airframe, nothing grabbable: look around, nothing can be pulled off.
/// Skin       - the camera is pushed in to the skin panels (camera rig is moved, the aircraft
///              stays where it is) and only the skin becomes grabbable.
/// Engine     - the camera is pushed in to the turbofan, only the engine becomes grabbable.
///
/// The close-ups are NOT separate models parked in front of the head any more. The user is moved
/// to the aircraft, so what they see close up is the part where it actually sits; parts that need
/// more density are swapped in place by <see cref="InPlaceLodSwap"/>.
///
/// A short black fade covers the rig jump, otherwise a hard cut in VR reads as a glitch.
/// </summary>
[DisallowMultipleComponent]
public class AircraftViewMode : MonoBehaviour
{
    [Header("Rig")]
    [Tooltip("XR Origin. The whole rig is moved to do the camera push-in.")]
    public Transform xrOrigin;

    [Header("Close-up targets")]
    [Tooltip("Skin panels. Framing is measured from their combined bounds at run time.")]
    public Transform[] skinTargets;
    [Tooltip("Turbofan + its immediate surroundings.")]
    public Transform[] engineTargets;

    [Header("Push-in framing")]
    [Tooltip("Distance from the head to the skin area's centre, in metres.")]
    public float skinDistanceMeters = 0.60f;
    [Tooltip("Distance from the head to the turbofan's centre, in metres.")]
    public float engineDistanceMeters = 0.34f;
    [Tooltip("Never push in closer than this, whatever the framing maths says.")]
    public float minDistanceMeters = 0.22f;

    [Header("Framing style")]
    [Tooltip("Bring the part to the user instead of moving the user to the part. The rig - and so " +
             "the head - never moves, which is what keeps anything pinned in the room (the floating " +
             "menu) exactly where it was hung. Off restores the old camera push-in.")]
    public bool bringPartToUser = true;
    [Tooltip("How far below eye level the brought-in part's centre sits, in metres. A part that " +
             "fills the middle of the view is easier to work on than one sitting on the horizon.")]
    public float partDropMeters = 0.10f;
    [Tooltip("Turn the brought-in part about the vertical axis by this many degrees, around its own " +
             "centre. The assemblies were exported facing the way the camera used to be parked, so " +
             "with the camera staying put they need a yaw to be looked at head-on.")]
    public float partYawDegrees = 90f;
    [Tooltip("Extra yaw for the SKIN assembly on top of partYawDegrees, in degrees. Per-mode on " +
             "purpose: the two assemblies were exported facing different ways, so one shared angle " +
             "cannot fix both. Applied on every entry, from the captured base pose - never " +
             "accumulated.")]
    public float skinExtraYawDegrees = 0f;
    [Tooltip("Same, for the ENGINE assembly.")]
    public float engineExtraYawDegrees = 0f;

    [Header("Per-mode interactables")]
    [Tooltip("Parts that may be picked up in the skin take-apart. Each one owns its pick collider, " +
             "so switching mode also switches what the hand rays can hit.")]
    public PartToggleDrag[] skinDraggables;
    public PartToggleDrag[] engineDraggables;
    public InPlaceLodSwap[] skinDetailSwaps;

    [Header("Skin assembly")]
    [Tooltip("Optional. When set, the skin take-apart runs on THIS assembly instead of the airframe: " +
             "the overview model is switched off completely while it is shown, and switched back on " +
             "for the overview and the engine take-apart.")]
    public Transform skinAssembly;
    [Tooltip("Optional. Assembly shown for the engine take-apart in place of the airframe - the " +
             "engine modules on their own, at full detail. Leave empty to run that step on the " +
             "airframe as before.")]
    public Transform engineAssembly;
    [Tooltip("The overview airframe. Switched off while either assembly is shown.")]
    public Transform overviewAssembly;
    [Tooltip("Nudges the engine assembly off centre once the push-in has framed it, in the user's " +
             "own frame: x = right, y = up, z = forward. Applied fresh every time the step starts, " +
             "never accumulated.")]
    public Vector3 engineAssemblyOffset;
    [Tooltip("Same nudge for the skin assembly, in the user's own frame.")]
    public Vector3 skinAssemblyOffset;

    [Header("Reset")]
    [Tooltip("Put every part back in its slot when the user returns to the overview, so the next " +
             "take-apart starts from a complete airframe.")]
    public bool resetPartsOnOverview = true;

    // No black overlay any more. The fade used a Screen Space Overlay canvas, and that is not
    // supported by the XR renderer: with it in the scene the player never submitted a VR layer and
    // the headset sat on its loading spinner for ever. Modes now switch with a hard cut, which is
    // what most VR apps do anyway.

    public AircraftMode Current { get; private set; } = AircraftMode.Overview;

    /// <summary>Raised after a switch has finished, so the menu can highlight the active entry.</summary>
    public event Action<AircraftMode> ModeChanged;

    Camera cam;
    AircraftSpawn spawn;

    bool homeCaptured;
    Vector3 homeRigPos;
    Quaternion homeRigRot;
    Vector3 homeCamPos;
    Quaternion homeCamRot;

    // Where the engine assembly sits before any per-visit nudge, captured the first time that step is
    // entered - after AircraftSpawn has placed the model, so it is the settled pose.
    bool engineBaseCaptured;
    Vector3 engineBasePos;
    Quaternion engineBaseRot;

    // Same for the skin assembly. Both are put back on these poses when the overview comes up, which
    // is mandatory once the parts are brought to the user instead of the camera to the parts. The
    // rotation is captured as well, because the bring-in also yaws the assembly.
    bool skinBaseCaptured;
    Vector3 skinBasePos;
    Quaternion skinBaseRot;

    Coroutine job;

    // Set while the rig has actually been pushed somewhere by FocusOn. In bring-the-part-to-user
    // mode it never is, and RestoreHome must then leave the user standing where they are instead of
    // yanking them back to the launch spot.
    bool rigMoved;

    void Awake()
    {
        spawn = FindAnyObjectByType<AircraftSpawn>();
        Debug.Log($"[AircraftViewMode] awake: rig={(xrOrigin != null ? xrOrigin.name : "NULL")}, " +
                  $"spawn={(spawn != null ? spawn.name : "NULL")}, " +
                  $"skin targets={(skinTargets != null ? skinTargets.Length : 0)}, " +
                  $"engine targets={(engineTargets != null ? engineTargets.Length : 0)}");
    }

    void Start()
    {
        // Opening state: overview, nothing grabbable.
        Apply(AircraftMode.Overview);
    }

    public void SetMode(AircraftMode mode)
    {
        if (job != null) StopCoroutine(job);

        if (mode == Current && homeCaptured)
        {
            // Pressing "back to overview" a second time still tidies up: the parts go home even
            // when the mode itself does not change, so the button always does something useful.
            if (mode == AircraftMode.Overview && resetPartsOnOverview) ResetAllParts();
            return;
        }

        job = StartCoroutine(SwitchRoutine(mode));
    }

    IEnumerator SwitchRoutine(AircraftMode mode)
    {
        // The overview pose is the only trustworthy anchor: capture it exactly once, on the way
        // out of overview, while the rig still stands where the user actually is.
        if (!homeCaptured || Current == AircraftMode.Overview) CaptureHome();

        yield return WaitForAircraftPlaced();

        Apply(mode);
        yield return null;      // let the XR pose update land before the next switch

        Current = mode;
        job = null;
        ModeChanged?.Invoke(mode);
        Debug.Log($"[AircraftViewMode] mode = {mode}");
    }

    void Apply(AircraftMode mode)
    {
        bool skin = mode == AircraftMode.SkinDisassembly;
        bool engine = mode == AircraftMode.EngineDisassembly;

        SetDraggable(skinDraggables, skin);
        SetDraggable(engineDraggables, engine);

        // Undo the last visit's displacement before the framing measures the assembly.
        ResetEngineOffset(engine);
        ResetSkinOffset(skin);
        SwapAssemblies(mode);

        if (skinDetailSwaps != null)
        {
            foreach (var swap in skinDetailSwaps)
                if (swap != null) swap.SetVisible(skin);
        }

        if (mode == AircraftMode.Overview)
        {
            if (resetPartsOnOverview) ResetAllParts();
            RestoreAssemblyHome();
            RestoreHome();
            return;
        }

        var targets = skin ? skinTargets : engineTargets;
        float want = skin ? skinDistanceMeters : engineDistanceMeters;

        if (!TryBounds(targets, out Bounds bounds))
        {
            Debug.LogWarning($"[AircraftViewMode] {mode}: nothing to frame - staying in overview.");
            RestoreHome();
            return;
        }

        // Either the part comes to the user or the user goes to the part. The first keeps the rig
        // (and so every world-locked thing in the room, including the menu) exactly where it is.
        bool brought = bringPartToUser && BringToUser(bounds, want, mode);
        if (!brought) FocusOn(bounds, want, mode);

        if (engine) ApplyEngineOffset();
        if (skin) ApplySkinOffset();
    }

    /// <summary>
    /// Moves the assembly of the current step in front of the user's face. The head does not move,
    /// so the floating menu keeps its place - which is the whole point of this style: the user can
    /// fine-tune where each part sits without the menu jumping around with the camera.
    /// </summary>
    bool BringToUser(Bounds bounds, float wantDistance, AircraftMode mode)
    {
        Transform assembly = mode == AircraftMode.SkinDisassembly ? skinAssembly : engineAssembly;
        Camera camera = ResolveCamera();
        if (assembly == null || camera == null) return false;

        Vector3 head = camera.transform.position;
        Vector3 forward = camera.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
        forward.Normalize();

        float radius = Mathf.Max(bounds.extents.x, Mathf.Max(bounds.extents.y, bounds.extents.z));
        // The centre has to clear the part's own radius, or the head ends up inside the assembly it
        // was supposed to be looking at. Same ballpark as the old camera push-in otherwise.
        float distance = Mathf.Clamp(Mathf.Max(wantDistance, radius * 1.05f), minDistanceMeters, 1.20f);

        Vector3 target = head + forward * distance + Vector3.down * partDropMeters;
        Vector3 delta = target - bounds.center;

        // Yaw first, about the measured centre, then slide: turning around that point leaves the
        // centre where it is, so the slide below still lands it exactly on the target.
        float yaw = partYawDegrees +
                    (mode == AircraftMode.SkinDisassembly ? skinExtraYawDegrees : engineExtraYawDegrees);
        if (Mathf.Abs(yaw) > 0.01f)
            assembly.RotateAround(bounds.center, Vector3.up, yaw);

        assembly.position += delta;

        Debug.Log($"[AircraftViewMode] {mode}: part brought to the user, yaw {yaw:F0} deg " +
                  $"(shared {partYawDegrees:F0}), moved {delta.ToString("F3")} " +
                  $"(head->centre {distance:F2} m, radius {radius:F2} m), rig untouched");
        return true;
    }

    /// <summary>
    /// Puts the engine assembly back where the airframe left it, so entering the step twice cannot
    /// walk it across the room, and the framing always measures the same pose.
    /// </summary>
    void ResetEngineOffset(bool enteringEngine)
    {
        if (engineAssembly == null || !enteringEngine) return;

        if (!engineBaseCaptured)
        {
            // Captured on the FIRST entry, i.e. after AircraftSpawn has placed the model. Reading it
            // at scene start instead caught the raw import pose, which is tens of centimetres off -
            // that is what made the assembly drop half a metre the first time the step opened.
            engineBasePos = engineAssembly.position;
            engineBaseRot = engineAssembly.rotation;
            engineBaseCaptured = true;
            return;
        }

        engineAssembly.SetPositionAndRotation(engineBasePos, engineBaseRot);
    }

    /// <summary>
    /// Same contract as <see cref="ResetEngineOffset"/> for the skin assembly: the first entry
    /// captures where AircraftSpawn left it, every later entry puts it back there before the
    /// framing runs, so the part is always measured from the same pose.
    /// </summary>
    void ResetSkinOffset(bool enteringSkin)
    {
        if (skinAssembly == null || !enteringSkin) return;

        if (!skinBaseCaptured)
        {
            skinBasePos = skinAssembly.position;
            skinBaseRot = skinAssembly.rotation;
            skinBaseCaptured = true;
            return;
        }

        skinAssembly.SetPositionAndRotation(skinBasePos, skinBaseRot);
    }

    /// <summary>Puts both assemblies back on their captured poses - the overview must show the airframe
    /// where it really is, not wherever the last step left it, and not yawed by 90 degrees.</summary>
    void RestoreAssemblyHome()
    {
        if (skinBaseCaptured && skinAssembly != null)
            skinAssembly.SetPositionAndRotation(skinBasePos, skinBaseRot);
        if (engineBaseCaptured && engineAssembly != null)
            engineAssembly.SetPositionAndRotation(engineBasePos, engineBaseRot);
    }

    /// <summary>
    /// The engine bay sits dead centre after the push-in; this shifts it in the user's own frame so it
    /// can be nudged left/forward of where the head was parked.
    /// </summary>
    void ApplyEngineOffset()
    {
        if (engineAssembly == null || engineAssemblyOffset.sqrMagnitude < 1e-8f) return;

        var cam = ResolveCamera();
        if (cam == null) return;

        Vector3 forward = cam.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
        forward.Normalize();

        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        Vector3 delta = right * engineAssemblyOffset.x
                        + Vector3.up * engineAssemblyOffset.y
                        + forward * engineAssemblyOffset.z;

        engineAssembly.position += delta;
        Debug.Log($"[AircraftViewMode] engine assembly nudged {delta.ToString("F3")} " +
                  $"(x={engineAssemblyOffset.x:F2} right, z={engineAssemblyOffset.z:F2} forward)");
    }

    /// <summary>Same nudge for the skin assembly, in the user's own frame.</summary>
    void ApplySkinOffset()
    {
        if (skinAssembly == null || skinAssemblyOffset.sqrMagnitude < 1e-8f) return;

        var camera = ResolveCamera();
        if (camera == null) return;

        Vector3 forward = camera.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
        forward.Normalize();

        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        Vector3 delta = right * skinAssemblyOffset.x
                        + Vector3.up * skinAssemblyOffset.y
                        + forward * skinAssemblyOffset.z;

        skinAssembly.position += delta;
        Debug.Log($"[AircraftViewMode] skin assembly nudged {delta.ToString("F3")} " +
                  $"(x={skinAssemblyOffset.x:F2} right, z={skinAssemblyOffset.z:F2} forward)");
    }

    /// <summary>
    /// Put the head where the requested close-up fills the view, by moving the rig. The approach
    /// direction is taken from where the user stood in overview, so the camera never ends up
    /// inside the fuselage or on the wrong side of a wing.
    /// </summary>
    void FocusOn(Bounds bounds, float wantDistance, AircraftMode mode)
    {
        if (xrOrigin == null) return;

        Vector3 focus = bounds.center;

        Vector3 outward = homeCamPos - focus;
        outward.y = 0f;
        if (outward.sqrMagnitude < 1e-4f) outward = homeCamRot * Vector3.forward;
        outward.y = 0f;
        if (outward.sqrMagnitude < 1e-4f) outward = Vector3.forward;
        outward.Normalize();

        float radius = Mathf.Max(bounds.extents.x, Mathf.Max(bounds.extents.y, bounds.extents.z));
        // The bounds radius only guarantees the head is outside the parts - it must not be allowed
        // to push the camera so far back that the detail is gone again. Capped at 1.2 m.
        float distance = Mathf.Clamp(Mathf.Max(wantDistance, radius * 0.8f),
                                     minDistanceMeters, 1.20f);

        Vector3 camTarget = focus + outward * distance;
        // Eye height is kept: bobbing the head up and down during a cut is what makes a rig move
        // feel like an earthquake. The user simply looks down at a low part.
        camTarget.y = homeCamPos.y;

        Vector3 lookDir = focus - camTarget;
        lookDir.y = 0f;
        if (lookDir.sqrMagnitude < 1e-4f) lookDir = -outward;

        Vector3 camForward = homeCamRot * Vector3.forward;
        camForward.y = 0f;
        float yaw = camForward.sqrMagnitude > 1e-4f
            ? Vector3.SignedAngle(camForward, lookDir, Vector3.up)
            : 0f;

        Quaternion rigRot = Quaternion.AngleAxis(yaw, Vector3.up) * homeRigRot;
        Vector3 camLocal = Quaternion.Inverse(homeRigRot) * (homeCamPos - homeRigPos);
        Vector3 rigPos = camTarget - rigRot * camLocal;

        xrOrigin.SetPositionAndRotation(rigPos, rigRot);
        rigMoved = true;

        Debug.Log($"[AircraftViewMode] {mode}: focus={focus.ToString("F3")} " +
                  $"size={bounds.size.ToString("F3")} head->centre={distance:F2} m yaw={yaw:F1} deg");
    }

    void RestoreHome()
    {
        if (!homeCaptured || xrOrigin == null) return;
        // bringPartToUser never moved the rig, so there is nothing to restore - and dragging the
        // user back to the launch spot after they walked somewhere would be a bug, not a fix.
        if (!rigMoved) return;

        xrOrigin.SetPositionAndRotation(homeRigPos, homeRigRot);
        rigMoved = false;
    }

    void CaptureHome()
    {
        var c = ResolveCamera();
        if (xrOrigin == null || c == null)
        {
            Debug.LogWarning("[AircraftViewMode] no rig or no camera - the push-in cannot run.");
            return;
        }

        homeRigPos = xrOrigin.position;
        homeRigRot = xrOrigin.rotation;
        homeCamPos = c.transform.position;
        homeCamRot = c.transform.rotation;
        homeCaptured = true;

        Debug.Log($"[AircraftViewMode] overview pose captured: rig={homeRigPos.ToString("F3")} " +
                  $"head={homeCamPos.ToString("F3")}");
    }

    IEnumerator WaitForAircraftPlaced()
    {
        if (spawn == null) yield break;
        float deadline = Time.realtimeSinceStartup + 3f;
        while (!spawn.IsPlaced && Time.realtimeSinceStartup < deadline) yield return null;
    }

    Camera ResolveCamera()
    {
        if (cam != null) return cam;
        cam = Camera.main;
        if (cam == null && xrOrigin != null) cam = xrOrigin.GetComponentInChildren<Camera>(true);
        return cam;
    }

    /// <summary>
    /// Either take-apart step can run on its own assembly instead of on the airframe. The overview
    /// model is then switched off outright - not just covered up - so what the user works on is the
    /// dense local model and nothing of the overview airframe is drawn behind it. The overview gets
    /// the airframe back and both assemblies are switched off.
    /// </summary>
    void SwapAssemblies(AircraftMode mode)
    {
        if (skinAssembly == null && engineAssembly == null) return;

        bool skin = mode == AircraftMode.SkinDisassembly;
        bool engine = mode == AircraftMode.EngineDisassembly && engineAssembly != null;

        SetActive(skinAssembly, skin);
        SetActive(engineAssembly, engine);
        // No assembly for this step (engineAssembly left empty) means the airframe stays as it is.
        if (overviewAssembly != null) SetActive(overviewAssembly, !skin && !engine);
    }

    static void SetActive(Transform target, bool on)
    {
        if (target == null) return;
        if (target.gameObject.activeSelf != on) target.gameObject.SetActive(on);
    }

    /// <summary>
    /// "Back to overview" means back to the airframe as it was delivered: every part that can be
    /// taken apart goes back to the pose it was captured at during startup, whatever mode left it in
    /// the air. Also exposed publicly so a menu button or a hotkey can call it on its own.
    /// </summary>
    public void ResetAllParts()
    {
        int moved = 0;
        moved += ResetParts(skinDraggables);
        moved += ResetParts(engineDraggables);
        Debug.Log($"[AircraftViewMode] overview reset: {moved} part(s) put back in place");
    }

    static int ResetParts(PartToggleDrag[] parts)
    {
        if (parts == null) return 0;

        int moved = 0;
        foreach (var p in parts)
        {
            if (p == null || !p.resetOnOverview) continue;
            p.ResetToHome();
            moved++;
        }
        return moved;
    }

    static void SetDraggable(PartToggleDrag[] parts, bool on)
    {
        if (parts == null) return;
        foreach (var p in parts)
        {
            if (p == null) continue;
            // The part owns its collider as well, so this turns the pick box off with the drag:
            // otherwise the hand ray stops on a part that cannot be picked up and the user gets no
            // feedback at all about why nothing happens. A part that is being held when the mode
            // changes is released first, so it cannot stay glued to a hand that can no longer drop
            // it.
            p.SetInteractable(on);
        }
    }

    /// <summary>Combined world bounds of a set of parts, ignoring inactive outline/ghost shells.</summary>
    static bool TryBounds(Transform[] roots, out Bounds bounds)
    {
        bool started = false;
        bounds = new Bounds();
        if (roots == null) return false;

        foreach (var root in roots)
        {
            if (root == null) continue;

            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf == null || mf.sharedMesh == null) continue;
                if (!mf.gameObject.activeInHierarchy) continue;

                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = mf.transform.localToWorldMatrix;
                Vector3 c = mb.center, e = mb.extents;

                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = c + new Vector3(
                        (i & 1) == 0 ? -e.x : e.x,
                        (i & 2) == 0 ? -e.y : e.y,
                        (i & 4) == 0 ? -e.z : e.z);
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    if (!started) { bounds = new Bounds(p, Vector3.zero); started = true; }
                    else bounds.Encapsulate(p);
                }
            }
        }
        return started;
    }
}
