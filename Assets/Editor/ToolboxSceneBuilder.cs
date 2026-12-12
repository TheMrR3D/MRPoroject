using System;
using System.Collections.Generic;
using System.IO;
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
/// One-click scene builder for the 工具箱 demo (PICO 4 Ultra, MR), modelled on
/// <see cref="EngineSceneBuilder"/> so the two demos behave the same way in the headset.
///
/// The model comes from Assets/Models/Toolbox/toolbox.fbx: the Blender source pruned to 152,996
/// triangles (from 1,766,741) with every texture capped by the on-screen size of the part that
/// uses it (2048 for the 1.9 m case, 1024 for the tools, which are 19-35 cm).
///
/// Menu: Tools / Toolbox / One-Click Build Scene
/// </summary>
public static class ToolboxSceneBuilder
{
    const string FbxPath        = ToolboxCheck.FbxPath;
    const string ScenePath      = "Assets/Scenes/ToolboxDemo.unity";
    const string OriginPrefabPath = "Assets/XRI/StarterAssets/Prefabs/XR Origin (XR Rig).prefab";
    const string PicoLeftModelPath  = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U L.prefab";
    const string PicoRightModelPath = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U R.prefab";

    // The case is 1.90 m wide in the source, which is wider than a person can comfortably take in
    // at arm's length, so it is normalized like the engine is. 1.2 m keeps the whole case in view
    // at 1.4 m with the tools still readable.
    const float TargetLengthMeters = 1.2f;
    const float SpawnDistanceMeters = 1.4f;

    [MenuItem("Tools/Toolbox/One-Click Build Scene")]
    public static void BuildScene()
    {
        Debug.Log("[ToolboxSceneBuilder] ====== SCENE BUILD START ======");

        // A freshly copied FBX imports lazily; instantiating it before the import finishes
        // serializes the scene against a half-written import ("level0 is corrupted" on device).
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach (var file in Directory.GetFiles(ToolboxCheck.Dir))
        {
            if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
            AssetDatabase.ImportAsset(file.Replace('\\', '/'),
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }
        AssetDatabase.SaveAssets();

        // Texture settings + metallic-smoothness wiring. Must run after the import above and
        // before anything reads the materials, because extracting materials re-imports the FBX.
        ModelSetup.Apply(ToolboxCheck.Dir, FbxPath);

        var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (modelAsset == null)
            throw new InvalidOperationException("[ToolboxSceneBuilder] model not found: " + FbxPath);

        int parts = 0;
        long tris = 0;
        foreach (Transform t in modelAsset.transform)
        {
            var mr = t.GetComponentInChildren<MeshRenderer>(true);
            if (mr == null) continue;
            parts++;
            var mf = mr.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) tris += mf.sharedMesh.triangles.Length / 3L;
        }
        Debug.Log($"[ToolboxSceneBuilder] model imported: {parts} parts, {tris} triangles");
        if (parts != 8)
            throw new InvalidOperationException(
                $"[ToolboxSceneBuilder] expected 8 mesh parts, found {parts} - refusing to build.");

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        scene.name = "ToolboxDemo";

        var originPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(OriginPrefabPath);
        if (originPrefab == null)
            throw new InvalidOperationException("[ToolboxSceneBuilder] XR Origin prefab missing");
        var origin = (GameObject)PrefabUtility.InstantiatePrefab(originPrefab);
        origin.name = "XR Origin (XR Rig)";

        // Stationary MR showcase: locomotion would walk the rig (and the model with it).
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

        Debug.Log("[ToolboxSceneBuilder] ====== SCENE READY: " + ScenePath + " ======");
    }

    static void SpawnModel()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely,
                                           InteractionMode.AutomatedAction);
        root.name = "Toolbox";
        root.transform.position = new Vector3(0f, 1.0f, -1.4f);
        root.transform.rotation = Quaternion.identity;

        // One collider + one rigidbody on the root: the case and its tools are a single object,
        // so the trigger drags the whole thing rather than one loose tool.
        Bounds b = LocalBoundsOf(root);
        var col = root.AddComponent<BoxCollider>();
        col.center = b.center;
        col.size = b.size;

        var rb = root.AddComponent<Rigidbody>();
        rb.mass = 2.0f;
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
        spawn.heightOffsetMeters = -0.2f;

        // EngineSpawnInFront freezes the head pose it sees at start-up. Launched with the headset
        // on a desk that pose is the desk's, so the case can end up behind the user - this puts it
        // back in front, once, and only if it was never drawn at all.
        var fallback = root.AddComponent<SpawnFallback>();
        fallback.replaceDistance = SpawnDistanceMeters;

        Debug.Log($"[ToolboxSceneBuilder] grab collider center={b.center} size={b.size}; " +
                  $"spawn {SpawnDistanceMeters} m away, normalized to {TargetLengthMeters} m");
    }

    static void AttachModel(Transform parent, string prefabPath)
    {
        if (parent == null) { Debug.LogWarning("[ToolboxSceneBuilder] missing controller transform"); return; }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) { Debug.LogWarning("[ToolboxSceneBuilder] controller model missing: " + prefabPath); return; }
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
            Debug.Log("[ToolboxSceneBuilder] locomotion disabled: " + mb.GetType().Name);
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
                Debug.Log("[ToolboxSceneBuilder] HDR disabled on " + label);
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
        if (guids.Length == 0) { Debug.LogWarning("[ToolboxSceneBuilder] no XR general settings"); return; }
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
            Debug.Log("[ToolboxSceneBuilder] PICO loader already present.");
        EditorUtility.SetDirty(perBuild);
        AssetDatabase.SaveAssets();
    }
}
