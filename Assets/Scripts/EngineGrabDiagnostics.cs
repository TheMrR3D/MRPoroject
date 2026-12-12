using System.Text;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Reports, from inside the running app, where the grab chain breaks.
///
/// "The trigger does nothing" has four distinct causes that look identical from the outside:
///   1. no XRInteractionManager in the scene - nothing mediates interaction at all,
///   2. the controllers' interactors are disabled - XRInputModalityManager switches between
///      controllers and hands, and this rig has hand tracking enabled but hand interactors are
///      NOT set up, so a hand-modality session has nothing that can grab,
///   3. hover never happens - the ray/volume never reaches the collider, which is a geometry or
///      layer problem,
///   4. hover happens but select does not - the trigger is not bound to the select action.
/// Guessing between these wastes a rebuild per guess, so this logs the state of each link once a
/// second and every hover/select event as it fires. One run then points at the exact link.
/// </summary>
public class EngineGrabDiagnostics : MonoBehaviour
{
    XRGrabInteractable grab;
    StringBuilder sb;
    float nextReport;
    int hoverIn, hoverOut, selectIn, selectOut;

    void Start()
    {
        sb = new StringBuilder();

        grab = GetComponent<XRGrabInteractable>();
        if (grab != null)
        {
            grab.hoverEntered.AddListener(_ => { hoverIn++; Debug.Log("[GrabDiag] HOVER ENTER on Engine"); });
            grab.hoverExited.AddListener(_ => { hoverOut++; Debug.Log("[GrabDiag] hover exit"); });
            grab.selectEntered.AddListener(_ =>
            {
                selectIn++;
                Debug.Log("[GrabDiag] ### SELECT ENTER on Engine - trigger works ###");
            });
            grab.selectExited.AddListener(_ => { selectOut++; Debug.Log("[GrabDiag] select exit"); });
        }

        // Give placement time to finish (EngineSpawnInFront waits for a stable head pose) before
        // the first report, otherwise the collider is measured at its pre-scale size.
        nextReport = Time.realtimeSinceStartup + 6f;
        Debug.Log("[GrabDiag] armed");
    }

    void Update()
    {
        if (Time.realtimeSinceStartup < nextReport) return;
        nextReport = Time.realtimeSinceStartup + 2f;

        sb.Clear();
        sb.AppendLine($"[GrabDiag] t={Time.realtimeSinceStartup:F0}s " +
                      $"hover in/out={hoverIn}/{hoverOut} select in/out={selectIn}/{selectOut}");

        // 1. manager
        var manager = FindFirstObjectByType<XRInteractionManager>(FindObjectsInactive.Include);
        sb.AppendLine($"   manager = {(manager != null ? manager.name + " enabled=" + manager.isActiveAndEnabled : "NONE (!!)")}");

        // 2. interactors and their live state
        int total = 0, enabledCount = 0;
        foreach (var it in FindObjectsByType<XRBaseInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            total++;
            if (it.isActiveAndEnabled) enabledCount++;
            sb.AppendLine($"   interactor {it.GetType().Name,-22} on '{it.name}' " +
                          $"enabled={it.isActiveAndEnabled} activeGO={it.gameObject.activeInHierarchy} " +
                          $"hover={it.interactablesHovered.Count} sel={it.interactablesSelected.Count} " +
                          $"layers={it.interactionLayers.value}");
        }
        sb.AppendLine($"   interactors total={total} enabled={enabledCount}");

        // 3. hand vs controller modality: which rig objects are switched on
        foreach (var name in new[] { "Left Controller", "Right Controller", "Left Hand", "Right Hand", "HandLeft", "HandRight" })
        {
            var go = GameObject.Find(name);
            if (go != null) sb.AppendLine($"   rig '{name}' activeInHierarchy={go.activeInHierarchy}");
        }

        // 4. the collider the ray must actually hit
        var col = GetComponent<Collider>();
        sb.AppendLine(col != null
            ? $"   Engine collider {col.GetType().Name} enabled={col.enabled} bounds(center={col.bounds.center} size={col.bounds.size})"
            : "   Engine collider NONE (!!)");
        sb.AppendLine(grab != null
            ? $"   grab interactable enabled={grab.isActiveAndEnabled} colliders={grab.colliders.Count} layers={grab.interactionLayers.value}"
            : "   grab interactable NONE (!!)");

        Debug.Log(sb.ToString());
    }
}
