using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.XR.Management;

/// <summary>
/// test2.1: the 发电机拆装 step becomes a lesson.
///
/// The step still opens on the model test1.3 shipped - one click on its casing swaps in the decimated
/// 发电机, exactly as in test1.4. What is new is that the swapped-in model is playable: four screws
/// come out one at a time with the flat-blade driver, the half-ring clamps they hold come off, and the
/// modules underneath come off in the order the lesson says (A ring, module 0.001+0.013, B ring,
/// module 0.008).
///
/// This class builds that scene out of AircraftPartsTest13 the same way test1.4's setup does, so 1.3,
/// 1.4 and 2.1 all stay reproducible from the one 1.3 scene.
/// </summary>
public static class EngineCourse21Setup
{
    const string Dir = "Assets/Models/EngineV21";
    const string Fbx = Dir + "/engine_v21.fbx";
    const string SourceScene = "Assets/Scenes/AircraftPartsTest13.unity";
    const string ScenePath = "Assets/Scenes/AircraftPartsTest21.unity";
    const string AssemblyName = "EngineV21Assembly";

    const string ProductName = "test2.1";
    const string ApkPath = "Builds/test2.1.apk";
    const string PackageId = "com.defaultcompany.enginedemo.aircraftparts.test21";
    const int VersionCode = 5;
    const string VersionName = "2.1";

    // 2.2 is the same lesson with the local engine built larger plus the new outline/hint pass,
    // kept under its own scene and package so 2.1 stays exactly as it was.
    const string ScenePath22 = "Assets/Scenes/AircraftPartsTest22.unity";
    const string ApkPath22 = "Builds/test2.2.apk";
    const string PackageId22 = "com.defaultcompany.enginedemo.aircraftparts.test22";
    const string ProductName22 = "test2.2";
    const string VersionName22 = "2.2";
    const int VersionCode22 = 15;

    // 2.4: the same lesson as 2.2 with the new step numbering, where step one is opening the
    // engine's close-up. Own scene and package - 1.4 and 2.1 are left exactly as they are.
    const string ScenePath24 = "Assets/Scenes/AircraftPartsTest24.unity";
    const string ApkPath24 = "Builds/test2.4.apk";
    const string PackageId24 = "com.defaultcompany.enginedemo.aircraftparts.test24";
    const string ProductName24 = "test2.4";
    const string VersionName24 = "2.4";
    const int VersionCode24 = 18;

    // 2.5: the 2.4 lesson with demo10's screw handling in place of the old turning - 2 cm contact,
    // wrist twist lifts the head straight up instead of spinning it, and once it is 2 cm out it
    // floats, can be picked up, carried and left hanging in mid-air.
    const string ScenePath25 = "Assets/Scenes/AircraftPartsTest25.unity";
    const string ApkPath25 = "Builds/test2.5.apk";
    const string PackageId25 = "com.defaultcompany.enginedemo.aircraftparts.test25";
    const string ProductName25 = "test2.5";
    const string VersionName25 = "2.5";
    const int VersionCode25 = 25;

    // 2.6: 2.5 plus the wooden parts tray on the player's right. Every removed part has a
    // silhouette on it and snaps in from 3 cm; the screws skip the dragging and fly over on their
    // own the moment they are 2 cm out of their hole.
    const string ScenePath26 = "Assets/Scenes/AircraftPartsTest26.unity";
    const string ApkPath26 = "Builds/test4.4.apk";
    // Package id stays as it was: this ships as an update of the 2.6 build, so the headset
    // replaces the old install instead of ending up with two entries in the app list.
    const string PackageId26 = "com.defaultcompany.enginedemo.aircraftparts.test26";
    const string ProductName26 = "4.4";
    const string VersionName26 = "4.4";
    const int VersionCode26 = 49;

    // demo: its own scene, package and apk. It is 4.4 plus the overview look-around, installed
    // side by side with the 4.x line so the headset keeps both (different package id = two entries
    // in the app list, no downgrade games when switching between them).
    // Same scene file as the 4.x build on purpose. A freshly created scene path of its own packed
    // into a level0 the player rejected ("Position out of bounds!" on Loading.Preload) on two
    // consecutive demo builds, while this one has been through a dozen good ones - the asset
    // database keeps a long-lived import record for it, and re-saving to a new path does not.
    const string ScenePathDemo = ScenePath26;
    const string ApkPathDemo = "Builds/demo.apk";
    const string PackageIdDemo = "com.defaultcompany.enginedemo.aircraftparts.demo";
    const string ProductNameDemo = "demo";
    // 2.5: the device lock is gone for good. Same package id as before, so this replaces the old
    // licensed demo on a headset instead of sitting next to it.
    const string VersionNameDemo = "2.5";
    const int VersionCodeDemo = 10;

    // Set for the length of one demo build: the only thing that differs from the 4.x build.
    static bool withLookAround;

    // Where SetupFromCommandLine writes, and how the close-up engine is framed. 2.1 keeps the
    // values it shipped with; the 2.2 entry changes them for the length of one build only.
    static string sceneOut = ScenePath;
    static float inspectLengthMeters = 0.70f;
    static float inspectDistanceMeters = 0.65f;
    static float inspectHeightOffsetMeters = -0.10f;

    // Names the Blender pass gives the lesson parts, so nothing here has to guess by coordinates.
    const string ScrewAOuter = "Screw_A_Outer";
    const string ScrewAInner = "Screw_A_Inner";
    const string ScrewBOuter = "Screw_B_Outer";
    const string ScrewBInner = "Screw_B_Inner";
    const string ClampAUpper = "Clamp_A_Upper";
    const string ClampALower = "Clamp_A_Lower";
    const string ClampBUpper = "Clamp_B_Upper";
    const string ClampBLower = "Clamp_B_Lower";
    const string ModuleP1 = "Mesh_0.001";     // Mesh_0.013 is folded into this one
    const string ModuleP1Child = "Mesh_0.013";
    const string ModuleP2 = "Mesh_0.008";

    /// <summary>Diagnostic switch: build the 2.1 scene with the model swapped in but no lesson, to
    /// tell a scene/asset crash apart from a component one.</summary>
    public static bool SkipLesson;

    /// <summary>Diagnostic: leave the four screw components off the scene.</summary>
    public static bool skipScrews;

    /// <summary>Diagnostic: leave the EngineCourse component (and its panels) off the scene.</summary>
    public static bool skipCourse;

    /// <summary>2.6 only: build the parts tray and wire every removable part to its silhouette.</summary>
    public static bool withPartsBoard;

    /// <summary>The second model in the engine step's opening screen that has to open the close-up.</summary>
    const string WireSwapSecondSwitch = "Mesh_0.013";

    /// <summary>Set by <see cref="WireSwap"/>; <see cref="WireLesson"/> puts it in the step's list so
    /// the view mode re-arms its pick collider every time the step is entered.</summary>
    static PartToggleDrag extraSwitch;

