using UnityEngine;

/// <summary>
/// Trigger-driven dragging for one aircraft part. This replaces XRGrabInteractable.
///
/// The hold is the demo6 hold: on grab the part snaps into a fixed slot in front of the controller
/// (<see cref="holdOffsetMeters"/>, 8 cm by default), turns with the hand, and stays glued there
/// until it is dropped - where it then hangs in the air, ready to be looked at from the other side.
/// Keeping the offset the part was picked up with instead is what made a large skin panel trail
/// behind the hand and feel like it was fighting the user.
///
/// XRGrabInteractable fights the rest of it: on release it throws the part with the hand's velocity,
/// snaps it back when a snap zone is near, and while attached it re-derives the pose from the
/// interactor's attach frame every frame. With these FBX parts - which all share one pivot at the
/// model origin - that last one slid the part towards the controller the instant it was grabbed.
///
/// The component is inert until <see cref="BeginDrag"/> is called: <see cref="ToggleGrabController"/>
/// on each hand decides when that happens, and <see cref="AircraftViewMode"/> decides which parts
/// may be picked up in the current take-apart.
/// </summary>
[DisallowMultipleComponent]
public class PartToggleDrag : MonoBehaviour
{
    [Header("Highlight")]
    [Tooltip("Hover outline owner. Found on this GameObject when left empty.")]
    public PartInteraction interaction;

    [Header("Hand")]
    [Tooltip("A part is carried in an empty hand. While a tool is equipped the same trigger pull " +
             "that turns a screw would also rip a clamp off the engine, so carrying is refused and " +
             "the user is told to put the tool down first.")]
    public bool requireEmptyHand = true;

    [Header("Hold")]
    [Tooltip("Where the part sits relative to the hand once grabbed, in metres. This is the demo6 " +
             "hold: the part snaps to a fixed spot in front of the controller instead of keeping " +
             "the offset it was picked up with - that offset is what made a large skin panel swim " +
             "away from the hand. The visible geometry is what lands here, not the pivot.")]
    public Vector3 holdOffsetMeters = new Vector3(0f, 0f, 0.08f);
    [Tooltip("Turn with the hand while held. Off leaves the part at the orientation it had when it " +
             "was grabbed, which reads as the panel refusing to follow.")]
    public bool followHandRotation = true;

    [Header("Reset")]
    [Tooltip("Put this part back in its slot when the user returns to the overview.")]
    public bool resetOnOverview = true;

    [Header("Diagnostics")]
    [Tooltip("Log grab/release to logcat and to the app's files dir (logcat rolls over on device).")]
    public bool logDiagnostics = true;

    Rigidbody body;
    Collider[] ownColliders;
    ToolRack rack;
    // Shared by every part: a whole row of clamps must not each fire their own hint in the same frame.
    static float nextToolHintAt;

    Transform hand;
    Vector3 handLocalOffset;
    // Orientation the part had inside the hand's frame at the moment it was grabbed. Applied while
    // held, so turning the wrist turns the part with it but nothing snaps on grab.
    Quaternion handRotOffset = Quaternion.identity;
    // Vector from the part's pivot to the centre of what it actually draws, captured in the part's
    // own rotation frame at grab time. Needed because every one of these FBX parts has its pivot at
    // the model origin, up to a metre away from the geometry: placing the pivot in the hand would
    // park the visible panel somewhere off in the room.
    Vector3 holdCentreOffset;
    bool dragging;
    bool hovered;
    bool interactable = true;
    bool bodyWasKinematic;

    // Resting pose, captured once before anything can be picked up. Parent-relative on purpose: the
    // parts hang under a fuselage that is scaled 100x, so a world pose would go stale the moment the
    // airframe is re-placed or rescaled.
    Vector3 homeLocalPosition;
    Quaternion homeLocalRotation;
    bool homeCaptured;

    public bool IsDragging => dragging;
    public bool IsInteractable => interactable;

