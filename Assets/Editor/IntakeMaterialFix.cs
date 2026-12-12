using UnityEditor;
using UnityEngine;

/// <summary>
/// Gives the nacelle intake its textures back.
///
/// The intake is the one part of the engine that renders flat: it is bound to Meshy_Material,
/// which has no maps at all. That is true in the Blender source as well, not a Unity import
/// casualty - the source object "Meshy_Nacelle Front Intake Section" is bound to Meshy_Material,
/// while a complete PBR set (Image_0.003 / Image_1.003 / Image_2.003, at 4096) sits orphaned in
/// Material_0.003, used by nothing. Blender's ".003" duplicate numbering says that material was
/// created for a reason and then lost its binding while the datablock survived.
///
/// Meshy_Material is referenced by exactly one renderer - the intake - so filling in its map
/// slots fixes the part without touching the FBX, the other materials, or the other three parts.
/// Trivially reversible: clear the three slots again.
///
/// Menu: Tools / EngineDemo / Fix Intake Material (use .003 textures)
/// </summary>
public static class IntakeMaterialFix
{
    const string ModelFolder = "Assets/Models/EngineTex2";
    const string MaterialPath = ModelFolder + "/Materials/Meshy_Material.mat";
    const string GeneratedFolder = ModelFolder + "/Generated";

    const string BaseMap = ModelFolder + "/Image_0_003.png";
    const string NormalMap = ModelFolder + "/Image_2_003.png";
    const string MetallicMap = GeneratedFolder + "/Image_1_003_MetallicSmooth.png";

    [MenuItem("Tools/EngineDemo/Fix Intake Material (use .003 textures)")]
    public static void Fix()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat == null)
        {
            Debug.LogError($"[IntakeMaterialFix] material not found: {MaterialPath}");
            return;
        }

        // Normal maps must be imported as such and stay linear; colour data must be sRGB and the
        // packed metallic/smoothness data must NOT be. Getting this wrong makes the surface shade
        // incorrectly regardless of the texture itself.
        SetTextureImport(BaseMap, TextureImporterType.Default, srgb: true);
        SetTextureImport(NormalMap, TextureImporterType.NormalMap, srgb: false);
        SetTextureImport(MetallicMap, TextureImporterType.Default, srgb: false);

        var baseTex = AssetDatabase.LoadAssetAtPath<Texture2D>(BaseMap);
        var normTex = AssetDatabase.LoadAssetAtPath<Texture2D>(NormalMap);
        var metalTex = AssetDatabase.LoadAssetAtPath<Texture2D>(MetallicMap);

        if (baseTex == null || normTex == null || metalTex == null)
        {
            Debug.LogError($"[IntakeMaterialFix] missing texture(s): base={baseTex != null} " +
                           $"normal={normTex != null} metallic={metalTex != null}");
            return;
        }

        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", baseTex);
        if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", normTex);
        if (mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", metalTex);

        // URP Lit reads smoothness from the metallic map's ALPHA (_SmoothnessTextureChannel 0).
        // Matching the other three materials so the intake shades like the rest of the engine.
        if (mat.HasProperty("_SmoothnessTextureChannel")) mat.SetFloat("_SmoothnessTextureChannel", 0f);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 1f);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.8f);
        if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 0.5f);

        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("[IntakeMaterialFix] Meshy_Material now uses the .003 set:");
        Debug.Log($"   _BaseMap          = {baseTex.name} ({baseTex.width}x{baseTex.height})");
        Debug.Log($"   _BumpMap          = {normTex.name} ({normTex.width}x{normTex.height})");
        Debug.Log($"   _MetallicGlossMap = {metalTex.name} ({metalTex.width}x{metalTex.height})");
        Debug.Log($"   _SmoothnessChannel= {mat.GetFloat("_SmoothnessTextureChannel"):F0}  " +
                  $"_Smoothness={mat.GetFloat("_Smoothness"):F2}  _BumpScale={mat.GetFloat("_BumpScale"):F2}");
    }

    /// <summary>
    /// Puts Meshy_Material back to a plain untextured material.
    ///
    /// The fix above turned out to be pointless: the intake mesh in the exported FBX carries NO
    /// UV layer at all (uv=(NO UVs)), so every vertex samples the same texel and the part can only
    /// ever render as one flat colour - no texture can bind to it. Worse, with the maps attached
    /// it samples texel (0,0) including the metallic map, which reads darker and shinier than the
    /// plain material it had before. So the maps come back off, which also takes the 40 MB of
    /// unused 4K textures back out of the APK.
    /// </summary>
    [MenuItem("Tools/EngineDemo/Revert Intake Material (plain again)")]
    public static void Revert()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat == null)
        {
            Debug.LogError($"[IntakeMaterialFix] material not found: {MaterialPath}");
            return;
        }

        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", null);
        if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", null);
        if (mat.HasProperty("_MetallicGlossMap")) mat.SetTexture("_MetallicGlossMap", null);

        // Back to what Unity's FBX importer creates by default, so the part sits flush with the
        // rest of the engine's muted look instead of reading as a dark metal blob.
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.5f);
        if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 1f);

        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();

        Debug.Log("[IntakeMaterialFix] Meshy_Material reverted to plain: no _BaseMap, no _BumpMap, " +
                  $"no _MetallicGlossMap, _Metallic={mat.GetFloat("_Metallic"):F2}, " +
                  $"_Smoothness={mat.GetFloat("_Smoothness"):F2}");
    }

    static void SetTextureImport(string path, TextureImporterType type, bool srgb)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null)
        {
            Debug.LogWarning($"[IntakeMaterialFix] no importer for {path}");
            return;
        }
        if (importer.textureType != type || importer.sRGBTexture != srgb)
        {
            importer.textureType = type;
            importer.sRGBTexture = srgb;
            importer.SaveAndReimport();
        }
    }
}
