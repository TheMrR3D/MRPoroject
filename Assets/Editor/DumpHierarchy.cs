using UnityEditor;
using UnityEngine;

/// <summary>Diagnostic: prints an imported model's transform hierarchy together with mesh and
/// renderer bounds, so it is clear where the geometry actually lives (transform vs mesh data).</summary>
public static class DumpHierarchy
{
    [MenuItem("Tools/EngineDemo/Dump Model Hierarchy")]
    public static void Dump()
    {
        DumpModel("Assets/Models/EngineTex2/engine_tex2.fbx");
    }

    [MenuItem("Tools/EngineDemo/Dump test3 Scene Hierarchy")]
    public static void DumpScene()
    {
        var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
            "Assets/Scenes/EngineDemoTest3.unity");
        var engine = GameObject.Find("Engine");
        if (engine == null) { Debug.LogError("[DumpHierarchy] no 'Engine' object in the scene"); return; }
        Debug.Log("[DumpHierarchy] ===== EngineDemoTest3 scene =====");
        Walk(engine.transform, 0);
    }

    static void DumpModel(string path)
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (go == null) { Debug.LogError("[DumpHierarchy] cannot load " + path); return; }

        Debug.Log($"[DumpHierarchy] ===== {path} =====");
        Walk(go.transform, 0);
    }

    static void Walk(Transform t, int depth)
    {
        string pad = new string(' ', depth * 2);
        var l = t.localPosition;
        var s = t.localScale;
        var e = t.localEulerAngles;
        var ls = t.lossyScale;

        string info = $"{pad}- {t.name}\n" +
                      $"{pad}    localPos=({l.x:F4},{l.y:F4},{l.z:F4})  localScale=({s.x:F4},{s.y:F4},{s.z:F4})  localEuler=({e.x:F1},{e.y:F1},{e.z:F1})\n" +
                      $"{pad}    lossyScale=({ls.x:F4},{ls.y:F4},{ls.z:F4})";

        var mf = t.GetComponent<MeshFilter>();
        if (mf != null && mf.sharedMesh != null)
        {
            var mb = mf.sharedMesh.bounds;
            info += $"\n{pad}    mesh '{mf.sharedMesh.name}' verts={mf.sharedMesh.vertexCount} " +
                    $"meshBounds centre=({mb.center.x:F3},{mb.center.y:F3},{mb.center.z:F3}) " +
                    $"size=({mb.size.x:F3},{mb.size.y:F3},{mb.size.z:F3})";
        }

        var mr = t.GetComponent<MeshRenderer>();
        if (mr != null)
        {
            var wb = mr.bounds;
            info += $"\n{pad}    renderer bounds centre=({wb.center.x:F3},{wb.center.y:F3},{wb.center.z:F3}) " +
                    $"size=({wb.size.x:F3},{wb.size.y:F3},{wb.size.z:F3})";
        }

        Debug.Log(info);

        foreach (Transform child in t)
            Walk(child, depth + 1);
    }
}
