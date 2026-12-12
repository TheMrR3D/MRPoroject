using UnityEngine;

/// <summary>
/// Swaps a part to its full-density package WITHOUT moving it anywhere.
///
/// The old close-up moved the copy in front of the head, which is why it read as "a test3 model
/// popped out of nowhere" instead of "I leaned in and saw the detail". Detail is now reached by
/// the camera push-in that <see cref="AircraftViewMode"/> performs for the mode the part belongs
/// to; this component only makes sure the dense mesh sits exactly where the decimated one sits, so
/// what the user leans towards is the part itself.
///
/// The copy also follows the in-place part while it is grabbed, so pulling a panel off does not
/// leave a ghost copy behind on the airframe.
/// </summary>
[DisallowMultipleComponent]
public class InPlaceLodSwap : MonoBehaviour
{
    [Tooltip("The decimated mesh that ships inside aircraft.fbx. It defines where the copy sits.")]
    public Transform inPlace;

    [Tooltip("Full-density package at scene root, disabled until the swap happens.")]
    public Transform highDetail;

    Renderer[] inPlaceRenderers;
    bool[] inPlaceWasEnabled;

    bool showing;
    Vector3 lastPos;
    Quaternion lastRot;

    public bool IsShowing => showing;

    void Awake()
    {
        if (inPlace == null) inPlace = transform;

        inPlaceRenderers = inPlace.GetComponentsInChildren<Renderer>(true);
        inPlaceWasEnabled = new bool[inPlaceRenderers.Length];
        for (int i = 0; i < inPlaceRenderers.Length; i++)
            inPlaceWasEnabled[i] = inPlaceRenderers[i] != null && inPlaceRenderers[i].enabled;

        if (highDetail != null) highDetail.gameObject.SetActive(false);
    }

    public void SetVisible(bool visible)
    {
        if (visible) Show();
        else Hide();
    }

    public void Show()
    {
        if (showing || highDetail == null || inPlace == null) return;

        showing = true;
        AlignToInPlace();
        highDetail.gameObject.SetActive(true);
        SetInPlaceVisible(false);

        Debug.Log($"[InPlaceLodSwap] {name}: dense copy now drawn in place of the airframe mesh " +
                  $"(copy at {highDetail.position.ToString("F3")}, scale {highDetail.lossyScale.x:F4})");
    }

    public void Hide()
    {
        if (!showing) return;
        showing = false;
        if (highDetail != null) highDetail.gameObject.SetActive(false);
        SetInPlaceVisible(true);
        Debug.Log($"[InPlaceLodSwap] {name}: back to the airframe mesh");
    }

    /// <summary>
    /// Move/scale the copy so its bounds coincide with the in-place part. The two meshes come from
    /// the same Blender object but are imported at their own scales, so matching by bounds is the
    /// only thing that survives an airframe that is itself normalised at run time.
    /// </summary>
    void AlignToInPlace()
    {
        if (highDetail == null || inPlace == null) return;

        highDetail.gameObject.SetActive(true);

        if (TryBounds(highDetail, out Bounds hi) && TryBounds(inPlace, out Bounds lo))
        {
            float a = MaxExtent(hi), b = MaxExtent(lo);
            if (a > 1e-6f && b > 1e-6f)
            {
                float ratio = b / a;
                if (Mathf.Abs(ratio - 1f) > 0.001f) highDetail.localScale *= ratio;
            }
        }

        highDetail.rotation = inPlace.rotation;

        if (TryBounds(highDetail, out Bounds hi2) && TryBounds(inPlace, out Bounds lo2))
            highDetail.position += lo2.center - hi2.center;

        lastPos = inPlace.position;
        lastRot = inPlace.rotation;
    }

    void LateUpdate()
    {
        if (!showing || highDetail == null || inPlace == null) return;

        // Only re-align when the part actually moves: the bounds walk is not free on a 1.6 M
        // triangle mesh, and while the panel hangs still there is nothing to follow.
        if ((inPlace.position - lastPos).sqrMagnitude > 1e-8f ||
            Quaternion.Angle(inPlace.rotation, lastRot) > 0.01f)
        {
            AlignToInPlace();
        }
    }

    void SetInPlaceVisible(bool visible)
    {
        if (inPlaceRenderers == null) return;
        for (int i = 0; i < inPlaceRenderers.Length; i++)
        {
            var r = inPlaceRenderers[i];
            if (r == null) continue;
            r.enabled = visible && inPlaceWasEnabled[i];
        }
    }

    static float MaxExtent(Bounds b) =>
        Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));

    /// <summary>
    /// Bounds from the meshes rather than from Renderer.bounds, so it works on a disabled object
    /// and ignores the outline / ghost shells (they are inactive while a part sits still).
    /// </summary>
    static bool TryBounds(Transform root, out Bounds bounds)
    {
        bool started = false;
        bounds = new Bounds();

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
        return started;
    }
}
