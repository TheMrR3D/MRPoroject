using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Imports the trimmed toolbox FBX and reports exactly what Unity made of it: part count,
/// triangle counts, sub-meshes per part, the material each part got, and which texture landed
/// in each material slot. Run headless with -executeMethod ToolboxCheck.Run.
/// </summary>
public static class ToolboxCheck
{
    public const string Dir = "Assets/Models/Toolbox";
    public const string FbxPath = Dir + "/toolbox.fbx";

    [MenuItem("Tools/Toolbox/Check Import")]
    public static void Run()
    {
        var sb = new StringBuilder();
        try
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            foreach (var file in Directory.GetFiles(Dir))
            {
                if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
                AssetDatabase.ImportAsset(file.Replace('\\', '/'),
                    ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            }
            AssetDatabase.SaveAssets();

            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (asset == null)
            {
                Debug.LogError("[ToolboxCheck] FAILED to load " + FbxPath);
                EditorApplication.Exit(2);
                return;
            }

            long totalTris = 0;
            int parts = 0;
            Bounds bounds = new Bounds();
            bool started = false;

            sb.AppendLine("[ToolboxCheck] ===== RESULT =====");
            foreach (Transform t in asset.transform)
            {
                var mr = t.GetComponentInChildren<MeshRenderer>(true);
                if (mr == null) continue;
                parts++;
                var mf = mr.GetComponent<MeshFilter>();
                var mesh = mf != null ? mf.sharedMesh : null;
                long tris = mesh != null ? mesh.triangles.Length / 3 : -1;
                totalTris += Math.Max(0, tris);
                int subs = mesh != null ? mesh.subMeshCount : 0;

                string mats = "";
                foreach (var m in mr.sharedMaterials)
                {
                    if (m == null) { mats += "(null) "; continue; }
                    string tex = "(no tex)";
                    if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null)
                        tex = m.GetTexture("_BaseMap").name;
                    else if (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)
                        tex = m.GetTexture("_MainTex").name;
                    mats += $"{m.name}[{m.shader.name} tex={tex}] ";
                }

                Bounds b = mr.bounds;
                if (!started) { bounds = b; started = true; } else bounds.Encapsulate(b);

                sb.AppendLine($"[ToolboxCheck] part {t.name} tris={tris} submeshes={subs} " +
                              $"bounds={b.size} mats={mats}");
            }

            sb.AppendLine($"[ToolboxCheck] parts={parts} totalTris={totalTris} " +
                          $"combinedBounds={(started ? bounds.size.ToString() : "n/a")}");
            sb.AppendLine($"[ToolboxCheck] texture files={Directory.GetFiles(Dir, "*.png").Length}");

            // Materials Unity generated for the FBX, with the texture each slot resolved to.
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { Dir }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (m == null) continue;
                string bases = "-";
                if (m.HasProperty("_BaseMap"))
                {
                    var t = m.GetTexture("_BaseMap");
                    bases = t != null ? t.name : "(none)";
                }
                string normal = "-";
                if (m.HasProperty("_BumpMap"))
                {
                    var t = m.GetTexture("_BumpMap");
                    normal = t != null ? t.name : "(none)";
                }
                sb.AppendLine($"[ToolboxCheck] mat {m.name} shader={m.shader.name} base={bases} normal={normal}");
            }
        }
        catch (Exception e)
        {
            sb.AppendLine("[ToolboxCheck] EXCEPTION " + e);
            Debug.Log(sb.ToString());
            EditorApplication.Exit(3);
            return;
        }

        Debug.Log(sb.ToString());
        EditorApplication.Exit(0);
    }
}
