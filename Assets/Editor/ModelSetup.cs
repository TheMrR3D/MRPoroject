using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Makes the imported PBR textures actually reach the shader.
///
/// Two problems were measured on the first build of both models:
///
/// 1. Every material imported with _Metallic = 0.00 / _Smoothness = 0.50 and
///    _MetallicGlossMap = none. The Blender source wires an ORM map (occlusion R, roughness G,
///    metallic B) through a Separate Color node into Metallic and Roughness; Unity's FBX importer
///    drops that branch entirely, so steel parts (metallic 0.87-0.99 in the source) rendered as
///    matte plastic. The export step now bakes a Unity-shaped metallic-smoothness map per material
///    (metallic in R, smoothness in A) named "ms_&lt;material&gt;.png", and this class assigns it.
///
/// 2. Every texture came in at maxTextureSize 2048, compressionQuality 50, aniso 1 - i.e. block
///    compressed at the "fast" preset and never anisotropically filtered. That is the mud seen in
///    the headset. Raised to 4096 / CompressedHQ / quality 100 / aniso 8.
/// </summary>
public static class ModelSetup
{
    public const int MaxTextureSize = 4096;
    public const int CompressionQuality = 100;
    public const int AnisoLevel = 8;

    public static void Apply(string folder, string fbxPath)
    {
        ConfigureTextures(folder);
        ExtractMaterials(fbxPath);
        WireMaterials(folder);
    }

    /// <summary>Batch entry point: apply to both models and dump the result.</summary>
    public static void ApplyAll()
    {
        Apply("Assets/Models/Toolbox", "Assets/Models/Toolbox/toolbox.fbx");
        Apply("Assets/Models/Aircraft", "Assets/Models/Aircraft/aircraft.fbx");
        ModelMaterialReport.Run();
    }

    /// <summary>Scalars that decide whether a material reads as metal or as plastic.</summary>
    public static void ReportMaterials(string folder)
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) continue;
            var ms = m.HasProperty("_MetallicGlossMap") ? m.GetTexture("_MetallicGlossMap") : null;
            Debug.Log($"   MAT {m.name,-22} _Metallic={m.GetFloat("_Metallic"):F2} " +
                      $"_Smoothness={m.GetFloat("_Smoothness"):F2} " +
                      $"msMap={(ms != null ? ms.name : "none")} " +
                      $"surface={m.GetFloat("_Surface"):F0} " +
                      $"keywords=[{string.Join(",", m.shaderKeywords)}]");
        }
    }

    /// <summary>Import settings for every texture under <paramref name="folder"/>.</summary>
    public static void ConfigureTextures(string folder)
    {
        var report = new List<string>();
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var imp = AssetImporter.GetAtPath(path) as TextureImporter;
                if (imp == null) continue;

                Tile(path, imp);

                imp.maxTextureSize = MaxTextureSize;
                imp.textureCompression = TextureImporterCompression.CompressedHQ;
                imp.compressionQuality = CompressionQuality;
                imp.anisoLevel = AnisoLevel;
                imp.mipmapEnabled = true;

                var android = imp.GetPlatformTextureSettings("Android");
                android.overridden = true;
                android.maxTextureSize = MaxTextureSize;
                android.textureCompression = TextureImporterCompression.CompressedHQ;
                android.compressionQuality = CompressionQuality;
                android.format = TextureImporterFormat.Automatic;
                android.overridden = true;
                imp.SetPlatformTextureSettings(android);

                imp.SaveAndReimport();
                report.Add($"{Path.GetFileName(path)} type={imp.textureType} srgb={imp.sRGBTexture} " +
                          $"max={imp.maxTextureSize} q={imp.compressionQuality} aniso={imp.anisoLevel}");
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            AssetDatabase.Refresh();
        }
        Debug.Log($"[ModelSetup] configured {report.Count} texture(s) under {folder}");
        foreach (var r in report) Debug.Log("   " + r);
    }

    /// <summary>
    /// Decides the import kind from the file name. The names come from the Meshy export and are
    /// stable across both models: Image_0* = base colour, Image_1* = ORM (unused in Unity),
    /// Image_2* = normal, ms_* = the baked metallic-smoothness map.
    /// </summary>
    static void Tile(string path, TextureImporter imp)
    {
        var file = Path.GetFileName(path).ToLowerInvariant();

        if (file.StartsWith("ms_"))
        {
            // Metallic in R, smoothness in A - raw data, and it must not be gamma-decoded.
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = false;
            imp.alphaSource = TextureImporterAlphaSource.FromInput;
            imp.alphaIsTransparency = false;
            return;
        }

        if (file.StartsWith("image_2"))
        {
            imp.textureType = TextureImporterType.NormalMap;
            imp.sRGBTexture = false;
            return;
        }

        if (file.StartsWith("image_1"))
        {
            // glTF-style ORM. Nothing in the Unity materials reads it, but if it ever is used it
            // must not be treated as colour.
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = false;
            return;
        }

        imp.textureType = TextureImporterType.Default;
        imp.sRGBTexture = true;
    }

    /// <summary>
    /// Switches the FBX to external materials so the fixes below survive a re-import. Embedded
    /// materials are regenerated from the FBX on every import and would silently lose them.
    /// </summary>
    public static void ExtractMaterials(string fbxPath)
    {
        var imp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
        if (imp == null)
        {
            Debug.LogError("[ModelSetup] not a model: " + fbxPath);
            return;
        }

        bool changed = false;
        if (imp.materialLocation != ModelImporterMaterialLocation.External)
        {
            imp.materialLocation = ModelImporterMaterialLocation.External;
            changed = true;
        }
        if (imp.materialName != ModelImporterMaterialName.BasedOnMaterialName)
        {
            imp.materialName = ModelImporterMaterialName.BasedOnMaterialName;
            changed = true;
        }
        // Local, never Everywhere: the engine model in this project already has materials called
        // Material_0 / Material_0.002 / Material_0.004, and a project-wide name search made Unity
        // bind three of this model's parts to THOSE assets instead of extracting its own. Limit
        // the search to the model's own folder.
        if (imp.materialSearch != ModelImporterMaterialSearch.Local)
        {
            imp.materialSearch = ModelImporterMaterialSearch.Local;
            changed = true;
        }
        if (changed) imp.SaveAndReimport();
        Debug.Log($"[ModelSetup] {Path.GetFileName(fbxPath)}: external materials " +
                  $"{(changed ? "enabled" : "already enabled")}");
    }

    /// <summary>
    /// Blender's FBX export marks 16 of the aircraft's 39 materials as alpha-blended (the rivet
    /// pins), so Unity imported them as URP Transparent: no depth write, sorted per object, and
    /// they composite against the see-through background instead of reading as solid metal. Every
    /// part of both models is solid, so force the opaque surface type. Returns true if it changed.
    /// </summary>
    static bool ForceOpaque(Material mat)
    {
        if (!mat.HasProperty("_Surface")) return false;
        bool transparent = !Mathf.Approximately(mat.GetFloat("_Surface"), 0f)
                           || mat.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT");
        if (!transparent) return false;

        mat.SetFloat("_Surface", 0f);
        mat.SetFloat("_AlphaClip", 0f);
        mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
        mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
        mat.SetFloat("_ZWrite", 1f);
        mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        mat.DisableKeyword("_ALPHABLEND_ON");
        mat.SetOverrideTag("RenderType", "Opaque");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
        return true;
    }

    /// <summary>Assigns the baked metallic-smoothness map and the scalars that go with it.</summary>
    public static void WireMaterials(string folder)
    {
        var sb = new StringBuilder();
        int wired = 0, missing = 0;
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null) continue;
                if (!mat.HasProperty("_MetallicGlossMap"))
                {
                    sb.AppendLine($"   {mat.name}: not a URP Lit material, skipped");
                    continue;
                }

                string msPath = folder + "/ms_" + mat.name.Replace('.', '_') + ".png";
                var ms = AssetDatabase.LoadAssetAtPath<Texture2D>(msPath);
                if (ms == null)
                {
                    missing++;
                    sb.AppendLine($"   {mat.name}: no metallic-smoothness map at {msPath}");
                    continue;
                }

                mat.SetTexture("_MetallicGlossMap", ms);
                mat.SetFloat("_Metallic", 1f);          // 1 = use the map as authored
                mat.SetFloat("_Smoothness", 1f);
                // 0 = smoothness lives in the metallic map's alpha channel.
                mat.SetFloat("_SmoothnessTextureChannel", 0f);
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                bool wasTransparent = ForceOpaque(mat);
                EditorUtility.SetDirty(mat);

                var baseMap = mat.GetTexture("_BaseMap");
                var bump = mat.GetTexture("_BumpMap");
                sb.AppendLine($"   {mat.name}: ms={ms.name} base={(baseMap != null ? baseMap.name : "none")} " +
                              $"normal={(bump != null ? bump.name : "none")}" +
                              $"{(wasTransparent ? " (forced opaque)" : "")}");
                wired++;
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        Debug.Log($"[ModelSetup] wired {wired} material(s) under {folder}, {missing} missing map(s)\n{sb}");
    }
}