    [MenuItem("Tools/Aircraft/V21 Setup Lesson Scene (2.1)")]
    public static void SetupFromCommandLine()
    {
        ImportModel();
        ImportOverviewModel();

        var scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
        EditorSceneManager.SaveScene(scene, sceneOut);
        Debug.Log($"[V21] {SourceScene} copied to {sceneOut}");

        var view = Object.FindAnyObjectByType<AircraftViewMode>();
        if (view == null) throw new System.InvalidOperationException("[V21] no AircraftViewMode in scene");

        Transform root = WireSwap(view);
        if (SkipLesson) Debug.LogWarning("[V21] lesson wiring SKIPPED (diagnostic build)");
        else WireLesson(view, root);

        // The tool drawer is inherited from the base scene, so its "put the tool down" button is
        // laid out here. The lesson refuses to hand a part over while a tool is still in the fist,
        // and that button is the one-click way out of it.
        var toolMenu = Object.FindAnyObjectByType<AircraftToolMenu>(FindObjectsInactive.Include);
        if (toolMenu != null) AircraftPartsSceneBuilder.EnsureDropToolButton(toolMenu);
        else Debug.LogWarning("[V21] no tool drawer in the scene - drop-tool button not laid out");

        ReplaceOverviewModel(view);
        OrderTakeApartButtons();
        if (withLookAround) AddOverviewLookAround(view);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, sceneOut);
        AssetDatabase.SaveAssets();
        Debug.Log("[V21] scene saved: " + sceneOut);
    }

    [MenuItem("Tools/Aircraft/V21 Setup Swap-Only Scene (diagnostic)")]
    public static void SetupSwapOnlyFromCommandLine()
    {
        SkipLesson = true;
        SetupFromCommandLine();
    }

    /// <summary>
    /// Diagnostic: an empty scene with nothing but the 发电机 model, its own package. If this crashes
    /// too, the model asset is what kills the player; if it runs, the lesson scene's wiring is.
    /// </summary>
    [MenuItem("Tools/Aircraft/V21 Build Model-Only Diagnostic APK")]
    public static void BuildModelOnlyDiagnostic()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
        if (prefab == null) throw new System.InvalidOperationException("[V21] model did not import: " + Fbx);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        instance.transform.position = Vector3.zero;

        var cameraObject = new GameObject("DiagCamera");
        var camera = cameraObject.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 1f);
        cameraObject.transform.position = new Vector3(0f, 0.25f, -0.9f);
        cameraObject.transform.LookAt(Vector3.zero);
        cameraObject.tag = "MainCamera";

        var lightObject = new GameObject("DiagLight");
        var light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 2.5f;
        lightObject.transform.rotation = Quaternion.Euler(45f, -35f, 0f);

        const string diagScene = "Assets/Scenes/V21Diag.unity";
        EditorSceneManager.SaveScene(scene, diagScene);
        Debug.Log("[V21] diagnostic scene saved: " + diagScene);

        BuildTo("Builds/diag_v21.apk", "com.defaultcompany.enginedemo.aircraftparts.diagv21",
            "diag21", "2.1d", 6, diagScene);
    }

    // ---- model ---------------------------------------------------------------------------

    static void ImportModel()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var importer = AssetImporter.GetAtPath(Fbx) as ModelImporter;
        if (importer == null) throw new System.InvalidOperationException("[V21] missing model: " + Fbx);

        importer.globalScale = 1f;
        importer.useFileScale = true;
        importer.meshCompression = ModelImporterMeshCompression.Low;
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        importer.importBlendShapes = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importVisibility = false;
        importer.isReadable = false;
        importer.generateSecondaryUV = false;
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.optimizeMeshPolygons = true;
        importer.optimizeMeshVertices = true;
        importer.weldVertices = true;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.SaveAndReimport();

        ModelSetup.Apply(Dir, Fbx);
        Debug.Log("[V21] model imported, textures and materials wired");
    }

    // ---- 3.1: the Y-20 that replaces the overview airframe --------------------------------
    // Blender export: one mesh, nose along +X, 1.90 x 0.63 x 1.69 m. The airframe it replaces runs
    // lengthwise along its local Z (AircraftSpawn turns the whole rig so that axis reads side-on),
    // so the model is turned a quarter turn when it is hung in place. Its maps are 8K/4K and packed
    // into the blend, so the exporter writes them next to the fbx as yun20.fbm and ModelSetup binds
    // them the same way it binds every other aircraft package.
    const string OverviewDir = "Assets/Models/Yun20";
    const string OverviewFbx = OverviewDir + "/yun20.fbx";
    const string OverviewMaterialPath = OverviewDir + "/yun20.mat";
    const string OverviewRoot = "Yun20_Overview";
    // 90 deg is the side-on presentation the old airframe used; the extra 40 deg is the user's
    // correction, counter-clockwise seen from above, which is a NEGATIVE yaw in Unity's left-handed
    // frame - so 90 - 40 = 50.
    const float OverviewYawDegrees = 50f;
    // The whole-aircraft view is what the customer looks at, and at 2.4 m it read as a toy on the
    // table. The take-apart steps keep their working size: this scale is only carried by the
    // overview airframe, and AircraftSpawn applies it after the size normalisation.
    const float OverviewScale = 8f;
    // Lifted so the aircraft sits above the table line rather than level with it. 4.3: half a metre
    // higher again - at the old height the airframe still crossed the table line on device.
    const float OverviewLiftMeters = 1.0f;
    // At x4 the airframe is 9.6 m long and the standoff rule already parks its centre 5.1 m away,
    // which still put the near edge right on top of where the user starts. Pushed along the view
    // direction so the whole aircraft reads in front of them instead of around them.
    const float OverviewPushForwardMeters = 9f;

    static void ImportOverviewModel()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var importer = AssetImporter.GetAtPath(OverviewFbx) as ModelImporter;
        if (importer == null)
            throw new System.InvalidOperationException("[V31] missing model: " + OverviewFbx);

        importer.globalScale = 1f;
        importer.useFileScale = true;
        // Off, not Low. Vertex compression costs the most on large curved panels, and on a 236k
        // triangle aircraft skin that is exactly where the faceted, shattered look showed up.
        importer.meshCompression = ModelImporterMeshCompression.Off;
        importer.importAnimation = false;
        importer.animationType = ModelImporterAnimationType.None;
        importer.importBlendShapes = false;
        importer.importCameras = false;
        importer.importLights = false;
        importer.importVisibility = false;
        importer.isReadable = false;
        importer.generateSecondaryUV = false;
        // The model carries its own smoothed normals; importing them verbatim is what keeps the
        // panels smooth instead of per-polygon flat.
        importer.importNormals = ModelImporterNormals.Import;
        importer.importTangents = ModelImporterTangents.CalculateMikk;
        importer.optimizeMeshPolygons = true;
        importer.optimizeMeshVertices = true;
        importer.weldVertices = true;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.SaveAndReimport();

        SetupOverviewMaterials();
        Debug.Log("[V31] overview model imported, textures and material wired");
    }

    /// <summary>
    /// Builds the overview material by hand instead of letting the FBX importer guess: this model
    /// ships base colour, a normal map and separate metallic / roughness maps, which URP cannot use
    /// as-is. The roughness/metallic pair is packed into one metallic-smoothness map (R = metallic,
    /// A = smoothness) by the Blender export, and the normal map only does its job when the texture
    /// is imported as a normal map - otherwise the surface reads as flat painted plastic.
    /// </summary>
    static void SetupOverviewMaterials()
    {
        ConfigureOverviewTexture(OverviewDir + "/yun20_basecolor.jpg", normal: false, linear: false);
        ConfigureOverviewTexture(OverviewDir + "/yun20_normal.png", normal: true, linear: true);
        ConfigureOverviewTexture(OverviewDir + "/yun20_ms.png", normal: false, linear: true);

        var baseMap = AssetDatabase.LoadAssetAtPath<Texture2D>(OverviewDir + "/yun20_basecolor.jpg");
        var normalMap = AssetDatabase.LoadAssetAtPath<Texture2D>(OverviewDir + "/yun20_normal.png");
        var glossMap = AssetDatabase.LoadAssetAtPath<Texture2D>(OverviewDir + "/yun20_ms.png");

        if (baseMap == null || normalMap == null || glossMap == null)
            throw new System.InvalidOperationException(
                "[V31] overview maps missing - base/normal/metallic-smoothness must all be in " + OverviewDir);

        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) throw new System.InvalidOperationException("[V31] URP Lit shader not found");

        var mat = AssetDatabase.LoadAssetAtPath<Material>(OverviewMaterialPath);
        if (mat == null)
        {
            mat = new Material(shader) { name = "yun20" };
            AssetDatabase.CreateAsset(mat, OverviewMaterialPath);
        }
        mat.shader = shader;

        mat.SetTexture("_BaseMap", baseMap);
        mat.SetColor("_BaseColor", Color.white);
        mat.SetTexture("_BumpMap", normalMap);
        mat.SetFloat("_BumpScale", 1f);
        mat.EnableKeyword("_NORMALMAP");
        mat.SetTexture("_MetallicGlossMap", glossMap);
        mat.SetFloat("_Metallic", 1f);          // 1 = read the value from the map
        mat.SetFloat("_Smoothness", 1f);
        mat.SetFloat("_SmoothnessTextureChannel", 0f);   // smoothness lives in the map's alpha
        mat.EnableKeyword("_METALLICSPECGLOSSMAP");
        mat.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
        mat.SetFloat("_Surface", 0f);
        mat.SetFloat("_ZWrite", 1f);
        mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.One);
        mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.Zero);
        mat.SetOverrideTag("RenderType", "Opaque");
        mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;

        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(OverviewMaterialPath, ImportAssetOptions.ForceSynchronousImport);
        Debug.Log($"[V31] overview material wired: base={baseMap.name} normal={normalMap.name} " +
                  $"ms={glossMap.name}");
    }

    static void ConfigureOverviewTexture(string path, bool normal, bool linear)
    {
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp == null)
        {
            Debug.LogWarning("[V31] texture not importable: " + path);
            return;
        }

        imp.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        imp.sRGBTexture = !linear;
        imp.maxTextureSize = 4096;
        imp.mipmapEnabled = true;
        imp.anisoLevel = 8;
        imp.textureCompression = TextureImporterCompression.CompressedHQ;
        imp.compressionQuality = 100;

        var android = imp.GetPlatformTextureSettings("Android");
        android.overridden = true;
        android.maxTextureSize = 4096;
        android.textureCompression = TextureImporterCompression.CompressedHQ;
        android.compressionQuality = 100;
        imp.SetPlatformTextureSettings(android);
        imp.SaveAndReimport();
    }

    /// <summary>
    /// Hangs the new model under the overview assembly and switches the old chunks off. They are
    /// hidden rather than deleted on purpose: the same objects are referenced from the other two
    /// modes, from the outline/ghost wiring and from the high-detail swaps, so deleting them would
    /// leave those links pointing at nothing.
    /// </summary>
    static void ReplaceOverviewModel(AircraftViewMode view)
    {
        if (view == null || view.overviewAssembly == null)
            throw new System.InvalidOperationException("[V31] overview assembly is not wired in the scene");

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(OverviewFbx);
        if (prefab == null)
            throw new System.InvalidOperationException("[V31] model did not import: " + OverviewFbx);

        var host = view.overviewAssembly;

        var stale = host.Find(OverviewRoot);
        if (stale != null) Object.DestroyImmediate(stale.gameObject);

        // Measured from the chunks that are about to be hidden. AircraftSpawn normalises the whole
        // rig against whatever the overview airframe measures, so the replacement has to stand in
        // for the old model at the SAME size - otherwise the 2.4 m normalisation lands on a
        // different factor than the one this lesson was tuned around, and every assembly under the
        // aircraft (the engine take-apart included) comes out at that new, smaller scale.
        float oldExtent = HorizontalExtent(host);

        int hidden = 0;
        for (int i = 0; i < host.childCount; i++)
        {
            var child = host.GetChild(i);
            if (child == null) continue;
            if (!child.gameObject.activeSelf) continue;
            child.gameObject.SetActive(false);
            hidden++;
        }

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, host);
        instance.name = OverviewRoot;
        // Left at rest here on purpose. The presentation yaw, the x2 scale and the lift are all
        // applied by AircraftSpawn after it has normalised the size: turning the model before that
        // would inflate the axis-aligned bounds, and the normaliser would shrink the aircraft to
        // compensate - the model would silently come out smaller than asked for.
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one;

        // Unpacked on purpose: a prefab instance with transform overrides in the scene is what makes
        // the player assert on the Loading.Preload thread at the end of the first scene load.
        if (PrefabUtility.IsPartOfPrefabInstance(instance))
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely,
                                               InteractionMode.AutomatedAction);

        float newExtent = HorizontalExtent(instance.transform);
        float standIn = 1f;
        if (oldExtent > 0.0001f && newExtent > 0.0001f)
        {
            standIn = oldExtent / newExtent;
            instance.transform.localScale = Vector3.one * standIn;
            Debug.Log($"[V31] overview stand-in scale x{standIn:F3} " +
                      $"(old airframe extent {oldExtent:F3} m, new model {newExtent:F3} m) - " +
                      "the rest of the rig keeps the scale it was tuned at");
        }
        else
        {
            Debug.LogWarning($"[V31] could not measure the airframe (old {oldExtent:F3}, " +
                             $"new {newExtent:F3}) - the take-apart assemblies may change size");
        }

        var renders = instance.GetComponentsInChildren<Renderer>(true);
        var mat = AssetDatabase.LoadAssetAtPath<Material>(OverviewMaterialPath);
        if (mat != null)
        {
            foreach (var r in renders)
            {
                r.sharedMaterial = mat;
                EditorUtility.SetDirty(r);
            }
        }

        // The bigger whole-aircraft view is carried by the overview assembly alone, so the
        // take-apart steps keep the size they were tuned at.
        var spawn = Object.FindAnyObjectByType<AircraftSpawn>(FindObjectsInactive.Include);
        if (spawn != null)
        {
            spawn.overviewAssembly = host;
            spawn.overviewExtraScale = OverviewScale;
            spawn.overviewExtraYawDegrees = OverviewYawDegrees;
            spawn.overviewExtraOffset = Vector3.up * OverviewLiftMeters;
            // Only the initial placement of the whole rig moves; the take-apart steps bring their
            // assembly to the user, so they are unaffected by where the aircraft starts.
            spawn.approachOffsetMeters = OverviewPushForwardMeters;
            EditorUtility.SetDirty(spawn);
        }
        else
        {
            Debug.LogWarning("[V31] no AircraftSpawn in the scene - overview scale not applied");
        }

        EditorUtility.SetDirty(instance);
        Debug.Log($"[V31] overview model swapped: {hidden} old chunk(s) hidden, " +
                  $"'{prefab.name}' added under '{host.name}' ({renders.Length} renderer(s), " +
                  $"material={(mat != null ? mat.name : "MISSING")}, yaw {OverviewYawDegrees} deg, " +
                  $"overview scale x{OverviewScale})");
    }

    /// <summary>
    /// The settings panel is inherited from the base scene, so its two take-apart buttons are put in
    /// order here instead of at creation time: the 发电机 goes in the top slot and the 蒙皮 under it.
    /// Written as "engine on the higher row, skin on the lower one" rather than as a swap, so
    /// running it on a scene that is already in order changes nothing.
    /// </summary>
    static void OrderTakeApartButtons()
    {
        var menu = Object.FindAnyObjectByType<AircraftMenu>(FindObjectsInactive.Include);
        if (menu == null || menu.entries == null)
        {
            Debug.LogWarning("[V21] no settings panel in the scene - button order left as it was");
            return;
        }

        AircraftMenu.Entry engine = null, skin = null;
        foreach (var entry in menu.entries)
        {
            if (entry == null || entry.background == null) continue;
            if (entry.mode == AircraftMode.EngineDisassembly) engine = entry;
            else if (entry.mode == AircraftMode.SkinDisassembly) skin = entry;
        }

        if (engine == null || skin == null)
        {
            Debug.LogWarning("[V21] settings panel is missing one of the take-apart buttons");
            return;
        }

        var engineRect = (RectTransform)engine.background.transform;
        var skinRect = (RectTransform)skin.background.transform;

        Vector2 enginePos = engineRect.anchoredPosition;
        Vector2 skinPos = skinRect.anchoredPosition;
        float top = Mathf.Max(enginePos.y, skinPos.y);
        float bottom = Mathf.Min(enginePos.y, skinPos.y);

        engineRect.anchoredPosition = new Vector2(enginePos.x, top);
        skinRect.anchoredPosition = new Vector2(skinPos.x, bottom);
        EditorUtility.SetDirty(engineRect);
        EditorUtility.SetDirty(skinRect);

        Debug.Log($"[V21] settings panel order: '发电机拆装' at y={top:F0}, '蒙皮拆装' at y={bottom:F0}");
    }

    /// <summary>
    /// demo only: hangs the look-around on the airframe itself. That placement is the "overview
    /// only" rule - AircraftViewMode switches the airframe off for either take-apart, so the
    /// component goes with it and the trigger keeps meaning "grab the part" in those steps.
    /// </summary>
    static void AddOverviewLookAround(AircraftViewMode view)
    {
        var airframe = view != null ? view.overviewAssembly : null;
        if (airframe == null)
        {
            Debug.LogWarning("[V21] demo: no overview airframe - the look-around was not added");
            return;
        }

        var orbit = airframe.GetComponent<OverviewLookAround>();
        if (orbit == null) orbit = airframe.gameObject.AddComponent<OverviewLookAround>();

        orbit.view = view;
        orbit.target = airframe;
        orbit.trackingOrigin = view.xrOrigin;

        var camera = Camera.main;
        if (camera != null) orbit.head = camera.transform;
        orbit.rightHand = FindInHierarchy(view.xrOrigin, "Right Controller");
        orbit.leftHand = FindInHierarchy(view.xrOrigin, "Left Controller");
        orbit.menu = Object.FindAnyObjectByType<AircraftMenu>(FindObjectsInactive.Include);

        EditorUtility.SetDirty(orbit);
        Debug.Log("[V21] demo: look-around on '" + airframe.name + "' (right hand '" +
                  (orbit.rightHand != null ? orbit.rightHand.name : "none") + "', menu '" +
                  (orbit.menu != null ? orbit.menu.name : "none") + "')");
    }

    static Transform FindInHierarchy(Transform root, string name)
    {
        if (root == null) return null;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t != null && t.name == name) return t;
        return null;
    }

    /// <summary>Largest horizontal extent of a subtree, from the renderers that are switched on.</summary>
    static float HorizontalExtent(Transform root)
    {
        bool started = false;
        var acc = new Bounds();
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || !r.enabled) continue;
            if (!started) { acc = r.bounds; started = true; }
            else acc.Encapsulate(r.bounds);
        }
        return started ? Mathf.Max(acc.size.x, acc.size.z) : 0f;
    }

    // ---- the swap the step already had ----------------------------------------------------

    static Transform WireSwap(AircraftViewMode view)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
        if (prefab == null) throw new System.InvalidOperationException("[V21] model did not import: " + Fbx);

        var engine = view.engineAssembly;
        if (engine == null) throw new System.InvalidOperationException("[V21] view has no engine assembly");

        var casing = (view.engineDraggables ?? new PartToggleDrag[0]).FirstOrDefault(d => d != null);
        if (casing == null) throw new System.InvalidOperationException("[V21] no casing part to click");

        extraSwitch = null;

        var stale = engine.parent.Find(AssemblyName);
        if (stale != null) Object.DestroyImmediate(stale.gameObject);

        var root = new GameObject(AssemblyName);
        root.transform.SetParent(engine.parent, false);
        root.transform.SetPositionAndRotation(engine.position, engine.rotation);
        root.transform.localScale = Vector3.one;

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one;

        // Unpack before anything touches it. The lesson adds Rigidbodies, colliders and cross-wired
        // components to these meshes and reparents one of them, which otherwise lands in the scene as
        // prefab-instance overrides - the thing that assert in the Loading.Preload thread. As plain
        // scene objects the scene serialises exactly like 1.3's, which the device already runs.
        PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely,
            InteractionMode.AutomatedAction);

        root.SetActive(false);

        var inspect = casing.GetComponent<EngineInspect>();
        if (inspect == null) inspect = casing.gameObject.AddComponent<EngineInspect>();
        inspect.lowDetail = engine;          // the whole 1.3 engine goes on the click
        inspect.highDetail = root.transform;
        inspect.targetLengthMeters = inspectLengthMeters;
        inspect.distanceMeters = inspectDistanceMeters;
        inspect.heightOffsetMeters = inspectHeightOffsetMeters;
        inspect.yawOffsetDegrees = 180f;
        inspect.followHead = false;          // hangs where it was placed
        EditorUtility.SetDirty(inspect);

        var casingInteraction = casing.GetComponent<PartInteraction>();
        if (casingInteraction == null) casingInteraction = casing.gameObject.AddComponent<PartInteraction>();
        casingInteraction.inspect = inspect;
        EditorUtility.SetDirty(casingInteraction);

        // Step one is "click the casing", so the casing gets the same green rim every other step
        // gets on the part it asks for.
        AttachOutline(casing.transform);

        // A second model is visible in the same opening screen. It used to be draggable - it is in
        // no view-mode list, so nothing ever switched its grab off, and clicking it just slid it
        // around. Both models are the engine's outer skin as far as the player is concerned, so
        // clicking either one has to open the close-up.
        var sibling = casing.transform.parent != null ? casing.transform.parent.Find(WireSwapSecondSwitch) : null;
        if (sibling != null)
        {
            var drag = sibling.GetComponent<PartToggleDrag>();
            if (drag == null) drag = sibling.gameObject.AddComponent<PartToggleDrag>();

            var interaction = sibling.GetComponent<PartInteraction>();
            if (interaction == null) interaction = sibling.gameObject.AddComponent<PartInteraction>();
            interaction.inspect = inspect;         // same click-to-enter path as the casing
            interaction.returnHome = false;        // never dragged, so never snapped anywhere
            drag.interaction = interaction;

            AttachOutline(sibling);
            extraSwitch = drag;

            EditorUtility.SetDirty(drag);
            EditorUtility.SetDirty(interaction);
            Debug.Log($"[V21] second switch wired: click {sibling.name} also opens the close-up");
        }
        else
        {
            Debug.LogWarning("[V21] second switch not found: " + WireSwapSecondSwitch);
        }

        Debug.Log($"[V21] swap wired: click {casing.name} -> {engine.name} off, {AssemblyName} on");
        return root.transform;
    }

    // ---- the lesson -----------------------------------------------------------------------

    static void WireLesson(AircraftViewMode view, Transform root)
    {
        Transform instance = root.childCount > 0 ? root.GetChild(0) : null;
        if (instance == null) throw new System.InvalidOperationException("[V21] model instance missing");

        // 0.001 and 0.013 travel together from here on, so one drag takes both.
        Transform moduleP1 = Find(instance, ModuleP1);
        Transform moduleP1Child = Find(instance, ModuleP1Child);
        if (moduleP1 != null && moduleP1Child != null)
        {
            moduleP1Child.SetParent(moduleP1, true);
            Debug.Log($"[V21] {ModuleP1Child} folded into {ModuleP1}");
        }

        var clampsAUpper = Find(instance, ClampAUpper);
        var clampsALower = Find(instance, ClampALower);
        var clampsBUpper = Find(instance, ClampBUpper);
        var clampsBLower = Find(instance, ClampBLower);
        var moduleP2 = Find(instance, ModuleP2);

        var casing = (view.engineDraggables ?? new PartToggleDrag[0]).FirstOrDefault(d => d != null);

        var clampDrags = new List<PartToggleDrag>();
        var clampLocks = new List<CourseLock>();
        foreach (var clamp in new[] { clampsAUpper, clampsALower, clampsBUpper, clampsBLower })
        {
            if (clamp == null) throw new System.InvalidOperationException("[V21] clamp missing: " + clampsAUpper);
            var drag = MakeDraggable(clamp, instance);
            clampDrags.Add(drag);
            clampLocks.Add(MakeLock(clamp, "这颗螺丝还没拧下来"));
        }

        if (moduleP1 == null) throw new System.InvalidOperationException("[V21] module missing: " + ModuleP1);
        if (moduleP2 == null) throw new System.InvalidOperationException("[V21] module missing: " + ModuleP2);
        var dragP1 = MakeDraggable(moduleP1, instance);
        var dragP2 = MakeDraggable(moduleP2, instance);
        var lockP1 = MakeLock(moduleP1, "先把 A 组的螺丝和两个半环拆掉");
        var lockP2 = MakeLock(moduleP2, "先把 B 组的螺丝和两个半环拆掉");

        var screwsA = new ScrewBolt[0];
        var screwsB = new ScrewBolt[0];
        if (!skipScrews)
        {
            screwsA = new[]
            {
                MakeScrew(instance, ScrewAOuter, clampsAUpper, false),
                MakeScrew(instance, ScrewAInner, clampsALower, false),
            };
            screwsB = new[]
            {
                MakeScrew(instance, ScrewBOuter, clampsBUpper, true),
                MakeScrew(instance, ScrewBInner, clampsBLower, true),
            };
        }

        if (!skipCourse)
        {
            // The course lives on the view's own GameObject: that one is always active, so the panels
            // and the reset keep working while the engine copy is parked inactive.
            var course = view.gameObject.GetComponent<EngineCourse>();
            if (course == null) course = view.gameObject.AddComponent<EngineCourse>();
            course.view = view;
            course.screwsA = screwsA;
            course.screwsB = screwsB;
            course.clampsA = new[] { clampDrags[0], clampDrags[1] };
            course.clampsB = new[] { clampDrags[2], clampDrags[3] };
            course.moduleP1 = dragP1;
            course.moduleP2 = dragP2;
            course.clampLocks = clampLocks.ToArray();
            course.moduleP1Lock = lockP1;
            course.moduleP2Lock = lockP2;
            EditorUtility.SetDirty(course);
        }

        // Everything the lesson unlocks has to be reset by the overview, so it all belongs to the
        // engine step's draggable list (the casing switch keeps its place at the front).
        var all = new List<PartToggleDrag>();
        if (casing != null) all.Add(casing);
        all.AddRange(clampDrags);
        all.Add(dragP1);
        all.Add(dragP2);
        // The second clickable model belongs to this step: that list is what re-arms the pick
        // collider every time the step is entered. It is not part of the lesson order, so it goes
        // last, after the casing and the parts the course tracks.
        if (extraSwitch != null && !all.Contains(extraSwitch)) all.Add(extraSwitch);

        view.engineDraggables = all.ToArray();
        EditorUtility.SetDirty(view);

        Debug.Log($"[V21] lesson wired: {screwsA.Length + screwsB.Length} screws, {clampDrags.Count} clamps, " +
                  $"modules {moduleP1.name} + {moduleP2.name}; {view.engineDraggables.Length} draggables in the step");

        if (withPartsBoard) WirePartsBoard(instance, screwsA.Concat(screwsB).ToArray());
        DisableOrphanDraggables(instance);
    }

    /// <summary>
    /// The airframe still carries a leftover mesh of the low-detail engine's 0.013 module. It sits
    /// in neither the skin nor the engine draggable list, so <see cref="AircraftViewMode"/> never
    /// switches it off and it stays grabbable in every step - in the engine step's opening screen
    /// that reads as "I can still drag the exhaust pipe", and it can never be dropped on the parts
    /// tray either, because the tray only carries lesson parts. It is backdrop, not lesson: the
    /// grab goes away.
    /// </summary>
    static void DisableOrphanDraggables(Transform instance)
    {
        var view = Object.FindAnyObjectByType<AircraftViewMode>();
        var draggables = Object.FindObjectsByType<PartToggleDrag>(FindObjectsInactive.Include);

        foreach (var drag in draggables)
        {
            if (drag == null) continue;
            if (drag.transform.IsChildOf(instance)) continue;                  // lesson parts
            if (view != null && (InList(view.skinDraggables, drag) || InList(view.engineDraggables, drag)))
                continue;                                                      // driven by the view mode

            drag.SetInteractable(false);        // kills the pick collider too
            drag.enabled = false;
            var interaction = drag.GetComponent<PartInteraction>();
            if (interaction != null) interaction.enabled = false;

            Debug.Log($"[V21] orphan draggable disabled: {drag.name} " +
                      $"({drag.transform.parent?.name}) - not part of the lesson");
        }
    }

    static bool InList(PartToggleDrag[] list, PartToggleDrag drag)
    {
        if (list == null) return false;
        for (int i = 0; i < list.Length; i++) if (list[i] == drag) return true;
        return false;
    }

    // ---- 2.6: the parts tray --------------------------------------------------------------

    /// <summary>
    /// 2.6: builds the wooden tray and gives every removable part - the four screws included - a
    /// silhouette to snap into. The tray is a scene root of its own: it follows the head at run
    /// time, so it must not inherit the engine copy's re-posing.
    /// </summary>
    static void WirePartsBoard(Transform instance, ScrewBolt[] screws)
    {
        var parts = new List<Transform>();
        var automatic = new List<bool>();

        for (int i = 0; i < screws.Length; i++)
        {
            if (screws[i] == null) continue;
            parts.Add(screws[i].transform);
            automatic.Add(true);            // flies here by itself, never dragged
        }

        foreach (var name in new[] { ClampAUpper, ClampALower, ClampBUpper, ClampBLower, ModuleP1, ModuleP2 })
        {
            var part = Find(instance, name);
            if (part == null)
            {
                Debug.LogWarning("[V21] board: part missing " + name);
                continue;
            }
            parts.Add(part);
            automatic.Add(false);
        }

        var board = BuildPartsBoard(parts.ToArray(), automatic.ToArray());

        for (int i = 0; i < screws.Length; i++)
        {
            if (screws[i] == null) continue;
            var slot = board.SlotFor(screws[i].transform);
            if (slot == null || slot.ghost == null) continue;
            screws[i].boardSlot = slot.ghost;
            EditorUtility.SetDirty(screws[i]);
        }
    }

    static PartsBoard BuildPartsBoard(Transform[] parts, bool[] automatic)
    {
        var wood = BoardWoodMaterial();
        if (wood == null)
            throw new System.InvalidOperationException("[V21] board material missing: Assets/Materials/TableMat.mat");

        var ghostMaterial = BoardGhostMaterial();

        var stale = GameObject.Find("PartsBoard");
        if (stale != null) Object.DestroyImmediate(stale);

        var root = new GameObject("PartsBoard");
        var board = root.AddComponent<PartsBoard>();
        board.inspect = Object.FindAnyObjectByType<EngineInspect>();
        board.snapMeters = 0.03f;

        // The frame belongs under Visuals: the tray is only ever shown while the close-up is open,
        // and a frame left outside that group sits on the floor of the overview.
        var visuals = new GameObject("Visuals");
        visuals.transform.SetParent(root.transform, false);
        visuals.transform.localPosition = Vector3.zero;
        board.visuals = visuals.transform;

        var frame = GameObject.CreatePrimitive(PrimitiveType.Cube);
        frame.name = "Frame";
        Object.DestroyImmediate(frame.GetComponent<Collider>());
        frame.transform.SetParent(visuals.transform, false);
        frame.GetComponent<MeshRenderer>().sharedMaterial = wood;
        board.boardFrame = frame.transform;

        var slots = new List<PartsBoard.Slot>();
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] == null) continue;
            var ghost = MakeGhost(parts[i], visuals.transform, ghostMaterial);
            slots.Add(new PartsBoard.Slot
            {
                label = parts[i].name,
                ghost = ghost,
                part = parts[i],
                automatic = automatic != null && i < automatic.Length && automatic[i],
            });
        }
        board.slots = slots.ToArray();

        EditorUtility.SetDirty(board);
        Debug.Log($"[V21] parts board: {slots.Count} slot(s) - " +
                  $"{slots.FindAll(s => s.automatic).Count} automatic (screws), " +
                  $"{slots.FindAll(s => !s.automatic).Count} dragged");
        return board;
    }

    /// <summary>
    /// A silhouette of one part: a plain copy of its mesh hierarchy, stripped of every behaviour and
    /// with its geometry centred on the copy's own origin - these FBX parts all pivot at the model
    /// origin, so a copy left as-is would hang off the edge of the tray.
    /// </summary>
    static Transform MakeGhost(Transform part, Transform parent, Material material)
    {
        var clone = Object.Instantiate(part.gameObject);
        clone.name = part.name + "_Ghost";
        clone.transform.SetParent(parent, false);
        clone.transform.localPosition = Vector3.zero;
        clone.transform.localRotation = Quaternion.identity;
        clone.transform.localScale = Vector3.one;

        foreach (var mb in clone.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(mb);
        foreach (var c in clone.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        foreach (var body in clone.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(body);

        for (int i = clone.transform.childCount - 1; i >= 0; i--)
        {
            var child = clone.transform.GetChild(i);
            if (child.name.IndexOf("Outline", System.StringComparison.OrdinalIgnoreCase) >= 0)
                Object.DestroyImmediate(child.gameObject);
        }

        foreach (var r in clone.GetComponentsInChildren<MeshRenderer>(true))
        {
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        // Centre the geometry: everything this copy draws moves as one, so shifting the direct
        // children is enough however deep the meshes sit inside the part.
        Bounds world = new Bounds(clone.transform.position, Vector3.zero);
        bool any = false;
        foreach (var r in clone.GetComponentsInChildren<Renderer>(true))
        {
            if (!any) { world = r.bounds; any = true; }
            else world.Encapsulate(r.bounds);
        }
        if (any)
        {
            Vector3 shift = clone.transform.InverseTransformPoint(world.center);
            for (int i = 0; i < clone.transform.childCount; i++)
                clone.transform.GetChild(i).localPosition -= shift;
        }

        return clone.transform;
    }

    /// <summary>
    /// The tray's wood. TableMat on its own left one face of the 2 cm slab reading almost black:
    /// the board hangs beside the player, so only one of its faces can face the room light and the
    /// rest came out as dark grey rather than wood. A little self-illumination in the same wood
    /// tone keeps every face wooden, which is what "the tray is wood" has to look like.
    /// </summary>
    static Material BoardWoodMaterial()
    {
        const string path = "Assets/Materials/PartsBoardWood.mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null) return existing;

        var source = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/TableMat.mat");
        if (source == null) return null;

        var material = new Material(source) { name = "PartsBoardWood" };
        var wood = new Color(0.62f, 0.45f, 0.29f, 1f);

        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", wood);
        if (material.HasProperty("_Color")) material.SetColor("_Color", wood);
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.2f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);

        if (material.HasProperty("_EmissionColor"))
        {
            material.SetColor("_EmissionColor", wood * 0.55f);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }

        AssetDatabase.CreateAsset(material, path);
        // The build runs straight after this, and a scene that references an asset which is still
        // only in memory is what packs into a corrupt level0 ("Position out of bounds!" on the
        // player's Loading.Preload thread).
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        Debug.Log("[V21] parts board wood material created: " + path);
        return material;
    }

    static Material BoardGhostMaterial()
    {
        const string path = "Assets/Materials/PartsBoardGhost.mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null) return existing;

        var source = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/GhostMarker.mat");
        Material material;
        if (source != null)
        {
            material = new Material(source) { name = "PartsBoardGhost" };
            if (material.HasProperty("_Color"))
                material.SetColor("_Color", new Color(0.35f, 0.9f, 1f, 0.30f));
        }
        else
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            material = new Material(shader) { name = "PartsBoardGhost" };
            material.color = new Color(0.35f, 0.9f, 1f, 0.35f);
        }

        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    static ScrewBolt MakeScrew(Transform instance, string screwName, Transform clamp, bool locked)
    {
        Transform screw = Find(instance, screwName);
        if (screw == null) throw new System.InvalidOperationException("[V21] screw missing: " + screwName);

        var bolt = screw.GetComponent<ScrewBolt>();
        if (bolt == null) bolt = screw.gameObject.AddComponent<ScrewBolt>();
        bolt.screwId = screwName;
        bolt.driverToolIndex = 0;             // flat-blade
        // 2.5: demo10's numbers, unchanged. Contact 2 cm, one full wrist turn lifts the head 2 cm,
        // which is also where it leaves the seat and starts floating.
        bolt.contactMeters = 0.02f;
        bolt.hintMeters = 0.16f;
        bolt.riseMetersPerTurn = 0.02f;
        // 2.6b: half the old travel - 1 cm out is enough for it to be on its way to the tray.
        bolt.maxRiseMeters = 0.01f;
        // 2.6h: the same half turn for all four. The old height test let one screw - B's outer one -
        // ask for several extra turns, because the wrist turn it could read depended on the axis
        // that screw happens to lie on.
        bolt.turnDegreesToRelease = 180f;
        bolt.lockedByCourse = locked;
        EditorUtility.SetDirty(bolt);

        AttachOutline(screw);
        Debug.Log($"[V21] screw {screwName} -> clamp {(clamp != null ? clamp.name : "none")}, " +
                  $"locked={locked}");
        return bolt;
    }

    static PartToggleDrag MakeDraggable(Transform part, Transform homeAnchor)
    {
        var drag = part.GetComponent<PartToggleDrag>();
        if (drag == null) drag = part.gameObject.AddComponent<PartToggleDrag>();

        var body = part.GetComponent<Rigidbody>();
        if (body == null)
        {
            body = part.gameObject.AddComponent<Rigidbody>();
            body.useGravity = false;
            body.isKinematic = true;
        }

        var collider = part.GetComponent<BoxCollider>();
        if (collider == null) collider = part.gameObject.AddComponent<BoxCollider>();
        Bounds local = LocalBoundsOf(part);
        collider.center = local.center;
        collider.size = local.size;
        EditorUtility.SetDirty(collider);

        var interaction = part.GetComponent<PartInteraction>();
        if (interaction == null) interaction = part.gameObject.AddComponent<PartInteraction>();
        interaction.returnHome = true;
        interaction.homeAnchor = homeAnchor;
        interaction.snapDistance = 0.30f;
        EditorUtility.SetDirty(interaction);

        drag.interaction = interaction;
        drag.resetOnOverview = true;
        EditorUtility.SetDirty(drag);

        AttachOutline(part);
        Debug.Log($"[V21] draggable {part.name}: collider {local.size.ToString("F3")}");
        return drag;
    }

    /// <summary>
    /// Silhouette shell for the lesson's green rim, using the project's own EngineDemo/PartOutline
    /// material. Same shape as AircraftPartsSceneBuilder.AttachOutline: one shell per mesh, carrying
    /// the mesh's transform relative to the part, hidden until PartOutlineShell lights it.
    /// </summary>
    static void AttachOutline(Transform part)
    {
        var stale = part.Find(part.name + "_Outline");
        if (stale != null) Object.DestroyImmediate(stale.gameObject);

        var material = AssetDatabase.LoadAssetAtPath<Material>("Assets/Materials/PartOutline.mat");
        if (material == null)
            throw new System.InvalidOperationException("[V21] outline material missing: Assets/Materials/PartOutline.mat");

        var shellRoot = new GameObject(part.name + "_Outline");
        shellRoot.transform.SetParent(part, false);
        shellRoot.transform.localPosition = Vector3.zero;
        shellRoot.transform.localRotation = Quaternion.identity;
        shellRoot.transform.localScale = Vector3.one;

        int shells = 0;
        foreach (var src in part.GetComponentsInChildren<MeshFilter>(true))
        {
            if (src.sharedMesh == null) continue;

            var shell = new GameObject(src.gameObject.name + "_Outline");
            shell.transform.SetParent(shellRoot.transform, false);
            shell.transform.localPosition = shellRoot.transform.InverseTransformPoint(src.transform.position);
            shell.transform.localRotation = Quaternion.Inverse(shellRoot.transform.rotation) * src.transform.rotation;
            shell.transform.localScale = RelativeScale(src.transform.lossyScale, shellRoot.transform.lossyScale);

            shell.AddComponent<MeshFilter>().sharedMesh = src.sharedMesh;
            var renderer = shell.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            shells++;
        }

        shellRoot.SetActive(false);

        var holder = part.GetComponent<PartOutlineShell>();
        if (holder == null) holder = part.gameObject.AddComponent<PartOutlineShell>();
        holder.shell = shellRoot;
        holder.worldWidth = 0.006f;
        EditorUtility.SetDirty(holder);

        Debug.Log($"[V21] outline for {part.name}: {shells} shell(s)");
    }

    static Vector3 RelativeScale(Vector3 child, Vector3 parent) => new Vector3(
        child.x / Safe(parent.x), child.y / Safe(parent.y), child.z / Safe(parent.z));

    static float Safe(float v) => Mathf.Abs(v) < 1e-6f ? 1f : v;

    static CourseLock MakeLock(Transform part, string reason)
    {
        var gate = part.GetComponent<CourseLock>();
        if (gate == null) gate = part.gameObject.AddComponent<CourseLock>();
        gate.locked = true;
        gate.reason = reason;
        gate.showHint = true;
        EditorUtility.SetDirty(gate);
        return gate;
    }

    static Transform Find(Transform root, string name)
    {
        var all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
            if (all[i].name == name) return all[i];
        return null;
    }

    static Bounds LocalBoundsOf(Transform target)
    {
        // This part's own mesh only. The folded sub-mesh (0.013) and the clamps' distant children
        // would otherwise inflate the grab box to metres across, which then swallows half the engine.
        var own = target.GetComponents<MeshFilter>();
        var filters = own.Length > 0 ? own : target.GetComponentsInChildren<MeshFilter>(true);
        bool any = false;
        Bounds bounds = new Bounds(Vector3.zero, Vector3.zero);
        foreach (var filter in filters)
        {
            if (filter.sharedMesh == null) continue;
            Bounds mesh = filter.sharedMesh.bounds;
            for (int corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    (corner & 1) == 0 ? mesh.min.x : mesh.max.x,
                    (corner & 2) == 0 ? mesh.min.y : mesh.max.y,
                    (corner & 4) == 0 ? mesh.min.z : mesh.max.z);
                Vector3 local = target.InverseTransformPoint(filter.transform.TransformPoint(point));
                if (!any) { bounds = new Bounds(local, Vector3.zero); any = true; }
                else bounds.Encapsulate(local);
            }
        }
        return any ? bounds : new Bounds(Vector3.zero, Vector3.one * 0.05f);
    }

    // ---- build ----------------------------------------------------------------------------

    [MenuItem("Tools/Aircraft/Build test2.1 APK (lesson, keeps 1.3/1.4)")]
    public static void BuildTest21FromCommandLine() => BuildTest21();

    static void BuildTest21()
    {
        if (!File.Exists(ScenePath))
            throw new System.InvalidOperationException("[V21] scene missing, run the V21 setup first: " + ScenePath);
        BuildTo(ApkPath, PackageId, ProductName, VersionName, VersionCode, ScenePath);
    }

    // Stage diagnostics: each one rebuilds the scene with a little less of the lesson in it, packs it
    // under its own package name, so a crash can be pinned on the first stage that adds it.
    [MenuItem("Tools/Aircraft/V21 Stage A - swap only (diag)")]
    public static void StageA() => RunStage(true, true, true, "Builds/diag21a.apk",
        "com.defaultcompany.enginedemo.aircraftparts.diag21a", "diag21a", "2.1a", 7);

    [MenuItem("Tools/Aircraft/V21 Stage B - swap + draggables (diag)")]
    public static void StageB() => RunStage(false, true, true, "Builds/diag21b.apk",
        "com.defaultcompany.enginedemo.aircraftparts.diag21b", "diag21b", "2.1b", 8);

    [MenuItem("Tools/Aircraft/V21 Stage C - swap + draggables + screws (diag)")]
    public static void StageC() => RunStage(false, false, true, "Builds/diag21c.apk",
        "com.defaultcompany.enginedemo.aircraftparts.diag21c", "diag21c", "2.1c", 9);

    /// <summary>The real thing: the whole 2.1 lesson, rebuilt from 1.3.</summary>
    [MenuItem("Tools/Aircraft/V21 Build test2.1 APK - full lesson")]
    public static void BuildFull21()
    {
        try
        {
            SkipLesson = false;
            skipScrews = false;
            skipCourse = false;
            SetupFromCommandLine();
            BuildTo(ApkPath, PackageId, ProductName, "2.1", 14, ScenePath);
        }
        finally
        {
            SkipLesson = false;
            skipScrews = false;
            skipCourse = false;
        }
    }

    /// <summary>
    /// 2.2: the same lesson with the local engine built at 1.5x, so the screws are big enough to
    /// find with the flat-blade driver. Own scene and package - the 2.1 apk is left untouched.
    /// </summary>
    [MenuItem("Tools/Aircraft/V22 Build test2.2 APK (1.5x engine, green outline)")]
    public static void BuildFull22() =>
        BuildLessonTo(ScenePath22, ApkPath22, PackageId22, ProductName22, VersionName22, VersionCode22,
            0.70f * 1.5f, 0.85f, -0.15f);

    /// <summary>
    /// 2.4: the lesson with the step numbering the tutorial now uses, where step one is opening the
    /// engine's close-up. Same framing as 2.2 - it is the one the screws are sized for.
    /// </summary>
    [MenuItem("Tools/Aircraft/V24 Build test2.4 APK (new tutorial steps)")]
    public static void BuildFull24() =>
        BuildLessonTo(ScenePath24, ApkPath24, PackageId24, ProductName24, VersionName24, VersionCode24,
            0.70f * 1.5f, 0.85f, -0.15f);

    /// <summary>
    /// 2.5: the 2.4 lesson, with demo10's screw handling swapped in for the old thread turning.
    /// Own scene and package, so the 2.4 apk on the headset stays exactly as it was.
    /// </summary>
    [MenuItem("Tools/Aircraft/V25 Build test2.5 APK (demo10 screw handling)")]
    public static void BuildFull25() =>
        BuildLessonTo(ScenePath25, ApkPath25, PackageId25, ProductName25, VersionName25, VersionCode25,
            0.70f * 1.5f, 0.85f, -0.15f);

    /// <summary>
    /// 2.6: 2.5 plus the wooden parts tray on the right - silhouettes snap parts from 3 cm, and the
    /// screws fly to their own slot as soon as they are 2 cm out.
    /// </summary>
    [MenuItem("Tools/Aircraft/V32 Build test3.2 APK (Y-20 overview, smooth)")]
    public static void BuildFull32()
    {
        withPartsBoard = true;
        BuildLessonTo(ScenePath26, ApkPath26, PackageId26, ProductName26, VersionName26, VersionCode26,
            0.70f * 1.5f, 0.85f, -0.15f);
    }

    /// <summary>
    /// 4.5: exactly the 4.4 build plus the demo's whole-airframe look-around (grab to turn with
    /// inertia, sticks to yaw/pitch/scale, primary button to reset), and nothing else - no device
    /// lock anywhere in the project any more.
    ///
    /// Kept on 4.4's package id on purpose: 4.4 is the build the headsets already run, so this
    /// installs straight over it (code 50 > 49) instead of arriving as a third, unproven entry.
    /// </summary>
    [MenuItem("Tools/Aircraft/V45 Build test4.5 APK (4.4 + overview look-around, no lock)")]
    public static void BuildFull45()
    {
        withLookAround = true;
        withPartsBoard = true;
        try
        {
            BuildLessonTo(ScenePath26, "Builds/test4.5.apk", PackageId26, "4.5", "4.5", 50,
                0.70f * 1.5f, 0.85f, -0.15f);
        }
        finally
        {
            withLookAround = false;
        }
    }

    /// <summary>
    /// demo: 4.4 with the whole-airframe look-around (grab to turn with inertia, sticks to yaw,
    /// pitch and scale, primary button to reset). Separate scene, package and apk so the 4.x line
    /// on the headset is left alone.
    /// </summary>
    [MenuItem("Tools/Aircraft/Demo Build demo APK (overview look-around)")]
    public static void BuildDemo()
    {
        withLookAround = true;
        withPartsBoard = true;
        try
        {
            BuildLessonTo(ScenePathDemo, ApkPathDemo, PackageIdDemo, ProductNameDemo,
                VersionNameDemo, VersionCodeDemo, 0.70f * 1.5f, 0.85f, -0.15f);
        }
        finally
        {
            withLookAround = false;
        }
    }

    /// <summary>Kept so older command lines that still call BuildFull26/BuildFull31 build the current version.</summary>
    public static void BuildFull26() => BuildFull32();

    public static void BuildFull31() => BuildFull32();

    static void BuildLessonTo(string scene, string apk, string package, string product,
        string version, int code, float lengthMeters, float distanceMeters, float heightOffsetMeters)
    {
        try
        {
            SkipLesson = false;
            skipScrews = false;
            skipCourse = false;

            sceneOut = scene;
            inspectLengthMeters = lengthMeters;
            // Pushed out from 0.65 m: at 1.05 m long the engine would otherwise sit closer to the
            // face than before, which trades one "can't reach the screws" for another.
            inspectDistanceMeters = distanceMeters;
            inspectHeightOffsetMeters = heightOffsetMeters;

            SetupFromCommandLine();
            BuildTo(apk, package, product, version, code, scene);
        }
        finally
        {
            sceneOut = ScenePath;
            inspectLengthMeters = 0.70f;
            inspectDistanceMeters = 0.65f;
            inspectHeightOffsetMeters = -0.10f;
            SkipLesson = false;
            skipScrews = false;
            skipCourse = false;
            withPartsBoard = false;
        }
    }

    static void RunStage(bool noLesson, bool noScrews, bool noCourse,
        string apk, string packageId, string product, string versionName, int versionCode,
        bool development = false)
    {
        try
        {
            SkipLesson = noLesson;
            skipScrews = noScrews;
            skipCourse = noCourse;
            SetupFromCommandLine();
            BuildTo(apk, packageId, product, versionName, versionCode, ScenePath, development);
            Debug.Log($"[V21] ====== STAGE apk={apk} lesson={(noLesson ? "off" : "on")} " +
                      $"screws={(noScrews ? "off" : "on")} course={(noCourse ? "off" : "on")} ======");
        }
        finally
        {
            // The switches are static: leaving them set would silently strip the next normal build.
            SkipLesson = false;
            skipScrews = false;
            skipCourse = false;
        }
    }

    static void BuildTo(string apkPath, string packageId, string product, string versionName,
        int versionCode, string scenePath, bool development = false)
    {
        EnsureAndroidPicoLoader();

        int code = PlayerSettings.Android.bundleVersionCode;
        string version = PlayerSettings.bundleVersion;
        var namedTarget = NamedBuildTarget.Android;
        string id = PlayerSettings.GetApplicationIdentifier(namedTarget);
        string productBefore = PlayerSettings.productName;

        string fullApk = Path.GetFullPath(apkPath);
        string dir = Path.GetDirectoryName(fullApk);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

        BuildReport report;
        try
        {
            PlayerSettings.Android.bundleVersionCode = versionCode;
            PlayerSettings.bundleVersion = versionName;
            PlayerSettings.SetApplicationIdentifier(namedTarget, packageId);
            PlayerSettings.productName = product;

            // Engine code stripping has to stay off. With it on, any build of the 2.1 scene dies
            // with SIGTRAP on Unity's Loading.Preload thread at the end of the first scene load;
            // with it off the same scene runs. Not restored afterwards on purpose - a build started
            // from the Build Settings window has to inherit the same setting.
            PlayerSettings.stripEngineCode = false;

            // The scene was written by this run a moment ago. Push every pending asset write to disk
            // and let the database finish importing before the player is packed: packing a scene
            // whose assets are still queued produces a level0 the player reads as corrupted, which
            // crashes in Loading.Preload roughly half a second into the first scene load.
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.ImportAsset(scenePath, ImportAssetOptions.ForceUpdate);

            // 4.1 shipped a level0 the player rejected with "Position out of bounds!" even with the
            // steps above, so the build now drops the in-memory scene and reads it back from disk.
            // Whatever only existed in memory as an object reference turns into a plain missing
            // reference here - loud in the log, harmless in the package - instead of a serialize
            // offset the player cannot parse.
            var active = EditorSceneManager.GetActiveScene();
            if (active.IsValid() && active.path == scenePath)
            {
                if (active.isDirty) EditorSceneManager.SaveScene(active);
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            }
            AuditNonPersistentReferences(scenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(scenePath, ImportAssetOptions.ForceSynchronousImport);

            Debug.Log($"[V21] ====== APK BUILD START: {fullApk} (v{versionName} / {versionCode}" +
                      $"{(development ? ", development" : "")}, engine stripping off) ======");
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = fullApk,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = development ? BuildOptions.Development : BuildOptions.None,
            });
        }
        finally
        {
            PlayerSettings.Android.bundleVersionCode = code;
            PlayerSettings.bundleVersion = version;
            PlayerSettings.SetApplicationIdentifier(namedTarget, id);
            PlayerSettings.productName = productBefore;
            AssetDatabase.SaveAssets();
        }

        Debug.Log($"[V21] ====== APK {report.summary.result}: {fullApk} " +
                  $"({report.summary.totalErrors} error(s), {report.summary.totalTime.TotalSeconds:F0} s) ======");
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new System.InvalidOperationException("[V21] build failed: " + report.summary.result);
    }

    /// <summary>
    /// Walks what the player is about to pack and names every object reference that is still only
    /// in memory. That is the state the 4.1 package died in, so the log has to say it out loud
    /// instead of leaving a serialized offset for the player to trip over.
    /// </summary>
    static void AuditNonPersistentReferences(string scenePath)
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (!scene.IsValid()) return;

        int loose = 0;
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root == null) continue;
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null) continue;
                var serialized = new SerializedObject(component);
                var property = serialized.GetIterator();
                while (property.NextVisible(true))
                {
                    if (property.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var value = property.objectReferenceValue;
                    if (value == null) continue;
                    if (value is GameObject || value is Component) continue;
                    if (EditorUtility.IsPersistent(value)) continue;
                    loose++;
                    Debug.LogWarning("[V21] only in memory: " + component.GetType().Name + "." +
                                     property.propertyPath + " -> " + value.name +
                                     " (" + value.GetType().Name + ")");
                }
            }
        }

        Debug.Log(loose == 0
            ? "[V21] scene references all resolve to assets on disk"
            : "[V21] " + loose + " reference(s) in " + scenePath + " were never written to disk");
    }

    static void EnsureAndroidPicoLoader()
    {
        var guids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
        if (guids.Length == 0) return;
        var perBuild = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(
            AssetDatabase.GUIDToAssetPath(guids[0]));
        if (perBuild == null) return;
        if (!perBuild.HasSettingsForBuildTarget(BuildTargetGroup.Android))
            perBuild.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
        var settings = perBuild.SettingsForBuildTarget(BuildTargetGroup.Android);
        if (settings == null) return;
        if (settings.Manager == null)
            perBuild.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
        var loader = AssetDatabase.LoadAssetAtPath<XRLoader>("Assets/XR/Loaders/PXR_Loader.asset");
        if (loader != null) settings.Manager.TryAddLoader(loader);
        settings.Manager.automaticLoading = true;
        settings.Manager.automaticRunning = true;
        EditorUtility.SetDirty(perBuild);
        AssetDatabase.SaveAssets();
    }
}
