using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Dumps every texture slot and scalar that affects how the imported models read, so the
/// "why does it look bad" question is answered with numbers instead of guesses.
/// </summary>
public static class ModelMaterialReport
{
    public static void Run()
    {
        var sb = new StringBuilder();
        foreach (var folder in new[] { "Assets/Models/Toolbox", "Assets/Models/Aircraft" })
        {
            sb.AppendLine($"[ModelMaterialReport] ===== {folder} =====");

            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) continue;
                var ms = mat.HasProperty("_MetallicGlossMap") ? mat.GetTexture("_MetallicGlossMap") : null;
                sb.AppendLine($"   MAT {mat.name,-22} _Metallic={mat.GetFloat("_Metallic"):F2} " +
                              $"_Smoothness={mat.GetFloat("_Smoothness"):F2} " +
                              $"_Surface={mat.GetFloat("_Surface"):F0} " +
                              $"msMap={(ms != null ? ms.name : "none")} " +
                              $"keywords=[{string.Join(",", mat.shaderKeywords)}]");
            }
        }
        Debug.Log(sb.ToString());
    }
}
