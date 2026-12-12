using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 2.6: the wooden parts tray that sits on the player's right.
///
/// Every part that comes off the engine has a silhouette on the tray. Drag a part to within
/// <see cref="snapMeters"/> of its own silhouette and it clicks into the slot. Screws are the
/// exception: they are not dragged here at all, they fly over by themselves the moment they are
/// 2 cm out of their hole (see <see cref="ScrewBolt.boardSlot"/>), which is why their slots are
/// marked <see cref="Slot.automatic"/>.
///
/// The tray follows the head while the close-up is open, exactly like the engine does - "on the
/// right" has to stay true however the player turns - so filled slots are re-posed from their
/// silhouette every frame instead of being written once.
/// </summary>
[DisallowMultipleComponent]
public class PartsBoard : MonoBehaviour
{
    [Serializable]
    public class Slot
    {
        [Tooltip("Shown in the log only.")]
        public string label;
        [Tooltip("The silhouette. Its origin is the slot, and it is where the part has to arrive.")]
        public Transform ghost;
        [Tooltip("The real part that belongs in this slot.")]
        public Transform part;
        [Tooltip("Screws fill their own slot as they come out; they are never dragged here.")]
        public bool automatic;

        [NonSerialized] public bool filled;
        [NonSerialized] public Vector3 localCentre;
        [NonSerialized] public float longestMeters;
        [NonSerialized] public float fit = 1f;
        [NonSerialized] public Vector3 originalLocalScale = Vector3.one;
        [NonSerialized] public Vector3 centreOffsetWorld;
        [NonSerialized] public Quaternion fillRotation = Quaternion.identity;
        [NonSerialized] public Renderer[] ghostRenderers;
        [NonSerialized] public bool ghostVisible = true;
    }

    [Header("Placement")]
    [Tooltip("Where the tray is put the first time the close-up opens, relative to the head. It is " +
             "fixed there for the rest of the step: straight out to the right, facing the player " +
             "the way they were standing when it appeared.")]
    public float distanceMeters = 0.05f;
    public float rightOffsetMeters = 0.58f;
    public float heightOffsetMeters = -0.05f;
    public float yawOffsetDegrees = 0f;
    [Tooltip("Roll about the tray's own face normal, i.e. how the tray is turned on the wall it " +
             "hangs on. Negative turns it clockwise as the player sees it.")]
    public float rollDegrees = 0f;
    [Tooltip("Keep turning the tray to face the player after it has been placed. Off on purpose: a " +
             "tray that keeps turning reads as a screen glued to the view.")]
    public bool faceHead;
    [Tooltip("Clearance kept between the board face and the deepest part of each part, in metres.")]
    public float surfaceClearanceMeters = 0.008f;

    [Header("Slots")]
    [Tooltip("How close the part's geometry centre has to get to its silhouette to click in.")]
    public float snapMeters = 0.03f;
    [Tooltip("A single radius cannot serve every part: a 55 cm tube is carried at full size while its " +
             "silhouette on the tray is only ~10 cm, so lining the two up to within 3 cm is not " +
             "something a hand can do. The radius used is the larger of snapMeters and this fraction " +
             "of the part's longest side.")]
    public float snapMetersPerMetreOfPart = 0.22f;
    [Tooltip("How far a filled part may drift before it is considered taken off again.")]
    public float releaseMeters = 0.20f;
    [Tooltip("Side of one cell on the tray, in metres.")]
    public float cellMeters = 0.13f;
    [Tooltip("Longest side a part is scaled to when it sits on the tray.")]
    public float contentMeters = 0.095f;
    public int columns = 4;
    public Slot[] slots = new Slot[0];

    [Header("Visuals")]
    [Tooltip("The wooden backing. Scaled to the tray size at layout time.")]
    public Transform boardFrame;
    [Tooltip("Parent of the silhouettes. Hidden as a whole when the close-up is closed.")]
    public Transform visuals;

    [Header("Source")]
    [Tooltip("The close-up engine. The tray is only shown while it is on screen.")]
    public EngineInspect inspect;

    [Header("Diagnostics")]
    public bool logDiagnostics = true;

    [Header("Silhouette highlight")]
    [Tooltip("Colour a slot's silhouette turns while its part is being carried towards it.")]
    public Color highlightColor = new Color(0.25f, 0.95f, 0.65f, 0.9f);
    [Tooltip("Emission multiplier for that highlight.")]
    public float highlightBoost = 2.2f;

    MaterialPropertyBlock highlightBlock;
    bool laidOut;
    bool placed;
    bool visible;
    float nextTrackLogAt;

    void Awake()
    {
        if (inspect == null) inspect = FindAnyObjectByType<EngineInspect>();

        // Straight to the object: SetVisible() early-returns when the flag already matches, and the
        // flag starts at false - that is exactly how the wooden frame ended up lying on the floor
        // of the overview the tray was not even shown in.
        if (visuals != null) visuals.gameObject.SetActive(false);
        visible = false;
    }

