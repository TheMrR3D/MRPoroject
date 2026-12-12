using System.Collections;
using UnityEngine;

/// <summary>
/// Placement for the take-apart aircraft.
///
/// EngineSpawnInFront (used by the engine demos) puts the ROOT TRANSFORM a fixed distance in front
/// of the head. That is right for models whose geometry is centred on their own origin, and wrong
/// here: every part of this aircraft shares one pivot at the model origin, so the visible aircraft
/// sits ~0.5 model-units away from that pivot. Placing the pivot at 1.6 m therefore put the
/// aircraft somewhere else entirely - which is what "parts are outside the MR range" was.
///
/// This one works from the rendered BOUNDS instead: scale to the requested size, turn to face the
/// user, then translate so the bounds CENTRE lands at the requested point in front of the head.
/// Distance and size then mean what they say.
/// </summary>
[DisallowMultipleComponent]
public class AircraftSpawn : MonoBehaviour
{
    [Header("Size")]
    [Tooltip("Target length of the largest horizontal extent, in metres.")]
    public float targetLengthMeters = 2.4f;

    [Header("Placement")]
    [Tooltip("Requested distance from the head to the model's CENTRE, in metres.")]
    public float distanceMeters = 1.0f;
    [Tooltip("Never let the model's near edge come closer than this, in metres. At 2.4 m the " +
             "airframe's half-depth is ~1.2 m, so a 1 m centre distance alone would put half of it " +
             "behind the user's head; the centre is pushed back just enough to keep this standoff.")]
    public float minStandoffMeters = 0.3f;
    [Tooltip("Vertical offset from eye height (negative = below eye level).")]
    public float heightOffsetMeters = -0.15f;
    [Tooltip("Extra yaw after turning to face the user. A long airframe reads best side-on.")]
    public float yawOffsetDegrees = 90f;
    [Tooltip("Shifts the model along the view direction on top of the distance above, in metres. " +
             "Negative brings it towards the user.")]
    public float approachOffsetMeters = 0f;
    [Tooltip("Shifts the model sideways in the user's frame, in metres. Positive is to the user's " +
             "RIGHT, negative to their LEFT.")]
    public float lateralOffsetMeters = 0f;

    [Header("Overview presentation")]
    [Tooltip("Airframe shown in the whole-aircraft view. Wired by the scene builder.")]
    public Transform overviewAssembly;
    [Tooltip("Extra scale for that airframe only, applied AFTER the size normalisation above. " +
             "The take-apart assemblies therefore keep the size their close-ups were tuned at.")]
    public float overviewExtraScale = 1f;
    [Tooltip("Presentation yaw for that airframe, in degrees, applied after the normalisation so it " +
             "cannot inflate the bounds the size is measured from. Negative turns it " +
             "counter-clockwise seen from above.")]
    public float overviewExtraYawDegrees = 0f;
    [Tooltip("Extra offset for that airframe only, in aircraft space (metres). Positive y lifts it.")]
    public Vector3 overviewExtraOffset;

    [Header("Fallback")]
    [Tooltip("If the model was never drawn within this many seconds (headset was on a desk when the " +
             "app started), place it again using the pose the head has now.")]
    public float regraceSeconds = 5f;

    const float MinEyeHeight = 1.00f;
    const float MaxEyeHeight = 2.50f;

    /// <summary>
    /// True once the airframe has been scaled and placed. The mode switcher waits for this before
    /// it frames a close-up, otherwise it would measure a part that is still sitting at the
    /// model's import pose and push the camera to the wrong place.
    /// </summary>
    public bool IsPlaced { get; private set; }

    IEnumerator Start()
    {
        // Grazing-angle surfaces are exactly where a single mip sample sparkles; this costs nothing.
        QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;

        // The parts are adjacent chunks of one airframe, so their box colliders overlap. Without
        // this the physics engine resolves the overlap by shoving the parts apart on the first
        // frame - which reads as "the aircraft slowly falls apart by itself".
        var colliders = GetComponentsInChildren<Collider>(true);
        int pairs = 0;
        for (int i = 0; i < colliders.Length; i++)
            for (int j = i + 1; j < colliders.Length; j++)
            {
                Physics.IgnoreCollision(colliders[i], colliders[j], true);
                pairs++;
            }
        Debug.Log($"[AircraftSpawn] part-vs-part collisions disabled ({colliders.Length} colliders, {pairs} pairs)");

        Camera cam = null;
        Vector3 lastPose = Vector3.zero;
        int stableFrames = 0;
        float deadline = Time.realtimeSinceStartup + 30f;

        while (Time.realtimeSinceStartup < deadline)
        {
            cam = Camera.main;
            if (cam != null)
            {
                Vector3 p = cam.transform.position;
                bool plausible = p.y > MinEyeHeight && p.y < MaxEyeHeight;
                if (plausible && (p - lastPose).sqrMagnitude < 0.0025f) stableFrames++;
                else stableFrames = 0;
                lastPose = p;
                if (stableFrames >= 20) break;
            }
            yield return null;
        }

        cam = cam != null ? cam : Camera.main;
        if (cam == null)
        {
            Debug.LogError("[AircraftSpawn] Camera.main is NULL - cannot place the aircraft.");
            yield break;
        }
        Debug.Log($"[AircraftSpawn] pose settled after {stableFrames} stable frame(s), " +
                  $"camera at {cam.transform.position}, fwd={cam.transform.forward}");

        yield return new WaitForSeconds(0.2f);
        Place(cam, "initial");

        // Same idea as SpawnFallback: launched with the headset lying somewhere, the pose above is
        // that of a desk, and the aircraft can end up behind the user. Only re-place if it was
        // never drawn at all, and only once.
        float redeadline = Time.realtimeSinceStartup + regraceSeconds;
        while (Time.realtimeSinceStartup < redeadline)
        {
            if (AnyRendererVisible())
            {
                Debug.Log("[AircraftSpawn] model is on screen - placement kept.");
                yield break;
            }
            yield return new WaitForSeconds(0.25f);
        }

        cam = Camera.main;
        if (cam != null)
        {
            Debug.Log("[AircraftSpawn] model was never drawn - re-placing with the current pose.");
            Place(cam, "fallback");
        }
    }

