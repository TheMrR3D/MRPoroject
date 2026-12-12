using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Runtime placement for the Engine demo.
/// Waits for XR tracking, then places the engine in front of the user's head
/// (regardless of where the XR Origin ended up after recentering),
/// normalizes its size to a configurable length, and faces it toward the user.
/// </summary>
public class EngineSpawnInFront : MonoBehaviour
{
    [Header("Size")]
    [Tooltip("Target length (largest horizontal dimension) in meters.")]
    public float targetLengthMeters = 1.4f;

    [Header("Placement")]
    [Tooltip("Distance in front of the user's head, in meters.")]
    public float distanceMeters = 1.8f;
    [Tooltip("Vertical offset from head height (negative = below eye level).")]
    public float heightOffsetMeters = -0.25f;
    [Tooltip("Extra yaw applied after the engine has been turned to face the user, in degrees. " +
             "Use it to present the engine side-on instead of nose-on.")]
    public float yawOffsetDegrees = 0f;

    /// <summary>Plausible worn eye height. The tracking origin is floor-relative on PICO, so a
    /// headset resting on a desk reports roughly 0.3-0.9 m and only a worn one reports 1.0 m+.
    /// Waiting for that floor-relative height means the model is placed in front of where the
    /// user is actually looking, not in front of wherever the headset happened to be lying.</summary>
    const float MinEyeHeight = 1.00f;
    const float MaxEyeHeight = 2.50f;

    IEnumerator Start()
    {
        // Anisotropic filtering has TWO gates. The per-texture one is the texture importer's aniso
        // level (the engine's textures were all imported at 1, i.e. off). This is the other one:
        // the quality level can override it, and ForceEnable is the only value that wins over a
        // texture that has anisotropy disabled. Setting it here costs nothing and means the fix
        // cannot be silently cancelled by a quality setting.
        //
        // It matters because the engine's grazing-angle surfaces - cowlings, pipes, the nacelle -
        // are exactly where a single-mip sample under-samples one screen axis and sparkles, and
        // that is MSAA's blind spot: MSAA multisamples geometry coverage, not shading.
        // Read before writing, so the log actually reports what the quality level was.
        var anisoWas = QualitySettings.anisotropicFiltering;
        QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
        Debug.Log($"[EngineSpawnInFront] anisotropic filtering forced on " +
                  $"(quality level was '{anisoWas}')");

        Debug.Log("[EngineSpawnInFront] Start - waiting for a stable XR head pose...");

        // The four parts are adjacent chunks of ONE engine, so their (box) colliders overlap
        // heavily. Left to itself the physics engine resolves that overlap by shoving the parts
        // apart, which reads as the whole model slowly sliding around. They are a single rigid
        // assembly, so disable part-vs-part collisions. Grabbing and raycasts are unaffected -
        // Physics.IgnoreCollision only removes contact response between these collider pairs.
        var partColliders = GetComponentsInChildren<Collider>(true);
        int pairs = 0;
        for (int i = 0; i < partColliders.Length; i++)
        {
            for (int j = i + 1; j < partColliders.Length; j++)
            {
                Physics.IgnoreCollision(partColliders[i], partColliders[j], true);
                pairs++;
            }
        }
        Debug.Log($"[EngineSpawnInFront] part-vs-part collisions disabled ({partColliders.Length} colliders, {pairs} pairs)");

        // Grab tuning for the drag variant, where the Rigidbody sits on this root object.
        //
        // XRGrabInteractable.Detach() only writes velocities back when throwOnDetach is TRUE;
        // with it disabled the Rigidbody simply keeps whatever velocity it built up while being
        // dragged. With no gravity, no floor and almost no damping, the model then spins in
        // place forever. So: lock rotation outright, and explicitly zero the velocities the
        // moment the trigger is released.
        var rootBody = GetComponent<Rigidbody>();
        if (rootBody != null)
        {
            rootBody.constraints |= RigidbodyConstraints.FreezeRotation;
            foreach (var grab in GetComponentsInChildren<XRGrabInteractable>(true))
                grab.selectExited.AddListener(OnGrabReleased);
            Debug.Log("[EngineSpawnInFront] grab tuning: rotation frozen, release velocity zeroing armed");
        }

        Camera cam = null;
        Vector3 lastPose = Vector3.zero;
        int stableFrames = 0;
        float deadline = Time.realtimeSinceStartup + 30f;

        // Require a plausible height held steady across ~0.35 s before trusting the pose.
        // The 30 s cap only exists so a headset left on a desk still ends up placing the model.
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
            Debug.LogError("[EngineSpawnInFront] Camera.main is NULL - cannot place engine. " +
                           "Check that the XR camera is tagged MainCamera and its cullingMask includes the model layer.");
            yield break;
        }
        Debug.Log($"[EngineSpawnInFront] pose settled after {stableFrames} stable frames. " +
                  $"camera '{cam.name}' at {cam.transform.position}, fwd={cam.transform.forward}, " +
                  $"cullingMask=0x{cam.cullingMask:X}");

