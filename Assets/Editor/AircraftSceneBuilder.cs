using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// One-click scene builder for the 完成体 (whole aircraft) demo on PICO 4 Ultra, MR.
///
/// Source: D:\BaiduNetdiskDownload\工具箱＋完成体\完成体.blend - 6,723,522 triangles in 31 parts,
/// of which two parts alone (a 17 cm item at 4.0 M and an 8 mm one at 1.68 M) held 85% of the
/// geometry. Trimmed to 182,488 triangles, textures capped by part size (2048 for the 71 cm
/// fuselage, 512 for everything under 15 cm), and the one negatively-scaled part had its winding
/// restored so it does not render inside-out.
///
/// Menu: Tools / Aircraft / One-Click Build Scene
/// </summary>
public static class AircraftSceneBuilder
{
    const string Dir            = "Assets/Models/Aircraft";
    const string FbxPath        = Dir + "/aircraft.fbx";
    const string ScenePath      = "Assets/Scenes/AircraftDemo.unity";
    const string OriginPrefabPath = "Assets/XRI/StarterAssets/Prefabs/XR Origin (XR Rig).prefab";
    const string PicoLeftModelPath  = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U L.prefab";
    const string PicoRightModelPath = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U R.prefab";

    const int ExpectedParts = 31;

    // The source spans roughly 0.7 m; normalizing to 1.6 m gives the fuselage and the engine
    // nacelle enough on-screen size to be worth looking at from 1.6 m away.
    const float TargetLengthMeters = 1.6f;
    const float SpawnDistanceMeters = 1.6f;

    [MenuItem("Tools/Aircraft/One-Click Build Scene")]
    public static void BuildScene()
    {
        Debug.Log("[AircraftSceneBuilder] ====== SCENE BUILD START ======");

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach (var file in Directory.GetFiles(Dir))
        {
            if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
            AssetDatabase.ImportAsset(file.Replace('\\', '/'),
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }
        AssetDatabase.SaveAssets();

        // Texture settings + metallic-smoothness wiring (re-imports the FBX, so it has to happen
        // before the model is loaded below).
        ModelSetup.Apply(Dir, FbxPath);

        var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (modelAsset == null)
            throw new InvalidOperationException("[AircraftSceneBuilder] model not found: " + FbxPath);

        int parts = 0;
        long tris = 0;
        var report = new StringBuilder();
        foreach (Transform t in modelAsset.transform)
        {
            var mr = t.GetComponentInChildren<MeshRenderer>(true);
            if (mr == null) continue;
            parts++;
            var mf = mr.GetComponent<MeshFilter>();
            long pt = (mf != null && mf.sharedMesh != null) ? mf.sharedMesh.triangles.Length / 3L : 0;
            tris += pt;

            var mat = mr.sharedMaterial;
            string tex = "(none)";
            if (mat != null && mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != null)
                tex = mat.GetTexture("_BaseMap").name;
            report.AppendLine($"[AircraftSceneBuilder] part {t.name} tris={pt} " +
                              $"bounds={mr.bounds.size} mat={(mat != null ? mat.name : "(null)")} base={tex}");
        }
        Debug.Log($"[AircraftSceneBuilder] model imported: {parts} parts, {tris} triangles\n{report}");
        if (parts != ExpectedParts)
            throw new InvalidOperationException(
                $"[AircraftSceneBuilder] expected {ExpectedParts} mesh parts, found {parts} - refusing to build.");

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        scene.name = "AircraftDemo";

        var originPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(OriginPrefabPath);
        if (originPrefab == null)
            throw new InvalidOperationException("[AircraftSceneBuilder] XR Origin prefab missing");
        var origin = (GameObject)PrefabUtility.InstantiatePrefab(originPrefab);
        origin.name = "XR Origin (XR Rig)";

        DisableLocomotion(origin);

        var cam = origin.GetComponentInChildren<Camera>(true);
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        }
        if (origin.GetComponent<PXR_CameraEffectBlock>() == null)
            origin.AddComponent<PXR_CameraEffectBlock>();

        DisableHdr();

        AttachModel(FindChild(origin.transform, "Left Controller"), PicoLeftModelPath);
        AttachModel(FindChild(origin.transform, "Right Controller"), PicoRightModelPath);

        CreateLight();
        SpawnModel();
        EnsureAndroidPicoLoader();

        if (!Directory.Exists("Assets/Scenes")) AssetDatabase.CreateFolder("Assets", "Scenes");
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

        Debug.Log("[AircraftSceneBuilder] ====== SCENE READY: " + ScenePath + " ======");
    }

