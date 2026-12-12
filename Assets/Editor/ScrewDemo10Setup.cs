using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.XR.Management;

/// <summary>
/// demo10: nothing but the close-up engine and four screws, to work out the screw turning on its own.
///
/// The scene is built from scratch instead of from 1.3: an XR rig, the flat-blade driver already in
/// the right hand, the engine parked in front of the head at start, and the four screws carrying
/// <see cref="ScrewSpinTest"/> - turn about local Z, creep out along local Z, reset with the left
/// primary button. No course, no gates, no clamps.
/// </summary>
public static class ScrewDemo10Setup
{
    const string Dir = "Assets/Models/EngineV21";
    const string Fbx = Dir + "/engine_v21.fbx";
    const string ScenePath = "Assets/Scenes/Demo10.unity";

    const string OriginPrefabPath = "Assets/XRI/StarterAssets/Prefabs/XR Origin (XR Rig).prefab";
    const string PicoLeftModelPath = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U L.prefab";
    const string PicoRightModelPath = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U R.prefab";
    const string ToolboxFbx = "Assets/Models/Toolbox/toolbox.fbx";
    const string DriverMesh = "Mesh_0.001";        // first row of the drawer: the flat-blade driver
    const string DriverLabel = "一字解刀";
    const string ToolSocketName = "ToolSocket";

    const string ApkPath = "Builds/demo10.apk";
    const string PackageId = "com.defaultcompany.enginedemo.aircraftparts.demo10";
    const string ProductName = "demo10";
    const string VersionName = "10e";
    const int VersionCode = 24;

    static readonly string[] ScrewNames =
    {
        "Screw_A_Outer", "Screw_A_Inner", "Screw_B_Outer", "Screw_B_Inner",
    };

    [MenuItem("Tools/Aircraft/Demo10 Setup Scene (screw spin only)")]
    public static void BuildScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var origin = InstantiatePrefab(OriginPrefabPath, null);
        if (origin == null) throw new System.InvalidOperationException("[Demo10] XR Origin prefab missing");

        // Same trap the earlier scenes fell into: the StarterAssets rig ships with a full
        // locomotion stack, and its GravityProvider free-falls the whole XR Origin at up to
        // 90 m/s when there is no floor collider under it (this scene has none). The head pose
        // stays right relative to Camera Offset, so it reads as "the room is flying upwards".
        DisableLocomotion(origin);

        AttachModel(FindChild(origin.transform, "Left Controller"), PicoLeftModelPath);
        AttachModel(FindChild(origin.transform, "Right Controller"), PicoRightModelPath);

        var lightObject = new GameObject("Directional Light");
        var light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 2.2f;
        lightObject.transform.rotation = Quaternion.Euler(45f, -35f, 0f);

        CreateFloor();

        var rack = BuildToolRack(origin.transform);

        var engine = InstantiatePrefab(Fbx, null);
        if (engine == null) throw new System.InvalidOperationException("[Demo10] engine model missing: " + Fbx);
        engine.name = "EngineV21Demo";
        var place = engine.AddComponent<DemoPlaceInFront>();

        // The screws themselves: contact, then "hold the trigger and twist the wrist" lifts the
        // head straight up. Nothing is rotated and nothing travels along the thread axis.
        int wired = 0;
        foreach (var screwName in ScrewNames)
        {
            var screw = FindChild(engine.transform, screwName);
            if (screw == null)
            {
                Debug.LogWarning("[Demo10] screw not found: " + screwName);
                continue;
            }

            var spin = screw.gameObject.AddComponent<ScrewSpinTest>();
            spin.rack = rack;
            spin.localAxis = Vector3.forward;      // the Blender pass puts the thread on local Z

            Vector3 axisWorld = screw.TransformDirection(spin.localAxis).normalized;
            var filter = screw.GetComponent<MeshFilter>();
            if (filter == null) filter = screw.GetComponentInChildren<MeshFilter>(true);
            Vector3 centre = filter != null && filter.sharedMesh != null
                ? filter.transform.TransformPoint(filter.sharedMesh.bounds.center)
                : screw.position;
            wired++;
            Debug.Log($"[Demo10] {screwName}: axis={axisWorld.ToString("F3")} " +
                      $"risePerTurn={spin.riseMetersPerTurn:F3} m centre={centre.ToString("F3")}");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        Debug.Log($"[Demo10] scene ready: {ScenePath} ({wired} screw(s), driver index {(rack != null ? rack.startIndex : -1)})");
    }

