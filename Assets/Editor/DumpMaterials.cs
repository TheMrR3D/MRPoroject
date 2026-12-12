using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>Diagnostic only: dumps how Unity imported the engine materials and which
/// textures ended up on which shader properties.</summary>
public static class DumpMaterials
{
    static readonly string[] Models =
    {
        "Assets/Models/Engine/engine.fbx",
        "Assets/Models/EngineTex/engine_tex.fbx",
        "Assets/Models/EngineTex2/engine_tex2.fbx",
    };

    static readonly string[] TexProps =
    {
        "_BaseMap", "_BaseColorMap", "_MainTex",
        "_BumpMap", "_NormalMap",
        "_MetallicGlossMap", "_SpecGlossMap", "_SpecularGlossinessTexture",
        "_OcclusionMap", "_EmissionMap", "_ParallaxMap",
    };

    [MenuItem("Tools/EngineDemo/Dump Imported Materials")]
    public static void Dump()
    {
        var sb = new StringBuilder();

        foreach (var path in Models)
        {
            sb.AppendLine("========================================================");
            sb.AppendLine("MODEL " + path);

            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (importer != null)
            {
                sb.AppendLine($"  importer: materialImportMode={importer.materialImportMode} " +
                              $"materialLocation={importer.materialLocation} " +
                              $"materialName={importer.materialName}");
            }

            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) { sb.AppendLine("  !! could not load"); continue; }

            foreach (var mr in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = mr.GetComponent<MeshFilter>();
                long tris = (mf != null && mf.sharedMesh != null)
                    ? mf.sharedMesh.triangles.Length / 3L : -1;
                sb.AppendLine($"  RENDERER {mr.name} tris={tris} mats={mr.sharedMaterials.Length}");

                foreach (var mat in mr.sharedMaterials)
                {
                    if (mat == null) { sb.AppendLine("    <null material>"); continue; }
                    sb.AppendLine($"    MATERIAL '{mat.name}' shader='{mat.shader.name}'");

                    var so = new SerializedObject(mat);
                    var saved = so.FindProperty("m_SavedProperties");
                    if (saved != null)
                    {
                        var floats = saved.FindPropertyRelative("m_Floats");
                        if (floats != null)
                        {
                            for (int i = 0; i < floats.arraySize; i++)
                            {
                                var e = floats.GetArrayElementAtIndex(i);
                                string key = e.FindPropertyRelative("first").stringValue;
                                if (key == "_Metallic" || key == "_Smoothness" ||
                                    key == "_Glossiness" || key == "_BumpScale" ||
                                    key == "_Surface" || key == "_WorkflowMode")
                                {
                                    var v = e.FindPropertyRelative("second");
                                    sb.AppendLine($"      float {key} = {v.floatValue}");
                                }
                            }
                        }
                    }

                    foreach (var prop in TexProps)
                    {
                        var t = mat.GetTexture(prop);
                        if (t == null) continue;
                        var ti = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) as TextureImporter;
                        sb.AppendLine($"      tex {prop} = '{t.name}' ({t.width}x{t.height})" +
                                      (ti != null ? $" importMax={ti.maxTextureSize} type={ti.textureType} comp={ti.textureCompression}" : ""));
                    }

                    // which slots are keyword-enabled
                    sb.AppendLine($"      keywords: _NORMALMAP={mat.IsKeywordEnabled("_NORMALMAP")} " +
                                  $"_METALLICSPECGLOSSMAP={mat.IsKeywordEnabled("_METALLICSPECGLOSSMAP")} " +
                                  $"_OCCLUSIONMAP={mat.IsKeywordEnabled("_OCCLUSIONMAP")} " +
                                  $"_EMISSION={mat.IsKeywordEnabled("_EMISSION")}");
                }
            }
        }

        Debug.Log("[DumpMaterials]\n" + sb);
    }
}