        yield return new WaitForSeconds(0.2f);

        // 1. Normalize size: scale so the largest horizontal extent matches target length.
        var renderers = GetComponentsInChildren<Renderer>();
        Debug.Log($"[EngineSpawnInFront] renderers={renderers.Length}");
        if (renderers.Length > 0)
        {
            var bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            Debug.Log($"[EngineSpawnInFront] worldBounds size={bounds.size} center={bounds.center}");
            float maxHorizontal = Mathf.Max(bounds.size.x, bounds.size.z);
            if (maxHorizontal > 0.001f)
            {
                float s = targetLengthMeters / maxHorizontal;
                transform.localScale *= s;
                Debug.Log($"[EngineSpawnInFront] scale x{s:F3} -> targetLength {targetLengthMeters}m");
            }
        }
        else
        {
            Debug.LogError("[EngineSpawnInFront] NO RENDERERS FOUND under Engine root - model did not instantiate!");
        }

        // 2. Place in front of head: flat forward direction only (ignore head pitch).
        PlaceInFront(cam);

        // 3. Done. The model is placed exactly once and then left alone - it must not drift,
        //    spin or get re-placed behind the user's back. (Earlier revisions re-placed it
        //    whenever the head moved >3 m away, which read as "the engine keeps moving".)
        Debug.Log($"[EngineSpawnInFront] placement complete, model is static at {transform.position}");

        // Observation only - never moves anything. Proves the model really is stationary.
        float nextCheck = Time.realtimeSinceStartup + 15f;
        while (true)
        {
            yield return new WaitForSeconds(5f);
            if (Time.realtimeSinceStartup < nextCheck) continue;
            nextCheck = Time.realtimeSinceStartup + 15f;
            Debug.Log($"[EngineSpawnInFront] static-check pos={transform.position} " +
                      $"rotEuler={transform.eulerAngles} scale={transform.localScale.x:F3}");
        }
    }

    void PlaceInFront(Camera cam)
    {
        Vector3 forward = cam.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();

        transform.position = cam.transform.position + forward * distanceMeters + Vector3.up * heightOffsetMeters;

        // Face the user (yaw only).
        Vector3 toUser = cam.transform.position - transform.position;
        toUser.y = 0f;
        if (toUser.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.LookRotation(toUser.normalized, Vector3.up);

        // Optional extra yaw on top of that, to present the engine side-on rather than nose-on.
        if (!Mathf.Approximately(yawOffsetDegrees, 0f))
            transform.rotation *= Quaternion.Euler(0f, yawOffsetDegrees, 0f);

        Debug.Log($"[EngineSpawnInFront] placed at {transform.position}, " +
                  $"camera at {cam.transform.position}, scale {transform.localScale}");
    }

    /// <summary>
    /// Trigger released: stop the model dead where it is. Needed because
    /// XRGrabInteractable.Detach() leaves the Rigidbody's velocity untouched when
    /// throwOnDetach is false, so any motion picked up while dragging would simply continue.
    /// </summary>
    void OnGrabReleased(SelectExitEventArgs args)
    {
        var rb = GetComponent<Rigidbody>();
        if (rb == null) return;

        rb.linearVelocity = Vector3.zero;
        rb.angularVelocity = Vector3.zero;

        Debug.Log($"[EngineSpawnInFront] trigger released - velocities zeroed, holding at {transform.position}");
    }
}

/// <summary>
/// Slowly rotates the engine around Y when no part is being grabbed.
/// (Moved out of the Editor assembly so it actually runs in the player build.)
/// </summary>
public class EngineAutoRotate : MonoBehaviour
{
    public float degPerSec = 8f;

    bool held;
    void Update()
    {
        held = false;
        foreach (var grab in GetComponentsInChildren<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>(true))
        {
            if (grab.isSelected) { held = true; break; }
        }
        if (!held) transform.Rotate(Vector3.up, degPerSec * Time.deltaTime, Space.World);
    }
}