    [MenuItem("Tools/Aircraft/Demo10 Build APK")]
    public static void BuildApk()
    {
        EnsureAndroidPicoLoader();

        int codeBefore = PlayerSettings.Android.bundleVersionCode;
        string versionBefore = PlayerSettings.bundleVersion;
        var namedTarget = NamedBuildTarget.Android;
        string idBefore = PlayerSettings.GetApplicationIdentifier(namedTarget);
        string productBefore = PlayerSettings.productName;

        string fullApk = Path.GetFullPath(ApkPath);
        string dir = Path.GetDirectoryName(fullApk);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

        BuildReport report;
        try
        {
            PlayerSettings.Android.bundleVersionCode = VersionCode;
            PlayerSettings.bundleVersion = VersionName;
            PlayerSettings.SetApplicationIdentifier(namedTarget, PackageId);
            PlayerSettings.productName = ProductName;
            // Same reason as the lesson builds: with engine code stripping on, the player asserts in
            // Unity's preload thread while this model is being loaded.
            PlayerSettings.stripEngineCode = false;

            Debug.Log($"[Demo10] APK BUILD START: {fullApk}");
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = fullApk,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
            });
        }
        finally
        {
            PlayerSettings.Android.bundleVersionCode = codeBefore;
            PlayerSettings.bundleVersion = versionBefore;
            PlayerSettings.SetApplicationIdentifier(namedTarget, idBefore);
            PlayerSettings.productName = productBefore;
            AssetDatabase.SaveAssets();
        }

        Debug.Log($"[Demo10] ====== APK {report.summary.result}: {fullApk} " +
                  $"({report.summary.totalErrors} error(s)) ======");
        if (report.summary.result != BuildResult.Succeeded)
            throw new System.InvalidOperationException("[Demo10] build failed: " + report.summary.result);
    }

    [MenuItem("Tools/Aircraft/Demo10 Setup + Build APK")]
    public static void BuildAll()
    {
        BuildScene();
        BuildApk();
    }

    /// <summary>The driver is already in the right hand at start, so the test is grab-and-twist only.</summary>
    static ToolRack BuildToolRack(Transform origin)
    {
        var rightHand = FindChild(origin, "Right Controller");
        if (rightHand == null)
        {
            Debug.LogWarning("[Demo10] no right controller - the driver will be missing");
            return null;
        }

        var socket = FindChild(rightHand, ToolSocketName);
        if (socket == null)
        {
            var go = new GameObject(ToolSocketName);
            socket = go.transform;
            socket.SetParent(rightHand, false);
            socket.localPosition = new Vector3(0f, -0.02f, 0.05f);
            socket.localRotation = Quaternion.identity;
            socket.localScale = Vector3.one;
        }

        var rack = socket.GetComponent<ToolRack>();
        if (rack == null) rack = socket.gameObject.AddComponent<ToolRack>();
        rack.socket = socket;

        var toolbox = InstantiatePrefab(ToolboxFbx, null);
        if (toolbox == null)
        {
            Debug.LogWarning("[Demo10] toolbox model missing: " + ToolboxFbx);
            return rack;
        }
        PrefabUtility.UnpackPrefabInstance(toolbox, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

        var driver = FindChild(toolbox.transform, DriverMesh);
        if (driver == null)
        {
            Debug.LogWarning($"[Demo10] {DriverMesh} not found in {ToolboxFbx}");
            Object.DestroyImmediate(toolbox);
            return rack;
        }

        var wrapper = new GameObject("Tool_1");
        var wrapperTransform = wrapper.transform;
        wrapperTransform.SetParent(socket, false);
        wrapperTransform.localPosition = Vector3.zero;
        wrapperTransform.localRotation = Quaternion.identity;
        wrapperTransform.localScale = Vector3.one;

        driver.SetParent(wrapperTransform, true);   // keep the pose the export gave it
        wrapper.SetActive(false);

        rack.tools = new[] { new ToolRack.Tool { label = DriverLabel, root = wrapperTransform } };
        rack.startIndex = 0;                        // driver in hand from the first frame
        EditorUtility.SetDirty(rack);

        Object.DestroyImmediate(toolbox);
        Debug.Log($"[Demo10] tool rack: 1 tool '{DriverLabel}' from {DriverMesh}, equipped at start");
        return rack;
    }

    /// <summary>
    /// A visual floor at y = 0. Not needed for the interaction, but an empty skybox with a model
    /// floating in it gives the eye nothing to anchor on, and its collider is a last safety net
    /// if anything ever re-enables the rig's gravity.
    /// </summary>
    static void CreateFloor()
    {
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor";
        floor.transform.position = Vector3.zero;
        floor.transform.localScale = new Vector3(4f, 1f, 4f);   // 40 m x 40 m

        const string materialPath = "Assets/Materials/Demo10Floor.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            material = new Material(shader) { name = "Demo10Floor" };
            AssetDatabase.CreateAsset(material, materialPath);
        }
        material.color = new Color(0.13f, 0.14f, 0.16f, 1f);

        var renderer = floor.GetComponent<MeshRenderer>();
        if (renderer != null) renderer.sharedMaterial = material;
    }

    /// <summary>
    /// Switches off the XRI StarterAssets locomotion stack. This demo only needs head tracking,
    /// both hands and grabbing: any component that moves the rig drags the whole play space - and
    /// every placed object with it - away from the user.
    /// </summary>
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
            if (mb == null) continue;
            string typeName = mb.GetType().Name;
            if (System.Array.IndexOf(locomotionTypes, typeName) < 0) continue;
            if (!mb.enabled) continue;
            mb.enabled = false;
            Debug.Log("[Demo10] locomotion disabled: " + typeName + " on " + mb.gameObject.name);
        }
    }

    static void AttachModel(Transform parent, string prefabPath)
    {
        if (parent == null) return;
        var model = InstantiatePrefab(prefabPath, parent);
        if (model == null) return;
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one;
    }

    static GameObject InstantiatePrefab(string path, Transform parent)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) return null;
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        if (parent != null) instance.transform.SetParent(parent, false);
        return instance;
    }

    static Transform FindChild(Transform root, string name)
    {
        if (root == null) return null;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    static Bounds WorldBounds(Transform root)
    {
        bool started = false;
        Bounds bounds = new Bounds();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf == null || mf.sharedMesh == null) continue;
            Bounds mb = mf.sharedMesh.bounds;
            Matrix4x4 m = mf.transform.localToWorldMatrix;
            Vector3 c = mb.center, e = mb.extents;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = c + new Vector3(
                    (i & 1) == 0 ? -e.x : e.x,
                    (i & 2) == 0 ? -e.y : e.y,
                    (i & 4) == 0 ? -e.z : e.z);
                Vector3 p = m.MultiplyPoint3x4(corner);
                if (!started) { bounds = new Bounds(p, Vector3.zero); started = true; }
                else bounds.Encapsulate(p);
            }
        }
        return bounds;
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
