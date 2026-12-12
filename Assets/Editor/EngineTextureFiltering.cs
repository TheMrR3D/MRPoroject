using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Turns anisotropic filtering on for the engine's textures.
///
/// Every one of the engine's 20 textures was imported with aniso = 1, whose meaning is "no
/// anisotropic filtering". The engine is mostly cylindrical - cowlings, pipes, the nacelle - so
/// large parts of it are seen at grazing angles, where a texture is minified far more along one
/// screen axis than the other. Without anisotropic filtering the GPU has to pick a single mip
/// level and blur both axes equally, which over-blurs one axis and under-samples the other. The
/// under-sampled axis is what sparkles, and it sparkles *more* away from the centre of the view,
/// because grazing-angle surfaces are what fills the periphery. That matches the reported
/// symptom exactly (shimmer that is worst off-centre and still visible with the head still).
///
/// Decimation did not remove this source: it removed sub-pixel GEOMETRY, but the fine detail in
/// the normal maps is still there and is resolved entirely by texture filtering. It is also the
/// one aliasing source MSAA cannot touch, since MSAA only multisamples geometry coverage, not
/// shading.
///
/// aniso is a texture IMPORT setting, so it cannot be toggled at runtime - a comparison needs one
/// build per setting, which is why this is exposed as a pair of menu items.
///
/// Menu: Tools / EngineDemo / Textures: Anisotropic 8x  |  Textures: Anisotropic Off
/// </summary>
public static class EngineTextureFiltering
{
    const string ModelFolder = "Assets/Models/EngineTex2";

    // 4x is the classic sweet spot: it removes essentially all of the grazing-angle aliasing on
    // surfaces like these, and 8x/16x cost noticeably more for no visible gain at this
    // magnification. The frame budget already carries MSAA 2x and a full render scale.
    const int AnisoOn = 4;

    [MenuItem("Tools/EngineDemo/Textures: Anisotropic 4x")]
    public static void EnableAniso() => Apply(AnisoOn, "4x");

    [MenuItem("Tools/EngineDemo/Textures: Anisotropic Off")]
    public static void DisableAniso() => Apply(1, "off (aniso 1)");

    static void Apply(int level, string label)
    {
        var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { ModelFolder });
        var report = new List<string>();

        // Deliberately NOT wrapped in StartAssetEditing/StopAssetEditing: those defer the actual
        // reimport to the end of the batch, which contradicts SaveAndReimport() here and leaves the
        // importers half-applied. Twenty textures reimport quickly enough one at a time.
        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;

            int old = importer.anisoLevel;

            // The mip chain has to stay on: turning it off would trade the shimmer for crawling
            // texture detail, which is worse.
            bool changed = old != level;
            if (!importer.mipmapEnabled)
            {
                importer.mipmapEnabled = true;
                changed = true;
            }
            if (changed)
            {
                importer.anisoLevel = level;
                importer.SaveAndReimport();
            }

            report.Add($"{System.IO.Path.GetFileName(path)}: aniso {old} -> {level}");
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log($"[EngineTextureFiltering] set {report.Count} texture(s) to {label}");
        foreach (var r in report) Debug.Log("   " + r);
    }

    [MenuItem("Tools/EngineDemo/Textures: Report Filtering")]
    public static void Report()
    {
        var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { ModelFolder });
        Debug.Log($"[EngineTextureFiltering] ===== {guids.Length} textures =====");
        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Debug.Log($"   {System.IO.Path.GetFileName(path),-38} aniso={importer.anisoLevel} " +
                      $"mip={importer.mipmapEnabled} filter={importer.filterMode} " +
                      $"maxSize={importer.maxTextureSize} " +
                      $"actual={tex.width}x{tex.height}");
        }
    }
}
