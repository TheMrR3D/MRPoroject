using UnityEditor;
using UnityEngine;

/// <summary>
/// Texture import rules for the 发动机（贴图减面后） model.
///
/// This variant ships 4096px PBR textures, but the project's default import cap is 2048 - Unity
/// would silently resample every one of them down on import, which is exactly the quality loss
/// the new model was meant to avoid. Raise the cap for this folder only; everything else keeps
/// the project defaults.
/// </summary>
public class EngineTexImportSettings : AssetPostprocessor
{
    // Covers Assets/Models/EngineTex and Assets/Models/EngineTex2 - both ship 4096px textures.
    const string FolderPrefix = "Assets/Models/EngineTex";
    const int MaxSize = 4096;

    void OnPreprocessTexture()
    {
        if (!assetPath.Replace('\\', '/').StartsWith(FolderPrefix)) return;

        var importer = assetImporter as TextureImporter;
        if (importer == null) return;

        if (importer.maxTextureSize < MaxSize)
        {
            importer.maxTextureSize = MaxSize;
            Debug.Log($"[EngineTexImportSettings] {assetPath}: maxTextureSize raised to {MaxSize}");
        }
    }
}