    /// <summary>True while the right hand is holding a toolbox tool instead of being empty.</summary>
    bool ToolInHand()
    {
        if (rack == null) rack = FindAnyObjectByType<ToolRack>();
        return rack != null && rack.EquippedIndex >= 0;
    }

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        if (interaction == null) interaction = GetComponent<PartInteraction>();
        ownColliders = GetComponentsInChildren<Collider>(true);
    }

    /// <summary>
    /// On/off switch owned by <see cref="AircraftViewMode"/>: a part that does not belong to the
    /// current take-apart must not even be hoverable, so the pick colliders go with the flag -
    /// otherwise the ray stops on a part that cannot be picked up and the user gets no feedback at
    /// all about why nothing happens.
    /// </summary>
    public void SetInteractable(bool on)
    {
        interactable = on;
        SetCollidersEnabled(on);

        if (!on)
        {
            // A mode switch while the part is in the air must not leave it glued to a hand that
            // can no longer release it.
            EndDrag();
            SetHovered(false);
        }
    }

    public void SetCollidersEnabled(bool on)
    {
        if (ownColliders == null) return;
        for (int i = 0; i < ownColliders.Length; i++)
        {
            var c = ownColliders[i];
            if (c == null) continue;
            // Only the pick box on the part root lives here - the outline and ghost shells carry no
            // colliders, they are pure meshes.
            c.enabled = on;
        }
    }

    public void SetHovered(bool on)
    {
        if (hovered == on) return;
        hovered = on;
        ApplyHighlight();
    }

    /// <summary>The outline stays lit for the whole hold, not just while the ray crosses the part.</summary>
    void ApplyHighlight()
    {
        if (interaction != null) interaction.SetHighlight(hovered || dragging);
    }

    /// <summary>
    /// Start following <paramref name="handFrame"/>. Returns false when this part cannot be picked
    /// up right now (wrong mode) or is already held by the other hand, so two triggers can never
    /// fight over one part.
    /// </summary>
    public bool BeginDrag(Transform handFrame)
    {
        if (handFrame == null) return false;
        if (!interactable)
        {
            Log($"{name}: grab refused - not interactable in this mode");
            return false;
        }
        if (dragging)
        {
            Log($"{name}: grab refused - already held");
            return false;
        }

        // A panel is held on by its pins: until the last one is out it must not come off, which is
        // the whole point of having tools and fasteners at all.
        var fasteners = GetComponent<FastenerGroup>();
        if (fasteners != null && fasteners.IsLocked)
        {
            fasteners.LogLocked(name);
            return false;
        }

        // Lesson order (test2.1): the course unlocks a clamp or module only once the step before it
        // is done, and says why when it is not.
        foreach (var gate in GetComponents<IPartGate>())
        {
            if (gate == null || !gate.IsLocked) continue;
            gate.LogLocked(name);
            return false;
        }

        // A part that owns an inspect copy is a SWITCH, not something to carry: test1.4's engine
        // casing. The click is the whole gesture - the model it covers is swapped for the studio
        // copy and the part itself never leaves its slot, so there is nothing to drag or hand back.
        // The pick collider goes with the click, so a hidden casing cannot be hit again; entering
        // the step re-arms it.
        if (interaction != null && interaction.inspect != null)
        {
            // A switch only opens the close-up; it never re-frames a close-up that is already open.
            // The lesson asks for the trigger to be held down while the screws are turned, so the
            // ray crosses these shells constantly - re-entering framed the whole engine again from
            // wherever the head happened to be, which looked like the model teleporting.
            if (interaction.inspect.IsShowing)
            {
                Log($"{name} SWAP ignored: close-up is already open");
                return false;
            }

            interaction.inspect.Enter(Camera.main);
            SetCollidersEnabled(false);
            ApplyHighlight();
            interaction.SetDragActive(false);
            Log($"{name} SWAP: clicked - inspect copy engaged, part stays put");
            return true;
        }

        // Carrying is an empty-hand gesture. A tool in the fist takes the trigger for itself, so the
        // same pull that turns a screw would also rip a clamp off the engine - and the lesson could
        // be finished without ever putting the tool down. Opening the close-up is a click, not a
        // carry, so that is handled above and stays available with a tool in hand.
        if (requireEmptyHand && ToolInHand())
        {
            if (Time.unscaledTime >= nextToolHintAt)
            {
                nextToolHintAt = Time.unscaledTime + 2.5f;
                EngineCourse.ShowHint(transform.position, "先放下工具");
            }
            Log($"{name}: grab refused - a tool is still in the hand");
            return false;
        }

        if (body == null) body = GetComponent<Rigidbody>();

        hand = handFrame;
        // Kept for the log only - the hold itself no longer depends on where the part was hit.
        handLocalOffset = handFrame.InverseTransformPoint(transform.position);
        handRotOffset = Quaternion.Inverse(handFrame.rotation) * transform.rotation;
        CaptureHoldCentre();

        if (body != null)
        {
            // Kinematic while held: the hand decides where the part is, so the solver must not push
            // it around on the way. Restored to whatever it was on release.
            bodyWasKinematic = body.isKinematic;
            body.isKinematic = true;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        dragging = true;
        ApplyHighlight();
        if (interaction != null) interaction.SetDragActive(true);

        // demo6 grab: the part drops into the hand's hold slot immediately, so the very first frame
        // of the drag is already the steady pose instead of the panel hanging out where the ray hit.
        ApplyHoldPose();

        Log($"{name} GRAB: at={transform.position.ToString("F3")} " +
            $"hand={handFrame.position.ToString("F3")} " +
            $"pickOffset={handLocalOffset.ToString("F3")} hold={holdOffsetMeters.ToString("F3")}");
        return true;
    }

    /// <summary>
    /// Stop following the hand and leave the part exactly where it is. No snap back, no throw, no
    /// velocity: it hangs in the air until it is picked up again.
    /// </summary>
    public void EndDrag()
    {
        if (!dragging) return;
        dragging = false;
        hand = null;

        if (body != null)
        {
            body.isKinematic = bodyWasKinematic;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        ApplyHighlight();

        if (interaction != null)
        {
            interaction.SetDragActive(false);
            // Out of the hand: if it came down near its own marker it goes back in the slot, which is
            // why that marker turns green while the part is being carried.
            interaction.EvaluateSnapOnRelease();
        }

        Log($"{name} RELEASE: at {transform.position.ToString("F3")}");
    }

    /// <summary>
    /// Puts the part back exactly where it started, dropping it first if a hand still holds it.
    /// Driven by <see cref="AircraftViewMode"/> when the user returns to the overview, so the next
    /// take-apart begins from a clean airframe instead of from wherever the last one was left.
    /// </summary>
    public void ResetToHome()
    {
        EndDrag();
        SetHovered(false);

        // Let the part's own behaviour clear its inspect/grab bookkeeping and hide the ghost marker
        // before the pose is written below.
        if (interaction != null) interaction.ResetToStart();

        // And put the pins back in their holes, otherwise the next run through the take-apart
        // starts with a panel that has already been unscrewed.
        var fasteners = GetComponent<FastenerGroup>();
        if (fasteners != null) fasteners.ResetAll();

        if (!homeCaptured) CaptureHome();
        if (!homeCaptured) return;

        transform.localPosition = homeLocalPosition;
        transform.localRotation = homeLocalRotation;

        if (body == null) body = GetComponent<Rigidbody>();
        if (body != null)
        {
            // Written on both, like SnapHome does: assigning Rigidbody.position alone is only picked
            // up by the physics step, and in this hierarchy that never reached the visual.
            body.position = transform.position;
            body.rotation = transform.rotation;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }

        Log($"{name} RESET to home: {transform.position.ToString("F3")}");
    }

    /// <summary>Remembers the resting pose. Safe to call twice: the first capture wins.</summary>
    public void CaptureHome()
    {
        if (homeCaptured) return;
        homeLocalPosition = transform.localPosition;
        homeLocalRotation = transform.localRotation;
        homeCaptured = true;
    }

    /// <summary>
    /// Applied in LateUpdate, after the XR pose for this frame has been written: the part is
    /// rendered at the hand's pose for the same frame, not one frame behind it.
    /// </summary>
    void LateUpdate()
    {
        ApplyHoldPose();
    }

    /// <summary>
    /// Measures how far the visible geometry sits from the part's pivot, expressed in the part's
    /// rotation frame. Captured per grab because the offset belongs to the mesh, while the part's
    /// world rotation can be anything by then.
    /// </summary>
    void CaptureHoldCentre()
    {
        holdCentreOffset = Vector3.zero;

        bool started = false;
        Bounds b = default;
        foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
        {
            if (r == null || !r.enabled) continue;
            // The outline shell and the ghost marker are separate visuals: including them would drag
            // the hold centre off the part.
            string n = r.gameObject.name;
            if (n.IndexOf("Outline", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (n.IndexOf("Ghost", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;

            if (!started) { b = r.bounds; started = true; }
            else b.Encapsulate(r.bounds);
        }

        if (!started) return;
        holdCentreOffset = Quaternion.Inverse(transform.rotation) * (b.center - transform.position);
    }

    /// <summary>
    /// demo6 hold: the part sits at a fixed slot in front of the controller and takes the hand's
    /// rotation, so it is glued to the hand instead of trailing behind the point it was grabbed at.
    /// </summary>
    void ApplyHoldPose()
    {
        if (!dragging || hand == null) return;

        Vector3 slot = hand.position + hand.rotation * holdOffsetMeters;
        Quaternion wantRot = followHandRotation ? hand.rotation * handRotOffset : transform.rotation;

        // The slot holds the panel's visible centre, so the pivot is pushed back out by the geometry
        // offset rather than being pinned to the controller.
        Vector3 wantPos = slot - wantRot * holdCentreOffset;

        // Both are written on purpose: assigning Rigidbody.position is only picked up by the
        // physics step, and in this hierarchy (parts parented under a 100x scaled fuselage) the
        // assignment alone did not show up on the part at all.
        transform.SetPositionAndRotation(wantPos, wantRot);
        if (body != null)
        {
            body.position = wantPos;
            body.rotation = wantRot;
        }
    }

    void Log(string message)
    {
        if (!logDiagnostics) return;
        Debug.Log("[PartToggleDrag] " + message);
        try
        {
            System.IO.File.AppendAllText(DiagPath, $"{Time.realtimeSinceStartup,8:F2}  {message}\n");
        }
        catch { /* diagnostics must never break the demo */ }
    }

    // On Android Application.persistentDataPath points at the EXTERNAL data dir, which adb cannot
    // read even via run-as. The app's internal files dir can be read with `run-as <pkg> cat`.
    static string DiagPath
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return "/data/user/0/" + Application.identifier + "/files/drag.log";
#else
            return System.IO.Path.Combine(Application.persistentDataPath, "drag.log");
#endif
        }
    }

    static bool diagCleared;

    void Start()
    {
        // Before the first grab: this is the pose the overview reset restores.
        CaptureHome();

        if (!logDiagnostics || diagCleared) return;
        diagCleared = true;
        try { if (System.IO.File.Exists(DiagPath)) System.IO.File.Delete(DiagPath); } catch { }
    }
}
