using UnityEngine;

/// <summary>
/// LOD swap for the turbofan, so the part matches the test3 demo the moment the user picks it up.
///
/// Why a swap is needed at all: the airframe is normalised to 2.4 m, which leaves the engine 194 mm
/// across. At the 0.9 m presentation distance that is ~12 deg of view - roughly 250 px of eye
/// buffer - so the 4K maps and 366 k triangles it already has are being thrown away by mipmapping
/// before they reach the display. test3 shows the same engine at 1.4 m / 1.0 m, i.e. ~70 deg and
/// ~1400 px, using the 1.35 M-triangle engine_tex2 build with its own five 4K material sets.
///
/// So: the mesh that came with aircraft.fbx stays in place inside the airframe (cheap, and it is
/// what the silhouette and the ghost marker are built from), and grabbing the part hides it and
/// shows the high-detail build, grown to the test3 framing and parked in front of the head.
/// Releasing restores the in-place mesh. Nothing is decimated and no texture is resampled - the
/// two versions simply never draw at the same time.
/// </summary>
[DisallowMultipleComponent]
public class EngineInspect : MonoBehaviour
{
    [Header("Detail levels")]
    [Tooltip("Mesh that ships inside aircraft.fbx. Hidden while the high-detail copy is shown.")]
    public Transform lowDetail;
    [Tooltip("engine_tex2 build - the 1.35 M-triangle asset the test3 demo uses.")]
    public Transform highDetail;

    [Header("test3 framing")]
    [Tooltip("Target length of the largest horizontal extent, in metres. test3 uses 1.4.")]
    public float targetLengthMeters = 1.4f;
    [Tooltip("Distance from the head to the model's centre, in metres. test3 uses 1.0.")]
    public float distanceMeters = 1.0f;
    [Tooltip("Vertical offset from eye height. test3 sits the engine low, at -0.45.")]
    public float heightOffsetMeters = -0.45f;
    [Tooltip("Presentation yaw. test3 turns the engine side-on so the nacelle and pipes face the user.")]
    public float yawOffsetDegrees = 90f;

    [Header("Behaviour")]
    [Tooltip("Keep the close-up parked in front of the head. Without this it stays where it was " +
             "placed, so turning away from that spot loses it - which is exactly what made the " +
             "working parts look 'missing'.")]
    public bool followHead = true;

    Renderer[] lowRenderers;
    bool[] lowWasEnabled;
    // Pick colliders of the in-place casing, parked while the close-up is open - see
    // HideLowColliders().
    Collider[] lowColliders;
    bool[] lowColliderWasEnabled;
    bool showing;
    // Authored scale, captured once. Framing is applied as baseScale * ratio, never as a multiply
    // of whatever the scale happens to be, so repeated entries land on the same size.
    Vector3 baseScale = Vector3.one;
    // world offset from the model's bounds centre to its transform origin, cached at Enter so the
    // follow pass costs one vector add per frame instead of a full bounds rebuild.
    Vector3 centreOffset;

    public bool IsShowing => showing;

    void Awake()
    {
        if (lowDetail == null) lowDetail = transform;

        // Renderer.enabled, not SetActive: this GameObject carries the Rigidbody and the
        // XRGrabInteractable, and deactivating it mid-grab would cancel the very selection that
        // asked for the swap.
        lowRenderers = lowDetail.GetComponentsInChildren<Renderer>(true);
        lowWasEnabled = new bool[lowRenderers.Length];
        for (int i = 0; i < lowRenderers.Length; i++)
            lowWasEnabled[i] = lowRenderers[i] != null && lowRenderers[i].enabled;

        if (highDetail != null)
        {
            baseScale = highDetail.localScale;
            highDetail.gameObject.SetActive(false);
        }
    }

