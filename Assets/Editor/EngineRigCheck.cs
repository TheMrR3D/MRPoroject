using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Dumps what the 发动机 scene actually contains at runtime, and specifically why the trigger
/// cannot drag the engine.
///
/// The scene references look complete - the Engine root carries XRGrabInteractable, a Rigidbody
/// and a BoxCollider, and the scene contains an instance of the XRI "XR Origin (XR Rig)" prefab
/// plus a PICO controller model prefab. So the failure is in the parts that are invisible when
/// reading the scene YAML: whether the rig's interactors exist and are ENABLED, whether their
/// select action is bound and whether the actions asset is switched on at all (an unenabled
/// InputActionAsset makes every controller button silently do nothing), whether an
/// XRInteractionManager is present, and whether the grab collider actually covers the model.
///
/// Input action bindings are read through SerializedObject rather than typed properties, because
/// the field names differ between XRI versions and a wrong name would throw instead of reporting.
/// </summary>
public static class EngineRigCheck
{
    const string ScenePath = "Assets/Scenes/EngineDemoEngine.unity";

    [MenuItem("Tools/EngineDemo/Diagnose Engine Rig")]
    public static void Diagnose()
    {
        EditorSceneManager.OpenScene(ScenePath);
        var log = new StringBuilder();
        log.AppendLine("[RigCheck] ===== HIERARCHY =====");

        foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            Walk(root.transform, 0, log);

        log.AppendLine("[RigCheck] ===== INTERACTORS =====");
        int interactors = 0, enabledInteractors = 0;
        foreach (var r in Object.FindObjectsByType<XRBaseInteractor>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            interactors++;
            if (r.isActiveAndEnabled) enabledInteractors++;

            log.AppendLine($"   {Path(r.gameObject)} [{r.GetType().Name}] " +
                           $"enabled={r.isActiveAndEnabled} " +
                           $"selectFilters={r.interactionLayers.value} " +
                           $"colliders={(r.hasSelection ? "hasSelection" : "-")}");

            // Whatever the version calls it, the action fields contain "Action" in the name.
            var so = new SerializedObject(r);
            var it = so.GetIterator();
            while (it.NextVisible(true))
            {
                if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                if (!it.name.ToLowerInvariant().Contains("action")) continue;
                var val = it.objectReferenceValue;
                log.AppendLine($"      {it.name} = {(val != null ? val.name + " (" + val.GetType().Name + ")" : "NULL")}");
            }
        }
        log.AppendLine($"   total interactors = {interactors}, enabled = {enabledInteractors}");

        log.AppendLine("[RigCheck] ===== MANAGER / ACTION ASSETS =====");
        foreach (var m in Object.FindObjectsByType<UnityEngine.XR.Interaction.Toolkit.XRInteractionManager>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
            log.AppendLine($"   manager on {Path(m.gameObject)} enabled={m.isActiveAndEnabled}");
        foreach (var mgr in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (mgr == null) continue;
            string tn = mgr.GetType().Name;
            if (!tn.Contains("InputActionManager") && !tn.Contains("InputActionAsset")) continue;
            log.AppendLine($"   {tn} on {Path(mgr.gameObject)} enabled={mgr.isActiveAndEnabled}");
        }

        log.AppendLine("[RigCheck] ===== ENGINE GRAB SETUP =====");
        var engine = GameObject.Find("Engine");
        if (engine == null) { log.AppendLine("   !! no Engine object"); }
        else
        {
            foreach (var c in engine.GetComponents<Collider>())
                log.AppendLine($"   collider {c.GetType().Name} enabled={c.enabled} isTrigger={c.isTrigger} " +
                               $"bounds(world) center={c.bounds.center} size={c.bounds.size}");

            Bounds model = new Bounds();
            bool first = true;
            foreach (var mr in engine.GetComponentsInChildren<Renderer>(true))
            {
                if (first) { model = mr.bounds; first = false; } else model.Encapsulate(mr.bounds);
            }
            log.AppendLine($"   model renderer bounds center={model.center} size={model.size}");

            var rb = engine.GetComponent<Rigidbody>();
            log.AppendLine($"   rigidbody={(rb != null ? $"kinematic={rb.isKinematic} gravity={rb.useGravity} constraints={rb.constraints}" : "NONE")}");

            var grab = engine.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
            if (grab != null)
                log.AppendLine($"   grab interactable: enabled={grab.isActiveAndEnabled} " +
                               $"layers={grab.interactionLayers.value} colliders={grab.colliders.Count} " +
                               $"enabled={grab.enabled}");
            else
                log.AppendLine("   !! no XRGrabInteractable on Engine root");
        }

        Debug.Log(log.ToString());
        Debug.Log("[RigCheck] ===== DONE =====");
    }

    static void Walk(Transform t, int depth, StringBuilder log)
    {
        var comps = new StringBuilder();
        foreach (var c in t.GetComponents<Component>())
        {
            if (c == null) { comps.Append("MISSING!, "); continue; }
            comps.Append(c.GetType().Name).Append(", ");
        }
        log.AppendLine($"   {new string(' ', depth * 2)}{t.name}  [{comps.ToString().TrimEnd(' ', ',')}]  active={t.gameObject.activeSelf}");
        for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), depth + 1, log);
    }

    static string Path(GameObject go)
    {
        string p = go.name;
        var t = go.transform.parent;
        while (t != null) { p = t.name + "/" + p; t = t.parent; }
        return p;
    }
}
