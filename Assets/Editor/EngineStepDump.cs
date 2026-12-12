using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Diagnostic: writes the engine step's hierarchy, components and view settings to a text
/// file, so the 1.4 rework is planned from the scene as it actually is instead of from guesses.</summary>
public static class EngineStepDump
{
    const string OutPath = "Builds/engine_step_dump.txt";

    [MenuItem("Tools/Aircraft/Dump Engine Step (1.3 scene)")]
    public static void DumpFromCommandLine()
    {
        var sb = new StringBuilder();
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/AircraftPartsTest13.unity",
            OpenSceneMode.Single);
        sb.AppendLine("=== SCENE " + scene.path + " ===");

        var view = Object.FindAnyObjectByType<AircraftViewMode>();
        if (view == null) { sb.AppendLine("no AircraftViewMode"); Flush(sb); return; }

        sb.AppendLine("--- AircraftViewMode ---");
        sb.AppendLine($"  bringPartToUser={view.bringPartToUser} partDropMeters={view.partDropMeters} " +
                      $"partYaw={view.partYawDegrees} skinExtraYaw={view.skinExtraYawDegrees} " +
                      $"engineExtraYaw={view.engineExtraYawDegrees}");
        sb.AppendLine($"  skinDistance={view.skinDistanceMeters} engineDistance={view.engineDistanceMeters} " +
                      $"minDistance={view.minDistanceMeters}");
        sb.AppendLine($"  engineAssemblyOffset={view.engineAssemblyOffset} skinAssemblyOffset={view.skinAssemblyOffset}");
        sb.AppendLine($"  overviewAssembly={(view.overviewAssembly != null ? view.overviewAssembly.name : "none")}");
        sb.AppendLine($"  skinAssembly={(view.skinAssembly != null ? view.skinAssembly.name : "none")}");
        sb.AppendLine($"  engineAssembly={(view.engineAssembly != null ? view.engineAssembly.name : "none")}");
        sb.AppendLine("  engineTargets:");
        if (view.engineTargets != null)
            foreach (var t in view.engineTargets)
                sb.AppendLine($"    {(t != null ? t.name : "null")}");
        sb.AppendLine("  engineDraggables:");
        if (view.engineDraggables != null)
            foreach (var d in view.engineDraggables)
                sb.AppendLine($"    {(d != null ? d.name + " (" + Path(d.transform) + ")" : "null")}");
        sb.AppendLine("  skinDetailSwaps: " + (view.skinDetailSwaps != null ? view.skinDetailSwaps.Length : 0));

        sb.AppendLine();
        sb.AppendLine("--- ENGINE ASSEMBLY TREE ---");
        if (view.engineAssembly != null) Walk(view.engineAssembly, 0, sb);

        sb.AppendLine();
        sb.AppendLine("--- SKIN ASSEMBLY TREE (depth 2) ---");
        if (view.skinAssembly != null) Walk(view.skinAssembly, 0, sb, 2);

        sb.AppendLine();
        sb.AppendLine("--- ENGINESTEP-RELATED COMPONENTS ANYWHERE ---");
        foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
        {
            if (mb == null) continue;
            var n = mb.GetType().Name;
            if (n != "EngineInspect" && n != "InPlaceLodSwap" && n != "FastenerGroup") continue;
            sb.AppendLine($"  {n} on {Path(mb.transform)} active={mb.gameObject.activeInHierarchy}");
        }

        Flush(sb);
        EditorSceneManager.CloseScene(scene, false);
    }

    static void Walk(Transform t, int depth, StringBuilder sb, int maxDepth = 99)
    {
        string pad = new string(' ', depth * 2 + 2);
        sb.AppendLine($"{pad}- {t.name} active={t.gameObject.activeSelf} " +
                      $"pos={t.position.ToString("F3")} scale={t.localScale.ToString("F3")}");
        foreach (var c in t.GetComponents<Component>())
        {
            if (c == null) { sb.AppendLine($"{pad}    <missing script>"); continue; }
            string extra = "";
            switch (c)
            {
                case PartToggleDrag drag:
                    extra = $" interaction={(drag.interaction != null ? drag.interaction.name : "null")} " +
                            $"resetOnOverview={drag.resetOnOverview} followHandRot={drag.followHandRotation}";
                    break;
                case PartInteraction pi:
                    extra = $" returnHome={pi.returnHome} " +
                            $"homeAnchor={(pi.homeAnchor != null ? Path(pi.homeAnchor) : "null")} " +
                            $"outline={(pi.outline != null ? pi.outline.name : "null")} " +
                            $"ghost={(pi.ghost != null ? pi.ghost.name : "null")} " +
                            $"inspect={(pi.inspect != null ? pi.inspect.name : "null")} " +
                            $"snapDistance={pi.snapDistance}";
                    break;
                case Collider col:
                    extra = $" ({col.GetType().Name} isTrigger={col.isTrigger} enabled={col.enabled})";
                    break;
                case MeshFilter mf:
                    extra = $" mesh={(mf.sharedMesh != null ? mf.sharedMesh.name + " verts=" + mf.sharedMesh.vertexCount : "null")}";
                    break;
            }
            sb.AppendLine($"{pad}    [{c.GetType().Name}]{extra}");
        }
        if (depth >= maxDepth) return;
        foreach (Transform child in t) Walk(child, depth + 1, sb, maxDepth);
    }

    static string Path(Transform t)
    {
        var s = t.name;
        var p = t.parent;
        while (p != null) { s = p.name + "/" + s; p = p.parent; }
        return s;
    }

    static void Flush(StringBuilder sb)
    {
        Directory.CreateDirectory("Builds");
        File.WriteAllText(OutPath, sb.ToString());
        Debug.Log("[Dump] written " + System.IO.Path.GetFullPath(OutPath));
    }
}