/// <summary>Applies the settings above to newly imported textures, before the metafile exists.</summary>
public class ModelTexturePostprocessor : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        var p = assetPath.Replace('\\', '/');
        if (!p.StartsWith("Assets/Models/Toolbox/") && !p.StartsWith("Assets/Models/Aircraft/")
            && !p.StartsWith("Assets/Models/AircraftHi/")
            && !p.StartsWith("Assets/Models/AircraftLocal9/")
            && !p.StartsWith("Assets/Models/AircraftEngine/")) return;

        var imp = assetImporter as TextureImporter;
        if (imp == null) return;

        var file = Path.GetFileName(p).ToLowerInvariant();
        if (file.StartsWith("ms_"))
        {
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = false;
            imp.alphaSource = TextureImporterAlphaSource.FromInput;
            imp.alphaIsTransparency = false;
        }
        else if (file.StartsWith("image_2"))
        {
            imp.textureType = TextureImporterType.NormalMap;
            imp.sRGBTexture = false;
        }
        else if (file.StartsWith("image_1"))
        {
            imp.textureType = TextureImporterType.Default;
            imp.sRGBTexture = false;
        }
        else
        {
            imp.sRGBTexture = true;
        }

        imp.maxTextureSize = ModelSetup.MaxTextureSize;
        imp.textureCompression = TextureImporterCompression.CompressedHQ;
        imp.compressionQuality = ModelSetup.CompressionQuality;
        imp.anisoLevel = ModelSetup.AnisoLevel;

        var android = imp.GetPlatformTextureSettings("Android");
        android.overridden = true;
        android.maxTextureSize = ModelSetup.MaxTextureSize;
        android.textureCompression = TextureImporterCompression.CompressedHQ;
        android.compressionQuality = ModelSetup.CompressionQuality;
        imp.SetPlatformTextureSettings(android);
    }
}