    /// <summary>The slot a part belongs to, or null when the tray does not carry it.</summary>
    public Slot SlotFor(Transform part)
    {
        if (part == null || slots == null) return null;
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] != null && slots[i].part == part) return slots[i];
        return null;
    }

    void LateUpdate()
    {
        // After the engine's own follow pass would be ideal; the order is not guaranteed, but a
        // one-frame difference is invisible at the speed the head actually moves.
        bool open = inspect == null || inspect.IsShowing;
        SetVisible(open);
        if (!open)
        {
            placed = false;     // the next visit puts the tray back beside the head
            return;
        }

        if (!laidOut) Layout();
        if (!placed) PlaceOnce();
        if (faceHead) FaceHead();
        TrackParts();
    }

    void SetVisible(bool on)
    {
        if (visible == on) return;
        visible = on;
        if (visuals != null) visuals.gameObject.SetActive(on);
    }

    /// <summary>
    /// Measures every part, sizes the tray for them and puts the silhouettes in a grid. Runs once,
    /// after the close-up engine has been framed: the parts are re-scaled on entering the lesson,
    /// so anything measured at build time would be the wrong size here.
    /// </summary>
    void Layout()
    {
        laidOut = true;
        if (slots == null || slots.Length == 0) return;

        int rows = Mathf.Max(1, Mathf.CeilToInt(slots.Length / (float)Mathf.Max(1, columns)));

        for (int i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (slot == null || slot.part == null || slot.ghost == null) continue;

            if (TryWorldBounds(slot.part, out Bounds bounds))
            {
                slot.localCentre = slot.part.InverseTransformPoint(bounds.center);
                float extent = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
                slot.longestMeters = extent;
                // Screws are never scaled on the tray - they fly over at the size they came out at,
                // so their silhouette has to be that size too.
                slot.fit = slot.automatic || extent < 0.0001f
                    ? 1f
                    : Mathf.Clamp(contentMeters / extent, 0.02f, 4f);
            }
            else
            {
                slot.localCentre = Vector3.zero;
                slot.longestMeters = 0f;
                slot.fit = 1f;
            }

            // Silhouette: same size as the part it stands for, laid out on the tray's own plane.
            slot.ghost.localScale = slot.part.lossyScale * slot.fit;
            slot.ghost.localRotation = slot.part.rotation;
            slot.ghostRenderers = slot.ghost.GetComponentsInChildren<Renderer>(true);
        }

        float width = columns * cellMeters;
        float height = rows * cellMeters;

        if (boardFrame != null)
        {
            // The frame is a unit cube: localScale is the size in metres.
            boardFrame.localScale = new Vector3(width, height, 0.02f);
            boardFrame.localPosition = new Vector3(0f, 0f, -0.012f);
        }

        for (int i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (slot == null || slot.ghost == null) continue;

            int column = i % Mathf.Max(1, columns);
            int row = i / Mathf.Max(1, columns);
            slot.ghost.localPosition = new Vector3(
                (column - (columns - 1) * 0.5f) * cellMeters,
                ((rows - 1) * 0.5f - row) * cellMeters,
                0.012f);
        }

        if (logDiagnostics)
        {
            var sizes = new List<string>();
            for (int i = 0; i < slots.Length; i++)
            {
                var s = slots[i];
                if (s == null || s.part == null) continue;
                sizes.Add($"{s.label}:fit={s.fit:F2}");
            }
            Debug.Log($"[PartsBoard] laid out {slots.Length} slot(s), {columns}x{rows} cells of " +
                      $"{cellMeters:F3} m, tray {width:F2} x {height:F2} m | {string.Join(", ", sizes)}");
        }
    }

    /// <summary>
    /// Puts the tray beside the head once, when the close-up opens. From then on the position is
    /// fixed in the room: hovering it after the head turned kept it glued to the edge of the view.
    /// </summary>
    void PlaceOnce()
    {
        var cam = Camera.main;
        if (cam == null) cam = FindAnyObjectByType<Camera>();
        if (cam == null) return;

        Vector3 forward = FlatForward(cam);
        Vector3 right = Vector3.Cross(Vector3.up, forward);

        Vector3 position = cam.transform.position
                           + forward * distanceMeters
                           + right * rightOffsetMeters
                           + Vector3.up * heightOffsetMeters;

        // Position first: the facing is measured FROM the tray TO the head, and the tray now hangs
        // beside the player instead of in front of them - turning it to -forward left its front
        // pointing straight behind the player.
        transform.position = position;
        transform.rotation = FacingRotation(cam);
        placed = true;

        // Only now is the board's own facing known, which is what the per-slot clearance is
        // measured against - see FitDepth().
        FitDepths();

        if (logDiagnostics)
            Debug.Log($"[PartsBoard] hovering at {position.ToString("F3")} " +
                      $"(right {rightOffsetMeters:F2} m, forward {distanceMeters:F2} m, " +
                      $"height {heightOffsetMeters:F2} m)");
    }

    /// <summary>Only the facing keeps up with the player; the tray itself does not move.</summary>
    void FaceHead()
    {
        var cam = Camera.main;
        if (cam == null) cam = FindAnyObjectByType<Camera>();
        if (cam == null) return;

        float k = 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime);
        transform.rotation = Quaternion.Slerp(transform.rotation, FacingRotation(cam), k);
    }

    static Vector3 FlatForward(Camera cam)
    {
        Vector3 forward = cam.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        return forward.normalized;
    }

    /// <summary>The tray's front (its +Z) points at the player, wherever the tray happens to hang.</summary>
    Quaternion FacingRotation(Camera cam)
    {
        Vector3 toHead = cam.transform.position - transform.position;
        toHead.y = 0f;
        if (toHead.sqrMagnitude < 0.0001f) toHead = -FlatForward(cam);

        return Quaternion.LookRotation(toHead.normalized, Vector3.up)
               * Quaternion.Euler(0f, yawOffsetDegrees, 0f)
               * Quaternion.Euler(0f, 0f, rollDegrees);
    }

    /// <summary>Front surface of the wooden board, in the tray's own space.</summary>
    float BoardFrontZ()
    {
        if (boardFrame == null) return 0.005f;
        return boardFrame.localPosition.z + Mathf.Abs(boardFrame.localScale.z) * 0.5f;
    }

    /// <summary>
    /// Pushes a slot's silhouette far enough out of the board that its part cannot sink into it.
    ///
    /// Everything is parked with its geometry CENTRE on the silhouette, and a half-ring is a solid
    /// 10 cm shell - placing that centre on the board face buries half the part in the wood. The
    /// depth is measured per part, from the box corner that reaches furthest back towards the board.
    /// </summary>
    void FitDepth(Slot slot)
    {
        if (slot == null || slot.part == null || slot.ghost == null) return;

        Vector3 normal = transform.forward;      // the tray's own +Z, pointing at the player
        Vector3 centre = slot.part.TransformPoint(slot.localCentre);

        float behind = 0f;
        if (TryWorldBounds(slot.part, out Bounds bounds))
        {
            Vector3 e = bounds.extents;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = bounds.center + new Vector3(
                    (i & 1) == 0 ? -e.x : e.x,
                    (i & 2) == 0 ? -e.y : e.y,
                    (i & 4) == 0 ? -e.z : e.z);
                behind = Mathf.Max(behind, -Vector3.Dot(corner - centre, normal));
            }
        }

        Vector3 local = slot.ghost.localPosition;
        local.z = BoardFrontZ() + behind + surfaceClearanceMeters;
        slot.ghost.localPosition = local;
    }

    void FitDepths()
    {
        if (slots == null) return;
        for (int i = 0; i < slots.Length; i++) FitDepth(slots[i]);
    }

    void TrackParts()
    {
        if (slots == null) return;

        for (int i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            if (slot == null || slot.part == null || slot.ghost == null) continue;

            Vector3 centre = slot.part.TransformPoint(slot.localCentre);
            float distance = Vector3.Distance(centre, slot.ghost.position);
            // Big parts are carried at full size but laid out on the tray at ~10 cm, so the hand has
            // no way of lining up a 55 cm tube to 3 cm: the reach grows with the part (see
            // snapMetersPerMetreOfPart). Small parts keep the plain snapMeters.
            float reach = Mathf.Max(snapMeters, slot.longestMeters * snapMetersPerMetreOfPart);

            if (slot.automatic)
            {
                // Automatic slots are the screws, and they are no longer flown in by themselves: the
                // player carries each one on the driver tip and presses the trigger over the
                // silhouette (PlaceAutomatic does the snapping). Filling on proximity here would hide
                // the target the player is aiming at, and would seat the screw without them asking.
                continue;
            }

            var drag = slot.part.GetComponent<PartToggleDrag>();
            bool held = drag != null && drag.IsDragging;

            if (slot.filled)
            {
                if (held || distance > releaseMeters)
                {
                    Unfill(slot);
                    continue;
                }
                PlaceOnSlot(slot);
                continue;
            }

            if (held && logDiagnostics && Time.unscaledTime >= nextTrackLogAt)
            {
                nextTrackLogAt = Time.unscaledTime + 0.4f;
                Debug.Log($"[PartsBoard] {slot.label} carried: {distance:F3} m from its silhouette " +
                          $"(reach {reach:F3} m, part {slot.longestMeters:F3} m long)");
            }

            if (held && distance <= reach) Fill(slot);
        }
    }

    void Fill(Slot slot)
    {
        // Out of the hand first: while a part is dragged its own LateUpdate writes the pose, so
        // anything the tray wrote would be overwritten the same frame. returnHome is switched off
        // for the length of that call only - it is what makes PartInteraction snap a released part
        // back onto the engine - and then restored, because EngineCourse reads IsOffHome off it to
        // decide whether the clamp has left its slot. Leaving it off froze the lesson on "A group
        // not finished" for ever.
        var interaction = slot.part.GetComponent<PartInteraction>();
        bool hadReturnHome = interaction != null && interaction.returnHome;
        if (interaction != null) interaction.returnHome = false;

        var drag = slot.part.GetComponent<PartToggleDrag>();
        if (drag != null) drag.EndDrag();

        if (interaction != null) interaction.returnHome = hadReturnHome;

        slot.originalLocalScale = slot.part.localScale;
        slot.part.localScale = slot.originalLocalScale * slot.fit;
        FitDepth(slot);      // the part just got smaller: its clearance from the board changed too

        slot.fillRotation = slot.part.rotation;
        slot.centreOffsetWorld = slot.fillRotation
                                 * Vector3.Scale(slot.part.lossyScale, slot.localCentre);

        slot.filled = true;
        PlaceOnSlot(slot);
        SetGhostVisible(slot, false);

        if (logDiagnostics) Debug.Log($"[PartsBoard] {slot.label} snapped into its slot");
    }

    void Unfill(Slot slot)
    {
        slot.part.localScale = slot.originalLocalScale;
        slot.filled = false;
        SetGhostVisible(slot, true);

        if (logDiagnostics) Debug.Log($"[PartsBoard] {slot.label} taken off the tray");
    }

    void PlaceOnSlot(Slot slot)
    {
        Vector3 position = slot.ghost.position - slot.centreOffsetWorld;
        slot.part.SetPositionAndRotation(position, slot.fillRotation);

        // These parts carry a kinematic Rigidbody; writing the transform alone is what the rest of
        // the project already works around.
        var body = slot.part.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.position = position;
            body.rotation = slot.fillRotation;
        }
    }

    /// <summary>
    /// Seats a carried part in its silhouette without a grab: used by <see cref="ScrewBolt"/> once the
    /// player presses the trigger over the right slot.
    /// </summary>
    public void PlaceAutomatic(Transform part)
    {
        var slot = SlotFor(part);
        if (slot == null || slot.filled) return;
        Fill(slot);
        SetHighlight(part, false);
    }

    /// <summary>Takes a seated part back out - the tray shows its silhouette again.</summary>
    public void ReleaseAutomatic(Transform part)
    {
        var slot = SlotFor(part);
        if (slot == null || !slot.filled) return;
        Unfill(slot);
        SetHighlight(part, false);
    }

    /// <summary>
    /// Brightens the silhouette of a part's slot while that part is being carried towards it, so the
    /// destination is obvious without taking the eyes off the screw.
    /// </summary>
    public void SetHighlight(Transform part, bool on)
    {
        var slot = SlotFor(part);
        if (slot == null || slot.ghost == null) return;

        if (slot.ghostRenderers == null || slot.ghostRenderers.Length == 0)
            slot.ghostRenderers = slot.ghost.GetComponentsInChildren<Renderer>(true);

        highlightBlock ??= new MaterialPropertyBlock();

        for (int i = 0; i < slot.ghostRenderers.Length; i++)
        {
            var r = slot.ghostRenderers[i];
            if (r == null) continue;

            if (!on)
            {
                r.SetPropertyBlock(null);
                continue;
            }

            highlightBlock.Clear();
            highlightBlock.SetColor("_BaseColor", highlightColor);
            highlightBlock.SetColor("_Color", highlightColor);
            highlightBlock.SetColor("_EmissionColor", highlightColor * highlightBoost);
            r.SetPropertyBlock(highlightBlock);
        }

        if (logDiagnostics)
            Debug.Log($"[PartsBoard] {slot.label} silhouette " + (on ? "highlighted" : "released"));
    }

    void SetGhostVisible(Slot slot, bool on)
    {
        if (slot.ghostRenderers == null || slot.ghostVisible == on) return;
        slot.ghostVisible = on;
        for (int i = 0; i < slot.ghostRenderers.Length; i++)
            if (slot.ghostRenderers[i] != null) slot.ghostRenderers[i].enabled = on;
    }

    static bool TryWorldBounds(Transform root, out Bounds bounds)
    {
        bool any = false;
        bounds = default;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || !r.enabled) continue;
            // The lesson's green outline shells are separate visuals; they would inflate the box.
            if (r.gameObject.name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (!any) { bounds = r.bounds; any = true; }
            else bounds.Encapsulate(r.bounds);
        }
        return any;
    }
}
