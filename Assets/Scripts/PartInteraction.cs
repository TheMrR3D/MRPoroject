using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Per-part behaviour for the test3 engine demo.
///
/// Sits on the GameObject that carries the Rigidbody + XRGrabInteractable:
///   * hovering (ray or hand) lights up a green silhouette outline around the part,
///   * releasing zeroes the velocities so the part hangs where it was let go instead of
///     drifting or spinning,
///   * parts marked <see cref="returnHome"/> leave a pale red ghost at their original spot and
///     snap back to it when released close enough.
///
/// The engine body is a static statue - it is never dragged - so it serves as a fixed reference
/// frame. "Home" is stored relative to it (homeAnchor), which keeps the snap target and the ghost
/// markers correct even if the engine is ever re-placed.
/// </summary>
public class PartInteraction : MonoBehaviour
{
    [Header("Hover")]
    [Tooltip("Object enabled while a hand or ray hovers this part (green outline).")]
    public GameObject outline;
    [Tooltip("Thickness of the outline in WORLD metres. Converted to the shader's object-space " +
             "width per part, because the model parts carry a large import scale.")]
    public float outlineWorldWidth = 0.008f;

    [Header("Return to origin")]
    [Tooltip("Set for parts that should snap back to their starting place.")]
    public bool returnHome;
    [Tooltip("The engine body. Home is measured relative to it, and it is what the ghost " +
             "markers hang off.")]
    public Transform homeAnchor;
    [Tooltip("World-space radius within which releasing snaps the part home.")]
    public float snapDistance = 0.25f;
    [Tooltip("Pale red marker placed at the original position; shown once the part has left it.")]
    public GameObject ghost;
    [Tooltip("How far the part may leave its home before the ghost marker appears, in metres. " +
             "Small on purpose: the marker should show up as soon as the part is picked up and " +
             "moved, not only once it has been let go far away.")]
    public float ghostShowDistance = 0.03f;
    [Tooltip("Ghost material used while the part is off its slot AND in the hand: green, so the " +
             "marker reads as 'put it back here'. Left empty keeps the resting colour at all times.")]
    public Material ghostActiveMaterial;

    [Header("Inspect (LOD swap)")]
    [Tooltip("Optional. When set, grabbing this part leaves the part itself where it is and shows a " +
             "high-detail copy at a fixed framing in front of the head instead - the part is the " +
             "turbofan, which is far too small inside a 2.4 m airframe to show its detail.")]
    public EngineInspect inspect;

    [Header("Diagnostics")]
    [Tooltip("Log how far the part moves at the instant it is grabbed and released.")]
    public bool logGrabDiagnostics = true;

    // Resting pose of the part expressed relative to homeAnchor, so it stays correct no matter
    // where the engine has been moved or however it has been rescaled.
    Vector3 homeRelPos;
    Quaternion homeRelRot;
    bool haveHome;

    Rigidbody body;
    XRGrabInteractable grab;
    bool subscribed;

    Renderer[] outlineRenderers;
    float appliedScale = -1f;
    Vector3 poseAtGrab;
    MeshRenderer ownRenderer;

    // Ghost marker colouring. The marker is a copy of the part's meshes, so its material is swapped
    // on the renderers rather than on a single shared instance.
    Renderer[] ghostRenderers;
    Material[] ghostBaseMaterials;
    bool ghostHighlighted;
    // Set from PartToggleDrag: on the aircraft the parts are driven by that component, not by
    // XRGrabInteractable, so the "is it in a hand" state has to come from there.
    bool draggingExternally;

    // Grab drive: the hand's attach frame, plus where the part sat inside it when grabbed.
    Transform attachFrame;
    Vector3 grabOffset;
    float nextHoldLog;
    bool held;
    bool pendingSnap;
    // Set while the part is presented as its high-detail copy: the part itself must not ride the
    // hand, or it would end up somewhere else in the airframe when the copy is released.
    bool frozenInPlace;

