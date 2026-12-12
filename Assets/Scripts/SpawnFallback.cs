using System.Collections;
using UnityEngine;

/// <summary>
/// One-shot safety net for the "model spawned behind me" failure.
///
/// EngineSpawnInFront places the model exactly once, relative to the head pose it measured at
/// start-up. That is right when the app is launched from inside the headset and wrong when it is
/// launched with the headset lying on a desk: the pose it froze is the desk pose, so after the
/// user picks the headset up the model can end up behind them, with no way to find it.
///
/// This component only reacts if the model was NEVER on screen during the first few seconds - a
/// model the user simply looked away from keeps its place, because <see cref="Renderer.isVisible"/>
/// latches the first time it is actually drawn. The re-placement happens once and never again.
/// </summary>
[DisallowMultipleComponent]
public class SpawnFallback : MonoBehaviour
{
    [Tooltip("How long to wait for the model to be drawn at least once.")]
    public float graceSeconds = 5f;
    [Tooltip("Distance in front of the head to re-place the model, in meters.")]
    public float replaceDistance = 1.4f;
    [Tooltip("Vertical offset from eye height when re-placing, in meters.")]
    public float heightOffset = -0.2f;

    bool seen;

    IEnumerator Start()
    {
        float deadline = Time.realtimeSinceStartup + graceSeconds;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (AnyRendererVisible()) { seen = true; break; }
            yield return new WaitForSeconds(0.25f);
        }

        if (seen)
        {
            Debug.Log("[SpawnFallback] model is on screen - leaving placement alone.");
            yield break;
        }

        var cam = Camera.main;
        if (cam == null)
        {
            Debug.LogWarning("[SpawnFallback] no Camera.main - cannot re-place the model.");
            yield break;
        }

        Vector3 forward = cam.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();

        transform.position = cam.transform.position + forward * replaceDistance
                            + Vector3.up * heightOffset;

        Vector3 toUser = cam.transform.position - transform.position;
        toUser.y = 0f;
        if (toUser.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.LookRotation(toUser.normalized, Vector3.up);

        Debug.Log($"[SpawnFallback] model was never drawn in {graceSeconds:F0}s - moved to " +
                  $"{transform.position} (camera at {cam.transform.position}, " +
                  $"fwd={cam.transform.forward}, cullingMask=0x{cam.cullingMask:X})");
    }

    bool AnyRendererVisible()
    {
        foreach (var r in GetComponentsInChildren<Renderer>(true))
            if (r != null && r.enabled && r.isVisible) return true;
        return false;
    }
}
