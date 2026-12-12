using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Verifies that replacing engine_tex2.fbx with the decimated rebuild did not break anything.
///
/// A model swap is the one operation that can silently wreck a scene: Unity derives mesh file IDs
/// from the node names and (with sortHierarchyByName on) their sorted order, and the existing
/// test2 / test3 / engine scenes look their parts up by name. If a name, a mesh or a material
/// slot shifted, the parts would come back with missing meshes or pink materials - and nothing
/// would report it.
///
/// So this checks the three things that actually matter, in order of severity:
///   1. does the engine scene still have its four parts, each with a material and a mesh,
///   2. did the decimation actually land (bounds + vertex counts),
///   3. do the materials still carry their textures and the MR tuning.
/// It also repairs the textures if the re-import dropped them, since ImportViaMaterialDescription
/// re-reads material properties from the FBX and Blender writes a different node setup than the
/// original exporter did.
///
/// Menu: Tools / EngineDemo / Verify Engine Model Swap
/// </summary>
public static class EngineModelSwapCheck
{
    const string FbxPath = "Assets/Models/EngineTex2/engine_tex2.fbx";
    const string ScenePath = "Assets/Scenes/EngineDemoEngine.unity";
    const string MaterialFolder = "Assets/Models/EngineTex2/Materials";
    const string ModelFolder = "Assets/Models/EngineTex2";
    const string GeneratedFolder = ModelFolder + "/Generated";

    // material name -> (base, normal, metallic) source pngs
    static readonly string[,] TexMap =
    {
        { "Material_0",     "Image_0.png",     "Image_2.png",     "Image_1_MetallicSmooth.png" },
        { "Material_0.002", "Image_0.002.png", "Image_2.002.png", "Image_1.002_MetallicSmooth.png" },
        { "Material_0.004", "Image_0.004.png", "Image_2.004.png", "Image_1.004_MetallicSmooth.png" },
    };

    [MenuItem("Tools/EngineDemo/Verify Engine Model Swap")]
    public static void Verify()
    {
        AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceUpdate);

        var log = new StringBuilder();
        log.AppendLine("[ModelSwapCheck] ===== MODEL =====");

        foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(FbxPath))
        {
            var mesh = asset as Mesh;
            if (mesh == null) continue;
            log.AppendLine($"   mesh '{mesh.name}' verts={mesh.vertexCount} " +
                           $"boundsSize=({mesh.bounds.size.x:F2}, {mesh.bounds.size.y:F2}, " +
                           $"{mesh.bounds.size.z:F2})");
        }

        log.AppendLine("[ModelSwapCheck] ===== MATERIALS =====");
        var guids = AssetDatabase.FindAssets("t:Material", new[] { MaterialFolder });
        foreach (var g in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(g);
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) continue;
            var baseMap = mat.GetTexture("_BaseMap");
            var bump = mat.GetTexture("_BumpMap");
            var metal = mat.GetTexture("_MetallicGlossMap");
            log.AppendLine($"   {mat.name,-18} base={(baseMap != null ? baseMap.name : "MISSING")} " +
                           $"bump={(bump != null ? "ok" : "MISSING")} " +
                           $"metal={(metal != null ? "ok" : "MISSING")} " +
                           $"_BumpScale={mat.GetFloat("_BumpScale"):F2} " +
                           $"_Smoothness={mat.GetFloat("_Smoothness"):F2}");

            RepairIfNeeded(mat, path, log);
        }

        log.AppendLine("[ModelSwapCheck] ===== SCENE " + ScenePath + " =====");
        var scene = EditorSceneManager.OpenScene(ScenePath);
        var engine = GameObject.Find("Engine");
        if (engine == null)
        {
            log.AppendLine("   !! no 'Engine' object - the scene lost it");
        }
        else
        {
            foreach (Transform child in engine.transform)
            {
                var mr = child.GetComponentInChildren<MeshRenderer>(true);
                var mf = child.GetComponentInChildren<MeshFilter>(true);
                string matName = "NO MATERIAL";
                if (mr != null && mr.sharedMaterial != null) matName = mr.sharedMaterial.name;
                string meshInfo = "NO MESH";
                if (mf != null && mf.sharedMesh != null)
                    meshInfo = $"'{mf.sharedMesh.name}' verts={mf.sharedMesh.vertexCount}";
                log.AppendLine($"   {child.name,-16} mesh={meshInfo}  material={matName}  " +
                               $"active={child.gameObject.activeSelf}");
            }
        }

        Debug.Log(log.ToString());
        Debug.Log("[ModelSwapCheck] ===== DONE =====");
    }

    /// <summary>
    /// test3 needs its own check because, unlike the display scene, its parts carry scene-owned
    /// components (PartInteraction, and the outline / ghost / homeAnchor links on them). Those are
    /// references from the SCENE into the FBX prefab, so they only survive if the FBX's node file
    /// IDs came back identical after the swap. A dangling one would leave a part that no longer
    /// highlights or returns home, with no error anywhere.
    /// </summary>
    [MenuItem("Tools/EngineDemo/Verify test3 Scene After Swap")]
    public static void VerifyTest3()
    {
        const string scenePath = "Assets/Scenes/EngineDemoTest3.unity";
        EditorSceneManager.OpenScene(scenePath);

        var engine = GameObject.Find("Engine");
        if (engine == null) { Debug.LogError("[SwapCheck] test3 has no 'Engine' object"); return; }

        Debug.Log($"[SwapCheck] ===== {scenePath} =====");
        int problems = 0;
        foreach (Transform child in engine.transform)
        {
            var mr = child.GetComponentInChildren<MeshRenderer>(true);
            var mf = child.GetComponentInChildren<MeshFilter>(true);
            string meshInfo = (mf != null && mf.sharedMesh != null)
                ? $"'{mf.sharedMesh.name}' v={mf.sharedMesh.vertexCount}" : "NO MESH";
            string matName = (mr != null && mr.sharedMaterial != null)
                ? mr.sharedMaterial.name : "NO MATERIAL";

            var pi = child.GetComponent<PartInteraction>();
            string links = "no PartInteraction";
            if (pi != null)
            {
                links = $"outline={(pi.outline != null ? "ok" : "NULL")} " +
                        $"ghost={(pi.ghost != null ? "ok" : "none")} " +
                        $"homeAnchor={(pi.homeAnchor != null ? "ok" : "none")} " +
                        $"returnHome={pi.returnHome}";
                if (pi.outline == null) problems++;
            }

            Debug.Log($"   {child.name,-16} {meshInfo,-28} mat={matName,-16} {links}");
        }
        Debug.Log($"[SwapCheck] test3 finished with {problems} dangling link(s)");
    }

    static void RepairIfNeeded(Material mat, string matPath, StringBuilder log)
    {
        string baseName = mat.name;
        int row = -1;
        for (int i = 0; i < TexMap.GetLength(0); i++)
            if (TexMap[i, 0] == baseName) row = i;
        if (row < 0) return;

        var baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{ModelFolder}/{TexMap[row, 1]}");
        var normTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{ModelFolder}/{TexMap[row, 2]}");
        var metalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(
            $"{GeneratedFolder}/{TexMap[row, 3]}");

        bool changed = false;
        if (mat.GetTexture("_BaseMap") == null && baseTex != null)
        {
            mat.SetTexture("_BaseMap", baseTex);
            changed = true;
            log.AppendLine($"      -> repaired _BaseMap on {mat.name}");
        }
        if (mat.GetTexture("_BumpMap") == null && normTex != null)
        {
            mat.SetTexture("_BumpMap", normTex);
            changed = true;
            log.AppendLine($"      -> repaired _BumpMap on {mat.name}");
        }
        if (mat.GetTexture("_MetallicGlossMap") == null && metalTex != null)
        {
            mat.SetTexture("_MetallicGlossMap", metalTex);
            changed = true;
            log.AppendLine($"      -> repaired _MetallicGlossMap on {mat.name}");
        }

        // The MR tuning must survive too, or the sparkle comes straight back.
        if (mat.GetFloat("_BumpScale") > 0.5f)
        {
            mat.SetFloat("_BumpScale", 0.5f);
            changed = true;
        }
        if (mat.GetFloat("_Smoothness") > 0.8f)
        {
            mat.SetFloat("_Smoothness", 0.8f);
            changed = true;
        }
        if (mat.HasProperty("_SmoothnessTextureChannel") &&
            mat.GetFloat("_SmoothnessTextureChannel") != 0f)
        {
            mat.SetFloat("_SmoothnessTextureChannel", 0f);
            changed = true;
        }

        if (changed)
        {
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
        }
    }
}