    // Diagnostics go to a file as well as to logcat: the on-device log buffer rolls over within
    // seconds on this headset, so reading a test back from logcat is unreliable.
    static bool diagCleared;
    // On Android Application.persistentDataPath points at the EXTERNAL data dir, which adb cannot
    // read even via run-as. The app's internal files dir can be read with `run-as <pkg> cat`, so
    // diagnostics go there instead.
    static string DiagPath
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return "/data/user/0/" + Application.identifier + "/files/snap.log";
#else
            return System.IO.Path.Combine(Application.persistentDataPath, "snap.log");
#endif
        }
    }

    void LogToFile(string msg)
    {
        try
        {
            System.IO.File.AppendAllText(DiagPath, $"{Time.realtimeSinceStartup,8:F2}  {msg}\n");
        }
        catch { /* diagnostics must never break the demo */ }
    }

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        grab = GetComponent<XRGrabInteractable>();
        ownRenderer = GetComponent<MeshRenderer>();

        if (homeAnchor != null)
        {
            homeRelPos = homeAnchor.InverseTransformPoint(transform.position);
            homeRelRot = Quaternion.Inverse(homeAnchor.rotation) * transform.rotation;
            haveHome = true;
        }

        // On the aircraft the parts are driven by PartToggleDrag, not by XRGrabInteractable. Only
        // complain when neither is there, which means nothing can pick this part up at all.
        if (grab == null && GetComponent<PartToggleDrag>() == null)
            Debug.LogWarning($"[PartInteraction] {name}: neither PartToggleDrag nor " +
                             "XRGrabInteractable on this GameObject - nothing can pick it up.");

        if (outline != null)
        {
            outlineRenderers = outline.GetComponentsInChildren<Renderer>(true);
            outline.SetActive(false);
        }
        if (ghost != null) ghost.SetActive(false);
    }

    /// <summary>
    /// The outline shader pushes vertices along their normals in OBJECT space, but these model
    /// parts carry a 100x import scale that the engine root changes again when it normalises the
    /// model to 1.4 m. So the object-space width has to be recomputed whenever the effective
    /// scale moves, otherwise the outline is either invisible or centimetres thick.
    /// </summary>
    void UpdateOutlineWidth()
    {
        if (outlineRenderers == null || outlineRenderers.Length == 0) return;

        float scale = 0f;
        for (int i = 0; i < outlineRenderers.Length; i++)
        {
            if (outlineRenderers[i] == null) continue;
            float s = outlineRenderers[i].transform.lossyScale.x;
            if (s > scale) scale = s;
        }
        if (scale <= 0.0001f) return;
        if (Mathf.Approximately(scale, appliedScale)) return;
        appliedScale = scale;

        float width = outlineWorldWidth / scale;
        var mpb = new MaterialPropertyBlock();
        for (int i = 0; i < outlineRenderers.Length; i++)
        {
            var r = outlineRenderers[i];
            if (r == null) continue;
            r.GetPropertyBlock(mpb);
            mpb.SetFloat("_OutlineWidth", width);
            r.SetPropertyBlock(mpb);
        }
        Debug.Log($"[PartInteraction] {name}: outline world width {outlineWorldWidth:F4} m " +
                  $"-> object width {width:F6} at lossy scale {scale:F2}");
    }

    void OnEnable()
    {
        if (grab == null || subscribed) return;
        grab.hoverEntered.AddListener(OnHoverEntered);
        grab.hoverExited.AddListener(OnHoverExited);
        grab.selectEntered.AddListener(OnSelectEntered);
        grab.selectExited.AddListener(OnSelectExited);
        subscribed = true;
    }

    void OnDisable()
    {
        if (grab == null || !subscribed) return;
        grab.hoverEntered.RemoveListener(OnHoverEntered);
        grab.hoverExited.RemoveListener(OnHoverExited);
        grab.selectEntered.RemoveListener(OnSelectEntered);
        grab.selectExited.RemoveListener(OnSelectExited);
        subscribed = false;
    }

    void OnHoverEntered(HoverEnterEventArgs args)
    {
        if (outline != null) outline.SetActive(true);
        Debug.Log($"[PartInteraction] {name}: hover in -> outline on");
    }

    void OnHoverExited(HoverExitEventArgs args)
    {
        if (outline != null) outline.SetActive(false);
    }

    /// <summary>
    /// Hover / held highlight, called by <see cref="PartToggleDrag"/>. There is exactly one outline
    /// per part, so the switch lives here instead of in every driver that might want it.
    /// </summary>
    public void SetHighlight(bool on)
    {
        if (outline == null) return;
        if (outline.activeSelf == on) return;
        outline.SetActive(on);
    }

    void OnSelectEntered(SelectEnterEventArgs args)
    {
        poseAtGrab = transform.position;
        held = true;

        // Remember where the part sits inside the interactor's attach frame. Everything after this
        // is that same fixed offset applied to a moving frame, so the part cannot drift at the
        // instant of the grab - it simply rides the hand.
        attachFrame = args.interactorObject.GetAttachTransform(grab);
        if (attachFrame != null)
            grabOffset = attachFrame.InverseTransformPoint(poseAtGrab);

        nextHoldLog = 0f;

        // The turbofan is inspected, not carried: it stays in its slot and a high-detail copy is
        // presented in front of the head instead. Frozen here so RideTheHand cannot drag it.
        if (inspect != null)
        {
            frozenInPlace = true;
            if (outline != null) outline.SetActive(false);
            inspect.Enter(Camera.main);
        }

        string framePos = attachFrame != null ? attachFrame.position.ToString("F3") : "none";
        string msg = $"{name} GRAB: at={poseAtGrab.ToString("F3")} frame={framePos} " +
                     $"offset={grabOffset.ToString("F3")}";
        if (logGrabDiagnostics) Debug.Log("[PartInteraction] " + msg);
        LogToFile(msg);
    }

    void OnSelectExited(SelectExitEventArgs args) => FinishRelease();

    /// <summary>
    /// Clears every state this component owns and puts the part back on its home anchor: grab
    /// bookkeeping, the high-detail inspect copy, the outline and the ghost marker. Called by
    /// <see cref="PartToggleDrag.ResetToHome"/> when the user returns to the overview, so a part
    /// that was left mid-inspect cannot stay frozen or keep a high-detail copy on screen.
    /// </summary>
    public void ResetToStart()
    {
        held = false;
        pendingSnap = false;
        attachFrame = null;
        frozenInPlace = false;
        SetDragActive(false);

        if (outline != null) outline.SetActive(false);
        if (inspect != null) inspect.Exit();
        if (ghost != null) ghost.SetActive(false);

        StopMotion();

        if (!haveHome) return;

        Vector3 p = HomeWorldPosition();
        Quaternion r = HomeWorldRotation();

        if (body != null)
        {
            body.position = p;
            body.rotation = r;
        }
        transform.position = p;
        transform.rotation = r;

        LogToFile($"{name} RESET: pos={p.ToString("F3")} grab=cleared inspect=exited");
    }

    /// <summary>
    /// Everything that has to happen when the part is let go. Called from the selectExited event
    /// and, as a safety net, from LateUpdate if the selection ended without that event reaching us
    /// - a missed event would otherwise leave the part glued to the hand forever and the snap-back
    /// would silently never run.
    /// </summary>
    void FinishRelease()
    {
        if (!held) return;
        held = false;

        Vector3 here = transform.position;
        attachFrame = null;
        if (outline != null) outline.SetActive(false);
        StopMotion();

        if (inspect != null)
        {
            frozenInPlace = false;
            inspect.Exit();
            // The part never moved, so the snap test below lands on 0 m and SnapHome is a no-op -
            // kept in the flow on purpose, so a part that was left displaced (inspect aborted by
            // an editor stop, say) still gets pulled back.
        }

        Vector3 home = HomeWorldPosition();
        // Judge the snap against the ghost marker, not against the derived home point. The ghost is
        // literally what the user lines the part up with, so using it means "release it on the
        // marker" is exactly what triggers the snap - and if the two ever disagree, the log below
        // shows it.
        Vector3 target = ghost != null ? ghost.transform.position : home;
        float distance = Vector3.Distance(here, target);

        string msg = $"{name} RELEASE: here={here.ToString("F3")} target={target.ToString("F3")} " +
                     $"distance={distance:F3} snapDistance={snapDistance:F3} | " +
                     $"derivedHome={home.ToString("F3")} ghost={(ghost != null ? ghost.transform.position.ToString("F3") : "none")} " +
                     $"visual={(ownRenderer != null ? ownRenderer.bounds.center.ToString("F3") : "none")} " +
                     $"haveHome={haveHome} returnHome={returnHome} " +
                     $"(moved {(here - poseAtGrab).magnitude:F3} m while held)";
        if (logGrabDiagnostics) Debug.Log("[PartInteraction] " + msg);
        LogToFile(msg);

        if (!returnHome) return;

        if (distance <= snapDistance)
        {
            // Defer the move by one frame. selectExited fires in the middle of XRI's own detach
            // handling, and anything written here can be overwritten by that logic as it finishes -
            // which is what the diagnostics showed: SnapHome ran, and the part never moved.
            pendingSnap = true;
            LogToFile($"{name} SNAP queued ({distance:F3} m <= {snapDistance:F3} m)");
            Debug.Log($"[PartInteraction] {name}: {distance:F3} m from marker -> snapping home");
        }
        else
        {
            // The ghost marker is driven from LateUpdate (UpdateGhostVisibility), so it is already
            // showing if the part is away from home - no need to touch it here.
            LogToFile($"{name} stays put ({distance:F3} m > {snapDistance:F3} m)");
            Debug.Log($"[PartInteraction] {name}: {distance:F3} m from marker -> stays put");
        }
    }

    /// <summary>Kill any residual velocity. Without this the part keeps whatever motion it had
    /// picked up while being dragged, and with no gravity there is nothing to stop it.</summary>
    void StopMotion()
    {
        if (body == null) return;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
    }

    Vector3 HomeWorldPosition() =>
        haveHome ? homeAnchor.TransformPoint(homeRelPos) : transform.position;

    Quaternion HomeWorldRotation() =>
        haveHome ? homeAnchor.rotation * homeRelRot : transform.rotation;

    void SnapHome()
    {
        Vector3 p = HomeWorldPosition();
        Quaternion r = HomeWorldRotation();

        if (body != null)
        {
            // Keep the physics state in step with the visual.
            body.position = p;
            body.rotation = r;
        }

        // And write the transform directly. Assigning Rigidbody.position is only applied by the
        // physics step, and in this hierarchy (parts parented under a 100x scaled body) the
        // assignment alone did not take effect at all - the part stayed exactly where it was
        // released even though this method ran, which is why the snap looked like it did nothing.
        transform.position = p;
        transform.rotation = r;

        if (ghost != null) ghost.SetActive(false);

        LogToFile($"{name} SnapHome applied: pos={transform.position.ToString("F3")} " +
                  $"distanceAfter={Vector3.Distance(transform.position, HomeWorldPosition()):F4} m");
    }

    void Start()
    {
        // One clean file per app run.
        if (!diagCleared)
        {
            diagCleared = true;
            try { if (System.IO.File.Exists(DiagPath)) System.IO.File.Delete(DiagPath); } catch { }
        }

        if (!logGrabDiagnostics) return;

        // Sanity read-out: home should sit exactly on the part and on its ghost marker. If those
        // three ever disagree, the snap-back radius is being measured against the wrong point.
        string ghostPos = ghost != null ? ghost.transform.position.ToString("F3") : "none";
        string msg = $"{name} START: part={transform.position.ToString("F3")} " +
                     $"home={HomeWorldPosition().ToString("F3")} ghost={ghostPos} " +
                     $"snapDistance={snapDistance:F3} returnHome={returnHome} " +
                     $"homeError={(transform.position - HomeWorldPosition()).magnitude:F5} m";
        Debug.Log("[PartInteraction] " + msg);
        LogToFile(msg);
    }

    /// <summary>
    /// Told by <see cref="PartToggleDrag"/> when the part enters or leaves a hand. While it is held
    /// and off its slot the ghost marker turns green, so "drop it on the green marker" is the whole
    /// instruction - the snap radius is what does the rest.
    /// </summary>
    public void SetDragActive(bool on)
    {
        if (draggingExternally == on) return;
        draggingExternally = on;
        RefreshGhostColour();
    }

    /// <summary>
    /// True while the part sits away from its own slot. Same rule the ghost marker uses, so "the
    /// marker is showing" and "the panel has been lifted off" can never disagree - the tutorial
    /// counts the take-apart with this.
    /// </summary>
    public bool IsOffHome =>
        returnHome && haveHome &&
        Vector3.Distance(transform.position, HomeWorldPosition()) > ghostShowDistance;

    /// <summary>
    /// Called by <see cref="PartToggleDrag"/> the moment the hand lets go: if the part came down
    /// close enough to its own marker it goes back into its slot. Same rule and same radius as the
    /// XRGrabInteractable path in <see cref="FinishRelease"/>, so both drivers behave alike.
    /// </summary>
    public void EvaluateSnapOnRelease()
    {
        if (!returnHome || !haveHome) return;

        Vector3 here = transform.position;
        Vector3 target = ghost != null ? ghost.transform.position : HomeWorldPosition();
        float distance = Vector3.Distance(here, target);

        if (distance <= snapDistance)
        {
            SnapHome();
            LogToFile($"{name} SNAP (drag): {distance:F3} m <= {snapDistance:F3} m");
            Debug.Log($"[PartInteraction] {name}: dropped {distance:F3} m from the marker -> snapped home");
        }
        else
        {
            LogToFile($"{name} stays put (drag): {distance:F3} m > {snapDistance:F3} m");
        }
    }

    void RefreshGhostColour()
    {
        if (ghost == null) return;

        bool away = returnHome && haveHome &&
                    Vector3.Distance(transform.position, HomeWorldPosition()) > ghostShowDistance;
        SetGhostHighlight(away && draggingExternally);
    }

    void SetGhostHighlight(bool on)
    {
        if (ghost == null || ghostActiveMaterial == null) return;
        if (ghostHighlighted == on) return;

        if (ghostRenderers == null)
        {
            ghostRenderers = ghost.GetComponentsInChildren<Renderer>(true);
            ghostBaseMaterials = new Material[ghostRenderers.Length];
            for (int i = 0; i < ghostRenderers.Length; i++)
                if (ghostRenderers[i] != null) ghostBaseMaterials[i] = ghostRenderers[i].sharedMaterial;
        }

        ghostHighlighted = on;
        for (int i = 0; i < ghostRenderers.Length; i++)
        {
            var r = ghostRenderers[i];
            if (r == null) continue;
            r.sharedMaterial = on ? ghostActiveMaterial : ghostBaseMaterials[i];
        }

        LogToFile($"{name} GHOST colour -> {(on ? "green (in hand, snapping enabled)" : "resting")}");
    }

    void LateUpdate()
    {
        UpdateOutlineWidth();

        // Safety net: if the selection ended without selectExited reaching us, finish the release
        // from here. Otherwise the part would stay glued to the hand for good and the snap-back
        // would silently never run.
        if (held && grab != null && !grab.isSelected)
            FinishRelease();

        // Run the queued snap before the ghost check, so the ghost hides on the same frame the part
        // arrives home. Safe to do here: XRI has finished its detach handling by LateUpdate.
        if (pendingSnap)
        {
            pendingSnap = false;
            SnapHome();
        }

        RideTheHand();
        UpdateGhostVisibility();
    }

    /// <summary>
    /// The ghost marker tracks the part's distance from home every frame, so it lights up the
    /// moment the part is lifted off its slot and disappears again the instant it is back - no
    /// need to wait for a release. One rule, one place: the release path no longer touches it.
    /// </summary>
    void UpdateGhostVisibility()
    {
        if (ghost == null || !returnHome || !haveHome) return;

        float d = Vector3.Distance(transform.position, HomeWorldPosition());
        bool away = d > ghostShowDistance;
        if (ghost.activeSelf != away)
        {
            ghost.SetActive(away);
            LogToFile($"{name} GHOST {(away ? "shown" : "hidden")} at distance {d:F3} m");
        }

        SetGhostHighlight(away && draggingExternally);
    }

    /// <summary>
    /// Hold the part at exactly the offset it had from the hand when it was grabbed.
    /// XRI's own movement modes re-derive the object's pose every frame, and with these FBX parts
    /// (whose shared pivot sits at the engine centre rather than on the part) that produced a
    /// one-off drift at grab time, sliding the part until the controller reached its centre.
    /// Applying a fixed offset to the hand's frame instead cannot drift. Orientation is
    /// deliberately left untouched: rotation is frozen on these parts.
    /// </summary>
    void RideTheHand()
    {
        if (frozenInPlace) return;
        if (attachFrame == null || body == null) return;
        body.position = attachFrame.TransformPoint(grabOffset);

        // Logged to the file only - at 2 Hz it would otherwise drown the on-device log buffer.
        if (Time.realtimeSinceStartup >= nextHoldLog)
        {
            nextHoldLog = Time.realtimeSinceStartup + 0.5f;
            Vector3 home = HomeWorldPosition();
            LogToFile($"{name} HELD: pos={body.position.ToString("F3")} " +
                      $"home={home.ToString("F3")} " +
                      $"distance={Vector3.Distance(body.position, home):F3} m");
        }
    }
}