    static void SpawnModel()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely,
                                           InteractionMode.AutomatedAction);
        root.name = "Aircraft";
        root.transform.position = new Vector3(0f, 1.1f, -1.6f);
        root.transform.rotation = Quaternion.identity;

        Bounds b = LocalBoundsOf(root);
        var col = root.AddComponent<BoxCollider>();
        col.center = b.center;
        col.size = b.size;

        var rb = root.AddComponent<Rigidbody>();
        rb.mass = 3.0f;
        rb.useGravity = false;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.constraints = RigidbodyConstraints.FreezeRotation;

        var grab = root.AddComponent<XRGrabInteractable>();
        grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
        grab.trackPosition = false;
        grab.trackRotation = false;
        grab.trackScale = false;
        grab.attachEaseInTime = 0f;
        grab.throwOnDetach = false;

        var spawn = root.AddComponent<EngineSpawnInFront>();
        spawn.targetLengthMeters = TargetLengthMeters;
        spawn.distanceMeters = SpawnDistanceMeters;
        spawn.heightOffsetMeters = -0.15f;

        // EngineSpawnInFront freezes the head pose it sees at start-up; launched with the headset
        // on a desk, that leaves the model behind the user. This fixes that once, and only if the
        // model was never drawn at all.
        var fallback = root.AddComponent<SpawnFallback>();
        fallback.replaceDistance = SpawnDistanceMeters;

        Debug.Log($"[AircraftSceneBuilder] grab collider center={b.center} size={b.size}; " +
                  $"spawn {SpawnDistanceMeters} m away, normalized to {TargetLengthMeters} m");
    }

    static void AttachModel(Transform parent, string prefabPath)
    {
        if (parent == null) { Debug.LogWarning("[AircraftSceneBuilder] missing controller transform"); return; }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) { Debug.LogWarning("[AircraftSceneBuilder] controller model missing: " + prefabPath); return; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
    }

    static void DisableLocomotion(GameObject origin)
    {
        string[] locomotionTypes =
        {
            "DynamicMoveProvider", "GravityProvider", "JumpProvider",
            "ContinuousMoveProvider", "ActionBasedContinuousMoveProvider",
            "ContinuousTurnProvider", "SnapTurnProvider", "ActionBasedSnapTurnProvider",
            "TeleportationProvider", "ClimbProvider",
            "GrabMoveProvider", "TwoHandedGrabMoveProvider",
            "ClimbTeleportInteractor", "ClimbTeleportDestinationIndicator",
        };
        foreach (var mb in origin.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb == null || !mb.enabled) continue;
            if (Array.IndexOf(locomotionTypes, mb.GetType().Name) < 0) continue;
            mb.enabled = false;
        }
    }

    static Transform FindChild(Transform root, string name)
    {
        if (root == null) return null;
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    static void CreateLight()
    {
        var go = new GameObject("Directional Light");
        var light = go.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.2f;
        light.color = new Color(1f, 0.96f, 0.9f);
        go.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
    }

    static void DisableHdr()
    {
        var handled = new HashSet<UniversalRenderPipelineAsset>();
        void Off(UniversalRenderPipelineAsset a, string label)
        {
            if (a == null || !handled.Add(a)) return;
            if (a.supportsHDR)
            {
                a.supportsHDR = false;
                EditorUtility.SetDirty(a);
                Debug.Log("[AircraftSceneBuilder] HDR disabled on " + label);
            }
        }
        Off(QualitySettings.renderPipeline as UniversalRenderPipelineAsset, "quality level");
        Off(GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset, "graphics default");
        foreach (var guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset", new[] { "Assets/Settings" }))
            Off(AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid)),
                AssetDatabase.GUIDToAssetPath(guid));
        AssetDatabase.SaveAssets();
    }

    static Bounds LocalBoundsOf(GameObject root)
    {
        bool started = false;
        Bounds acc = new Bounds();
        foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            Bounds mb = mf.sharedMesh.bounds;
            Matrix4x4 toRoot = root.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
            Vector3 c = mb.center, e = mb.extents;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = c + new Vector3(
                    (i & 1) == 0 ? -e.x : e.x,
                    (i & 2) == 0 ? -e.y : e.y,
                    (i & 4) == 0 ? -e.z : e.z);
                Vector3 p = toRoot.MultiplyPoint3x4(corner);
                if (!started) { acc = new Bounds(p, Vector3.zero); started = true; }
                else acc.Encapsulate(p);
            }
        }
        return acc;
    }

    static void EnsureAndroidPicoLoader()
    {
        var guids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
        if (guids.Length == 0) { Debug.LogWarning("[AircraftSceneBuilder] no XR general settings"); return; }
        var perBuild = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(
            AssetDatabase.GUIDToAssetPath(guids[0]));
        if (perBuild == null) return;
        if (!perBuild.HasSettingsForBuildTarget(BuildTargetGroup.Android))
            perBuild.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
        var settings = perBuild.SettingsForBuildTarget(BuildTargetGroup.Android);
        if (settings == null) return;
        if (settings.Manager == null)
            perBuild.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
        var loader = AssetDatabase.LoadAssetAtPath<UnityEngine.XR.Management.XRLoader>(
            "Assets/XR/Loaders/PXR_Loader.asset");
        if (loader != null && !settings.Manager.TryAddLoader(loader))
            Debug.Log("[AircraftSceneBuilder] PICO loader already present.");
        EditorUtility.SetDirty(perBuild);
        AssetDatabase.SaveAssets();
    }
}