    void Place(Camera cam, string reason)
    {
        // 1. size: normalize the largest horizontal extent
        Bounds b = WorldBounds();
        float maxHorizontal = Mathf.Max(b.size.x, b.size.z);
        if (maxHorizontal > 0.0001f)
        {
            float s = targetLengthMeters / maxHorizontal;
            transform.localScale *= s;
            Debug.Log($"[AircraftSpawn] ({reason}) scale x{s:F3} -> target length {targetLengthMeters:F2} m");
        }

        // 2. orientation: flat forward, turned to face the user, then the presentation yaw
        Vector3 forward = cam.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();

        Vector3 toUser = -forward;
        transform.rotation = Quaternion.LookRotation(toUser, Vector3.up)
                             * Quaternion.Euler(0f, yawOffsetDegrees, 0f);

        // 3. position: measured from the BOUNDS CENTRE, not from the pivot the parts share.
        b = WorldBounds();
        Vector3 ext = b.extents;
        float halfDepth = Mathf.Abs(ext.x * forward.x) + Mathf.Abs(ext.y * forward.y)
                          + Mathf.Abs(ext.z * forward.z);
        float centreDist = Mathf.Max(distanceMeters, minStandoffMeters + halfDepth);

        // "Right" as seen by the user, so a lateral offset reads the same however they are facing.
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

        Vector3 target = cam.transform.position
                         + forward * (centreDist + approachOffsetMeters)
                         + right * lateralOffsetMeters
                         + Vector3.up * heightOffsetMeters;
        transform.position += target - b.center;

        b = WorldBounds();
        float actual = Vector3.Distance(b.center, cam.transform.position);
        Debug.Log($"[AircraftSpawn] ({reason}) placed: size={b.size.ToString("F3")} " +
                  $"centre={b.center.ToString("F3")} distanceToCentre={actual:F2} m " +
                  $"nearEdge={actual - halfDepth:F2} m farEdge={actual + halfDepth:F2} m " +
                  $"offset(approach={approachOffsetMeters:F2} lateral={lateralOffsetMeters:F2}) " +
                  $"{(centreDist > distanceMeters + 0.001f ? "(pushed back to keep standoff)" : "")}");

        // Applied after the normalisation on purpose: scaling or turning the overview airframe
        // before it would only change the bounds the normaliser measures, and it would pick a
        // smaller scale to compensate. The take-apart assemblies are left alone, so their close-up
        // framing still matches the parts.
        if (overviewAssembly != null)
        {
            if (!Mathf.Approximately(overviewExtraScale, 1f))
                overviewAssembly.localScale = Vector3.one * overviewExtraScale;

            if (!Mathf.Approximately(overviewExtraYawDegrees, 0f))
                overviewAssembly.localRotation = Quaternion.Euler(0f, overviewExtraYawDegrees, 0f);

            if (overviewExtraOffset != Vector3.zero)
            {
                // The offset is authored in metres of the room, not of the aircraft's local space:
                // the normalisation scale above would otherwise multiply it (0.5 m of lift became
                // 1.7 m the moment the rig scale changed).
                Vector3 s = transform.lossyScale;
                overviewAssembly.localPosition = new Vector3(
                    overviewExtraOffset.x / Mathf.Max(0.0001f, s.x),
                    overviewExtraOffset.y / Mathf.Max(0.0001f, s.y),
                    overviewExtraOffset.z / Mathf.Max(0.0001f, s.z));
            }

            Debug.Log($"[AircraftSpawn] overview airframe: scale x{overviewExtraScale:F2}, " +
                      $"yaw {overviewExtraYawDegrees:F0} deg, lift {overviewExtraOffset.y:F2} m " +
                      "(take-apart parts keep their working size)");
        }

        IsPlaced = true;
    }

    Bounds WorldBounds()
    {
        bool started = false;
        Bounds acc = new Bounds();
        foreach (var r in GetComponentsInChildren<Renderer>())   // active only: ghosts/outlines off
        {
            if (r == null || !r.enabled) continue;
            if (!started) { acc = r.bounds; started = true; }
            else acc.Encapsulate(r.bounds);
        }
        return acc;
    }

    bool AnyRendererVisible()
    {
        foreach (var r in GetComponentsInChildren<Renderer>(true))
            if (r != null && r.enabled && r.isVisible) return true;
        return false;
    }
}
