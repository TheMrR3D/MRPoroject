using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Damps the engine's specular response so it stops sparkling in the headset.
///
/// The problem: the model surface is metallic 0.765 / smoothness ~0.58 (measured from the
/// generated metallic-smoothness map), the mesh is 1,351,382 triangles of very fine detail
/// (bolts, pipes, vanes), and MR forces two things that normally hide specular aliasing -
/// post-processing is banned outright (so no TAA), and the Mobile URP asset runs MSAA off at
/// a 0.8 render scale. Every tiny highlight therefore lands below a pixel and twinkles as the
/// head moves.
///
/// Two material settings attack that directly, and both are free:
///
///   _BumpScale   how far the normal map may tilt the shading normal. At full strength every
///                micro-detail scatters the highlight; halving it is by far the biggest lever
///                and barely changes how the surface reads.
///   _Smoothness  multiplies the map's smoothness (which lives in the metallic map's alpha).
///                Lowering it widens the specular lobe, so highlights vary less per pixel.
///
/// Neither touches geometry, so this is a mitigation, not a cure: the underlying aliasing is
/// geometric. Eliminating it needs MSAA or a full render scale, and the frame budget
/// (FrmGpu 9.31 ms of 11.1 ms) currently has no room for either.
///
/// Menu: Tools / EngineDemo / Tune Engine Materials For MR
/// </summary>
public static class EngineMaterialTuning
{
    const string MaterialFolder = "Assets/Models/EngineTex2/Materials";

    // Half-strength normals: still clearly detailed, far less specular scatter.
    const float BumpScale = 0.5f;

    // 1.0 means "use the map's smoothness as authored" (~0.58 here). 0.8 pulls it to ~0.46,
    // a visibly broader highlight without turning the metal into plastic.
    const float Smoothness = 0.8f;

    [MenuItem("Tools/EngineDemo/Tune Engine Materials For MR")]
    public static void Tune()
    {
        var guids = AssetDatabase.FindAssets("t:Material", new[] { MaterialFolder });
        var report = new List<string>();

        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) continue;
                if (!mat.HasProperty("_BumpScale") || !mat.HasProperty("_Smoothness"))
                {
                    report.Add($"{mat.name}: skipped (not a URP Lit material)");
                    continue;
                }

                float oldBump = mat.GetFloat("_BumpScale");
                float oldSmooth = mat.GetFloat("_Smoothness");

                // Only ever reduce: a material that was already matte must not be made shinier,
                // which is what a blind assignment did to Meshy_Material (0.55 -> 0.8).
                float newBump = Mathf.Min(oldBump, BumpScale);
                float newSmooth = Mathf.Min(oldSmooth, Smoothness);

                mat.SetFloat("_BumpScale", newBump);
                mat.SetFloat("_Smoothness", newSmooth);
                EditorUtility.SetDirty(mat);

                report.Add($"{mat.name}: _BumpScale {oldBump} -> {newBump}, " +
                           $"_Smoothness {oldSmooth} -> {newSmooth}");
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        Debug.Log($"[EngineMaterialTuning] tuned {report.Count} material(s)");
        foreach (var r in report) Debug.Log("   " + r);
    }

    [MenuItem("Tools/EngineDemo/Report Engine Materials")]
    public static void Report()
    {
        var guids = AssetDatabase.FindAssets("t:Material", new[] { MaterialFolder });
        Debug.Log($"[EngineMaterialTuning] ===== {guids.Length} materials =====");
        foreach (var guid in guids)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
            if (mat == null) continue;
            var map = mat.GetTexture("_MetallicGlossMap");
            Debug.Log($"   {mat.name,-24} _BumpScale={mat.GetFloat("_BumpScale"):F2} " +
                      $"_Smoothness={mat.GetFloat("_Smoothness"):F2} " +
                      $"_Metallic={mat.GetFloat("_Metallic"):F2} " +
                      $"_SmoothnessChannel={mat.GetFloat("_SmoothnessTextureChannel"):F0} " +
                      $"metallicMap={(map != null ? map.name : "none")} " +
                      $"normalMap={(mat.GetTexture("_BumpMap") != null ? "yes" : "no")}");
        }
    }
}