    /// <summary>Hide the in-place mesh, show the high-detail build at the test3 framing.</summary>
    public void Enter(Camera cam)
    {
        BootTrace.Write($"EngineInspect.Enter cam={(cam != null ? cam.name : "null")}");
        if (highDetail == null)
        {
            Debug.LogWarning("[EngineInspect] no high-detail object assigned - nothing to swap in.");
            return;
        }
        if (cam == null) cam = Camera.main;
        if (cam == null) cam = Object.FindAnyObjectByType<Camera>();
        if (cam == null)
        {
            Debug.LogError("[EngineInspect] no camera - cannot frame the high-detail engine.");
            return;
        }

        // Already open. Enter() frames the copy from wherever the head is at that moment, so a
        // second call - a stray trigger landing on the casing while the player is turning a screw -
        // teleported the whole engine to a fresh spot in front of them mid-lesson.
        if (showing)
        {
            Debug.Log("[EngineInspect] already showing - framing left untouched");
            return;
        }

        showing = true;
        SetLowVisible(false);
        HideLowColliders();

        var hi = highDetail;
        // Detach so the airframe's normalisation scale (2.4 m / 0.71 m) does not multiply the
        // framing below; the copy is posed in world space from here on.
        hi.SetParent(null, true);
        hi.gameObject.SetActive(true);

        // 1. orientation first: flat forward, turned to face the user, then the presentation yaw
        Vector3 forward = cam.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();

        hi.rotation = Quaternion.LookRotation(-forward, Vector3.up)
                      * Quaternion.Euler(0f, yawOffsetDegrees, 0f);

        // 2. size, measured in the pose it is about to be shown in and always from the authored
        // scale. Scaling after the turn used to make the ratio depend on the rotation the model was
        // left in, so the engine crept larger or smaller on every entry, and every part with it.
        hi.localScale = baseScale;
        if (TryWorldBounds(hi, out Bounds sized))
        {
            float maxHorizontal = Mathf.Max(sized.size.x, sized.size.z);
            if (maxHorizontal > 0.0001f) hi.localScale = baseScale * (targetLengthMeters / maxHorizontal);
        }

        // 3. position: measured from the bounds CENTRE, same rule as AircraftSpawn
        if (TryWorldBounds(hi, out Bounds placed))
        {
            Vector3 target = cam.transform.position + forward * distanceMeters
                             + Vector3.up * heightOffsetMeters;
            hi.position += target - placed.center;

            // What the follow pass has to add on top of the target point: the model's pivot sits far
            // from the middle of its geometry (Blender origin), and this is that difference. Reading
            // it off `placed.center` instead - which has just been teleported to the target - sends
            // the copy sliding metres away on the very next frame, which is exactly how the reveal
            // ended up parked three metres off to the left in the headset.
            centreOffset = hi.position - target;

            Debug.Log($"[EngineInspect] engaged {name}: cam={(cam != null ? cam.name : "null")} " +
                      $"camPos={cam.transform.position.ToString("F3")} " +
                      $"size={placed.size.ToString("F3")} m " +
                      $"centre={placed.center.ToString("F3")} " +
                      $"centreOffset={centreOffset.ToString("F3")} " +
                      $"distance={Vector3.Distance(placed.center, cam.transform.position):F2} m");
        }

        // 4. the screws read their axis and spin centre in Start, which only ever runs on the first
        // entry - every later entry re-poses and rescales the model under them, so they are told to
        // read it again here. Without this the driver no longer connects on the second visit.
        var screws = hi.GetComponentsInChildren<ScrewBolt>(true);
        for (int i = 0; i < screws.Length; i++)
            if (screws[i] != null) screws[i].Recapture();
    }

    void LateUpdate()
    {
        if (!showing || !followHead || highDetail == null) return;

        var cam = Camera.main;
        if (cam == null) return;

        Vector3 forward = cam.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();

        Vector3 want = cam.transform.position + forward * distanceMeters
                       + Vector3.up * heightOffsetMeters + centreOffset;

        // Smoothed, not snapped: a hard pose every frame reads as the part being glued to the eye.
        float k = 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime);
        highDetail.position = Vector3.Lerp(highDetail.position, want, k);
    }

    /// <summary>Back to the mesh that lives in the airframe.</summary>
    public void Exit()
    {
        if (!showing) return;
        showing = false;
        if (highDetail != null) highDetail.gameObject.SetActive(false);
        ShowLowColliders();
        SetLowVisible(true);
        Debug.Log("[EngineInspect] released - high-detail copy hidden, in-place mesh restored.");
    }

    /// <summary>
    /// The in-place casing goes on drawing nothing while the close-up is open, but its pick
    /// colliders stay right where the player reaches in to work on the screws. A trigger pressed
    /// near that spot then "clicked" an invisible shell and re-opened the close-up on top of them.
    /// The colliders are parked with the renderers and restored on the way out.
    /// </summary>
    void HideLowColliders()
    {
        if (lowDetail == null) return;

        lowColliders = lowDetail.GetComponentsInChildren<Collider>(true);
        lowColliderWasEnabled = new bool[lowColliders.Length];
        int closed = 0;

        for (int i = 0; i < lowColliders.Length; i++)
        {
            var c = lowColliders[i];
            if (c == null) continue;
            lowColliderWasEnabled[i] = c.enabled;
            if (!c.enabled) continue;
            c.enabled = false;
            closed++;
        }

        Debug.Log($"[EngineInspect] {closed} in-place pick collider(s) parked with the hidden mesh");
    }

    void ShowLowColliders()
    {
        if (lowColliders == null) return;

        int reopened = 0;
        for (int i = 0; i < lowColliders.Length; i++)
        {
            var c = lowColliders[i];
            if (c == null) continue;
            if (lowColliderWasEnabled == null || i >= lowColliderWasEnabled.Length) continue;
            if (!lowColliderWasEnabled[i]) continue;

            // A part the view mode has switched off must stay off: this restore only undoes what
            // HideLowColliders() itself closed.
            var drag = c.GetComponentInParent<PartToggleDrag>();
            if (drag != null && !drag.IsInteractable) continue;

            c.enabled = true;
            reopened++;
        }

        lowColliders = null;
        lowColliderWasEnabled = null;
        Debug.Log($"[EngineInspect] {reopened} in-place pick collider(s) restored");
    }

    void SetLowVisible(bool visible)
    {
        if (lowRenderers == null) return;
        for (int i = 0; i < lowRenderers.Length; i++)
        {
            var r = lowRenderers[i];
            if (r == null) continue;
            r.enabled = visible && lowWasEnabled[i];
        }
    }

    /// <summary>
    /// Bounds of a subtree, computed from the meshes rather than from Renderer.bounds, so it works
    /// while the object is still disabled - Renderer.bounds is not reliable before the first draw
    /// and the swap happens before that.
    /// </summary>
    static bool TryWorldBounds(Transform root, out Bounds bounds)
    {
        bool started = false;
        bounds = new Bounds();

        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf == null || mf.sharedMesh == null) continue;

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
        return started;
    }
}
