using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Repairs the materials of the 发动机（贴图减面后） model after Unity imports it.
///
/// Why this is needed: the source material drives Metallic and Roughness from a Blender
/// "Separate Color" node (glTF ORM convention - R=occlusion, G=roughness, B=metallic).
/// Unity's FBX importer understands a texture wired straight into Base Color and a Normal Map
/// node, but it has no concept of a channel-splitting node, so both the metallic and the
/// roughness maps were dropped on import and the model fell back to _Metallic = 0,
/// _Smoothness = 0.5 - a flat, plastic-looking surface that looks nothing like Blender.
/// The normal map was also imported as an sRGB colour texture instead of a normal map.
///
/// What this does:
///   1. fixes texture import types (normal maps -> NormalMap/linear, ORM -> linear, 4096 cap)
///   2. re-packs each ORM image into the layout URP's _MetallicGlossMap expects
///      (R = metallic from the source B channel, A = smoothness = 1 - source G channel)
///   3. extracts the FBX materials to real .mat assets so edits persist
///   4. wires _BaseMap / _BumpMap / _MetallicGlossMap and sets the shader keywords
/// </summary>
public static class EngineTexMaterialFixer
{
    static string Folder;
    static string FbxPath;
    static string GenDir;
    const int MaxTexSize = 4096;

    [MenuItem("Tools/EngineDemo/Fix Tex Model Materials")]
    public static void Fix() => FixModel("Assets/Models/EngineTex", "engine_tex.fbx");

    [MenuItem("Tools/EngineDemo/Fix Tex2 Model Materials")]
    public static void FixTex2() => FixModel("Assets/Models/EngineTex2", "engine_tex2.fbx");

    public static void FixModel(string folder, string fbxFileName)
    {
        Folder = folder;
        FbxPath = folder + "/" + fbxFileName;
        GenDir = folder + "/Generated";
        Debug.Log($"[EngineTexMaterialFixer] fixing {Folder} ({FbxPath})");

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        FixTextureImportSettings();
        GenerateMetallicSmoothMaps();
        ExtractMaterials();
        AssignMapsToMaterials();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[EngineTexMaterialFixer] done");
    }

