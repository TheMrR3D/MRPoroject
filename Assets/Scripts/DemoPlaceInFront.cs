using UnityEngine;

/// <summary>
/// Demo10 only: parks this object in front of the head when the scene starts.
///
/// The build cannot know where the player will stand, so the demo does what EngineInspect does -
/// measure the meshes, scale the model to the wanted length, turn it to face the user and put its
/// bounds centre on a point in front of the camera - but once, at startup, instead of on a click.
/// </summary>
[DisallowMultipleComponent]
public class DemoPlaceInFront : MonoBehaviour
{
    [Tooltip("Target length of the largest horizontal extent, in metres.")]
    public float targetLengthMeters = 1.05f;
    [Tooltip("Distance from the head to the model's centre, in metres.")]
    public float distanceMeters = 0.80f;
    [Tooltip("Vertical offset from eye height.")]
    public float heightOffsetMeters = -0.20f;
    [Tooltip("Extra yaw applied after turning the model to face the user.")]
    public float yawOffsetDegrees = 180f;

    Vector3 baseScale = Vector3.one;

    void Awake() => baseScale = transform.localScale;

    void Start() => Place();

    public void Place()
    {
        var cam = Camera.main;
        if (cam == null) cam = FindAnyObjectByType<Camera>();
        if (cam == null) return;

        Vector3 forward = cam.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();

        // Turn first, then size: measuring before the turn would make the scale depend on whatever
        // rotation the model was left in.
        transform.rotation = Quaternion.LookRotation(-forward, Vector3.up)
                             * Quaternion.Euler(0f, yawOffsetDegrees, 0f);

        transform.localScale = baseScale;
        if (TryWorldBounds(transform, out Bounds sized))
        {
            float horizontal = Mathf.Max(sized.size.x, sized.size.z);
            if (horizontal > 0.0001f)
                transform.localScale = baseScale * (targetLengthMeters / horizontal);
        }

        if (TryWorldBounds(transform, out Bounds placedBounds))
        {
            Vector3 target = cam.transform.position + forward * distanceMeters
                             + Vector3.up * heightOffsetMeters;
            transform.position += target - placedBounds.center;

            Debug.Log($"[DemoPlaceInFront] {name}: size={placedBounds.size.ToString("F3")} m " +
                      $"centre={placedBounds.center.ToString("F3")} scale={transform.lossyScale.ToString("F3")}");
        }
    }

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
