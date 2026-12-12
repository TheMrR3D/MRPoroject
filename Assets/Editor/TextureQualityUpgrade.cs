using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Raises the import quality of the engine's textures for the Android build.
///
/// Why this exists: the source textures are 8192x8192 (base colour) and 4096x4096 (normal /
/// metallic-smoothness), but the Android platform override in each .meta capped them at
/// 2048 with compressionQuality 50. That throws away 16x of the base colour pixels before the
/// model is ever rendered - and since the mesh itself is already at the maximum detail the
/// source files can provide (1,351,382 tris), texture resolution is the only real headroom left.
///
/// Normal maps and the metallic-smoothness map benefit the most: their fine detail and the
/// smoothness stored in the alpha channel are exactly what low-quality block compression smears.
///
/// Menu: Tools / EngineDemo / Upgrade Engine Texture Quality
/// </summary>
public static class TextureQualityUpgrade
{
    const string ModelFolder = "Assets/Models/EngineTex2";

    // 4096 matches the native resolution of the normal / metallic maps and is a 4x pixel gain over
    // the 2048 currently used. The base colour source is 8192, so 4096 still downsamples it - but
    // a full 8192 would cost roughly 4x the VRAM for detail that is not visible at arm's length.
    const int TargetSize = 4096;
    const int CompressionQuality = 100;

    [MenuItem("Tools/EngineDemo/Upgrade Engine Texture Quality")]
    public static void Upgrade()
    {
        var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { ModelFolder });
        var changed = new List<string>();
        int skipped = 0;

        try
        {
            AssetDatabase.StartAssetEditing();

            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) { skipped++; continue; }

                bool isNormal = importer.textureType == TextureImporterType.NormalMap;

                // Base colour must stay sRGB; normal maps and the raw metallic-smoothness data must
                // be linear, otherwise the shading comes out wrong regardless of resolution.
                bool wantSrgb = !isNormal && !path.Contains("MetallicSmooth");
                importer.sRGBTexture = wantSrgb;

                importer.maxTextureSize = TargetSize;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.compressionQuality = CompressionQuality;

                var android = importer.GetPlatformTextureSettings("Android");
                android.overridden = true;
                android.maxTextureSize = TargetSize;
                android.textureCompression = TextureImporterCompression.CompressedHQ;
                android.compressionQuality = CompressionQuality;
                android.format = TextureImporterFormat.Automatic;
                importer.SetPlatformTextureSettings(android);

                importer.SaveAndReimport();
                changed.Add($"{path}  size={TargetSize} srgb={wantSrgb} normal={isNormal}");
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            AssetDatabase.Refresh();
        }

        Debug.Log($"[TextureQualityUpgrade] raised {changed.Count} texture(s) under {ModelFolder}, " +
                  $"skipped {skipped}.");
        foreach (var c in changed)
            Debug.Log("   " + c);
    }

    /// <summary>Read-only check used by the build log to prove the settings actually landed.</summary>
    [MenuItem("Tools/EngineDemo/Report Engine Texture Quality")]
    public static void Report()
    {
        var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { ModelFolder });
        Debug.Log($"[TextureQualityUpgrade] ===== {guids.Length} textures under {ModelFolder} =====");
        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer == null) continue;

            var android = importer.GetPlatformTextureSettings("Android");
            Debug.Log($"   {System.IO.Path.GetFileName(path),-42} " +
                      $"default={importer.maxTextureSize} android={android.maxTextureSize} " +
                      $"androidOverridden={android.overridden} " +
                      $"compression={android.textureCompression} q={android.compressionQuality} " +
                      $"srgb={importer.sRGBTexture} type={importer.textureType}");
        }
    }
}