    // ---------------------------------------------------------------- 1
    static void FixTextureImportSettings()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.Contains("/Generated/")) continue;

            string name = Path.GetFileNameWithoutExtension(path);
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) continue;

            bool isNormal = name.StartsWith("Image_2");
            bool isOrm = name.StartsWith("Image_1");
            bool isBase = name.StartsWith("Image_0");
            bool changed = false;

            if (isNormal && ti.textureType != TextureImporterType.NormalMap)
            {
                ti.textureType = TextureImporterType.NormalMap;
                changed = true;
            }
            // Base colour stays sRGB; ORM and normal data are linear.
            if ((isOrm || isNormal) && ti.sRGBTexture)
            {
                ti.sRGBTexture = false;
                changed = true;
            }
            if (isBase && !ti.sRGBTexture)
            {
                ti.sRGBTexture = true;
                changed = true;
            }
            if (ti.maxTextureSize < MaxTexSize)
            {
                ti.maxTextureSize = MaxTexSize;
                changed = true;
            }

            if (changed)
            {
                ti.SaveAndReimport();
                Debug.Log($"[EngineTexMaterialFixer] texture fixed: {path} " +
                          $"(normal={isNormal} orm={isOrm} base={isBase} max={ti.maxTextureSize})");
            }
        }
    }

    // ---------------------------------------------------------------- 2
    static void GenerateMetallicSmoothMaps()
    {
        if (!AssetDatabase.IsValidFolder(GenDir))
            AssetDatabase.CreateFolder(Folder, "Generated");

        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (path.Contains("/Generated/")) continue;

            string name = Path.GetFileNameWithoutExtension(path);
            if (!name.StartsWith("Image_1")) continue;   // Image_1* is the ORM map

            var src = LoadReadable(path);
            if (src == null) continue;

            int w = src.width, h = src.height;
            var sp = src.GetPixels32();
            var dp = new Color32[sp.Length];
            for (int i = 0; i < sp.Length; i++)
            {
                // glTF ORM -> URP MetallicGloss: R = metallic, A = smoothness (1 - roughness)
                byte metallic = sp[i].b;
                byte smoothness = (byte)(255 - sp[i].g);
                dp[i] = new Color32(metallic, metallic, metallic, smoothness);
            }

            var dst = new Texture2D(w, h, TextureFormat.RGBA32, false);
            dst.SetPixels32(dp);
            byte[] png = dst.EncodeToPNG();
            Object.DestroyImmediate(dst);
            Object.DestroyImmediate(src);

            string outPath = $"{GenDir}/{name}_MetallicSmooth.png";
            File.WriteAllBytes(outPath, png);
            Debug.Log($"[EngineTexMaterialFixer] packed {name} ({w}x{h}) -> {outPath}");
        }

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { GenDir }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) continue;
            bool changed = false;
            if (ti.sRGBTexture) { ti.sRGBTexture = false; changed = true; }
            if (ti.maxTextureSize < MaxTexSize) { ti.maxTextureSize = MaxTexSize; changed = true; }
            // The alpha channel carries smoothness - it must survive compression.
            if (ti.alphaSource != TextureImporterAlphaSource.FromInput)
            { ti.alphaSource = TextureImporterAlphaSource.FromInput; changed = true; }
            if (changed) ti.SaveAndReimport();
        }
    }

    static Texture2D LoadReadable(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes == null || bytes.Length == 0) return null;
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!tex.LoadImage(bytes))
        {
            Object.DestroyImmediate(tex);
            Debug.LogWarning("[EngineTexMaterialFixer] could not decode " + path);
            return null;
        }
        return tex;
    }

    // ---------------------------------------------------------------- 3
    static void ExtractMaterials()
    {
        var importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
        if (importer == null)
        {
            Debug.LogError("[EngineTexMaterialFixer] model importer not found: " + FbxPath);
            return;
        }

        // Materials must be real assets, otherwise every fix below would be thrown away the
        // next time the FBX is re-imported.
        if (importer.materialLocation != ModelImporterMaterialLocation.External ||
            importer.materialSearch != ModelImporterMaterialSearch.Local)
        {
            importer.materialLocation = ModelImporterMaterialLocation.External;
            importer.materialName = ModelImporterMaterialName.BasedOnMaterialName;
            // Local, NOT Everywhere: several models ship materials with identical names
            // (Material_0, Material_0.002, ...). An Everywhere search silently reuses the
            // first match found anywhere in the project, so this model would end up sharing
            // another model's materials instead of getting its own.
            importer.materialSearch = ModelImporterMaterialSearch.Local;
            importer.SaveAndReimport();
            Debug.Log("[EngineTexMaterialFixer] FBX materials extracted to external .mat assets");
        }
    }

    // ---------------------------------------------------------------- 4
    static void AssignMapsToMaterials()
    {
        var materials = new List<Material>();
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { Folder }))
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
            if (mat != null) materials.Add(mat);
        }

        var ormCache = new Dictionary<string, Texture2D>();

        foreach (var mat in materials)
        {
            var baseMap = mat.GetTexture("_BaseMap") as Texture2D;
            if (baseMap == null) baseMap = mat.GetTexture("_MainTex") as Texture2D;

            if (baseMap == null)
            {
                Debug.Log($"[EngineTexMaterialFixer] {mat.name}: no base colour map (leaving as-is)");
                continue;
            }

            string ormName = baseMap.name.StartsWith("Image_0")
                ? "Image_1" + baseMap.name.Substring("Image_0".Length)
                : null;

            Texture2D orm = null;
            if (!string.IsNullOrEmpty(ormName))
            {
                if (!ormCache.TryGetValue(ormName, out orm))
                {
                    orm = AssetDatabase.LoadAssetAtPath<Texture2D>($"{GenDir}/{ormName}_MetallicSmooth.png");
                    ormCache[ormName] = orm;
                }
            }

            if (orm == null)
            {
                Debug.LogWarning($"[EngineTexMaterialFixer] {mat.name}: no packed ORM found for " +
                                 $"base '{baseMap.name}' (looked for '{ormName}')");
                continue;
            }

            mat.SetTexture("_BaseMap", baseMap);
            mat.SetTexture("_MetallicGlossMap", orm);
            mat.SetFloat("_Metallic", 1f);      // map supplies the value
            mat.SetFloat("_Smoothness", 1f);    // map alpha supplies the value
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");

            var bump = mat.GetTexture("_BumpMap") as Texture2D;
            if (bump != null)
            {
                mat.SetFloat("_BumpScale", 1f);
                mat.EnableKeyword("_NORMALMAP");
            }

            EditorUtility.SetDirty(mat);
            Debug.Log($"[EngineTexMaterialFixer] {mat.name}: base='{baseMap.name}' " +
                      $"normal='{(bump != null ? bump.name : "none")}' orm='{orm.name}'");
        }
    }
}
