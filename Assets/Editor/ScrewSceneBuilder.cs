using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

using UnityEngine.XR.Management;

/// <summary>
/// One-click scene builder: Screw & Nut grab demo for PICO 4 Ultra (XR Interaction Toolkit).
/// Menu: Tools / ScrewNut Grab Scene / One-Click Build
/// </summary>
public static class ScrewSceneBuilder
{
    // Chinese path segments encoded as \uXXXX so this file stays pure ASCII (avoids encoding issues).
    // 螺丝 = \u87BA\u4E1D | 螺钉 = \u87BA\u9489 | 螺母 = \u87BA\u6BCD
    static readonly string ModelsRoot = "Assets/Models/" + "\u87BA\u4E1D";
    static readonly string ScrewObjPath = ModelsRoot + "/" + "\u87BA\u9489" + ".obj";
    static readonly string NutObjPath = ModelsRoot + "/" + "\u87BA\u6BCD" + ".obj";

    const string OriginPrefabPath = "Assets/XRI/StarterAssets/Prefabs/XR Origin (XR Rig).prefab";
    const string PicoLeftModelPath = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U L.prefab";
    const string PicoRightModelPath = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U R.prefab";
    const string ScenePath = "Assets/Scenes/ScrewDemo.unity";
    const string MatDir = "Assets/Materials";

    [MenuItem("Tools/" + "ScrewNutGrabDemo/One-Click Build Scene")]
    public static void BuildScrewScene()
    {
        if (!Application.isBatchMode && !EditorUtility.DisplayDialog("Setup Screw Demo",
            "Create the Screw & Nut grab scene ready for PICO 4 Ultra?\n\n" +
            "It will: create XR Origin (XR Rig), attach PICO 4U controller models,\n" +
            "place the screw & nut models on a table, configure grab physics,\n" +
            "and make sure the Android XR PICO loader is enabled.",
            "Build", "Cancel"))
            return;

        // 1. new empty scene
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        scene.name = "ScrewDemo";

        // 2. XR Origin
        var originPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(OriginPrefabPath);
        if (originPrefab == null)
        {
            EditorUtility.DisplayDialog("Error", "XR Origin prefab not found:\n" + OriginPrefabPath, "OK");
            return;
        }
        var origin = (GameObject)PrefabUtility.InstantiatePrefab(originPrefab);
        origin.name = "XR Origin (XR Rig)";

        // 3. attach PICO 4 Ultra controller models
        AttachModel(FindChild(origin.transform, "Left Controller"), PicoLeftModelPath);
        AttachModel(FindChild(origin.transform, "Right Controller"), PicoRightModelPath);

        // 4. environment
        CreateLight();
        CreateFloor();
        CreateTable();

        // 5. grab objects (scale: OBJ is modeled in mm -> *0.001 = meters)
        CreateGrabObject(ScrewObjPath, "Screw(" + "\u87BA\u9489" + ")", new Vector3(0f, 1.02f, -0.4f), new Color(0.72f, 0.74f, 0.78f));
        CreateGrabObject(NutObjPath, "Nut(" + "\u87BA\u6BCD" + ")", new Vector3(0.2f, 1.08f, -0.4f), new Color(0.85f, 0.63f, 0.12f));

        // 6. make sure Android build uses the PICO loader
        EnsureAndroidPicoLoader();

        // 7. save scene + add to build settings
        if (!Directory.Exists("Assets/Scenes"))
            AssetDatabase.CreateFolder("Assets", "Scenes");
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

        if (!Application.isBatchMode)
        {
            EditorUtility.DisplayDialog("Done",
                "Scene '" + ScenePath + "' created and configured.\n\n" +
                "Next steps:\n" +
                "1. Switch Build Settings to Android and pick PICO in the build dialog.\n" +
                "2. Build & Run on PICO 4 Ultra.\n" +
                "3. In headset: point a controller ray at an object and press the trigger to grab it.",
                "OK");
        }
        else
        {
            Debug.Log("[ScrewSceneBuilder] Batch mode: scene ready at " + ScenePath);
        }
        Debug.Log("[ScrewSceneBuilder] Scene ready: " + ScenePath);
    }

    static void AttachModel(Transform parent, string prefabPath)
    {
        if (parent == null)
        {
            Debug.LogWarning("[ScrewSceneBuilder] Controller transform not found for " + prefabPath);
            return;
        }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null)
        {
            Debug.LogWarning("[ScrewSceneBuilder] Controller model prefab not found: " + prefabPath);
            return;
        }
        var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        model.transform.localScale = Vector3.one;
    }

    static Transform FindChild(Transform root, string name)
    {
        if (root == null) return null;
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    static void CreateGrabObject(string objPath, string objName, Vector3 position, Color color)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(objPath);
        if (prefab == null)
        {
            Debug.LogWarning("[ScrewSceneBuilder] Model not found: " + objPath);
            return;
        }

        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.name = objName;
        go.transform.position = position;
        go.transform.localScale = Vector3.one * 0.001f;

        // material (metal look)
        var mat = CreateMat(objName + "Mat", color, 0.85f, 0.55f);
        foreach (var mr in go.GetComponentsInChildren<MeshRenderer>(true))
            mr.sharedMaterial = mat;

        // collision: simple box approximating the mesh (the OBJ meshes have huge poly counts,
        // MeshCollider would be far too expensive on mobile)
        var bounds = GetWorldBounds(go);
        var col = go.AddComponent<BoxCollider>();
        col.center = go.transform.InverseTransformPoint(bounds.center);
        col.size = go.transform.InverseTransformVector(bounds.size);

        var rb = go.AddComponent<Rigidbody>();
        rb.mass = 0.5f;
        rb.useGravity = true;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.interpolation = RigidbodyInterpolation.Interpolate;

        var grab = go.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>();
        grab.movementType = UnityEngine.XR.Interaction.Toolkit.Interactables.XRBaseInteractable.MovementType.VelocityTracking;
        grab.trackPosition = true;
        grab.trackRotation = true;
        grab.throwOnDetach = false;
        grab.attachEaseInTime = 0.06f;
    }

    static Bounds GetWorldBounds(GameObject go)
    {
        var renderers = go.GetComponentsInChildren<MeshRenderer>(true);
        if (renderers.Length == 0) return new Bounds(go.transform.position, Vector3.one);
        var b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            b.Encapsulate(renderers[i].bounds);
        return b;
    }

    static Material CreateMat(string name, Color color, float metallic, float smoothness)
    {
        bool urp = GraphicsSettings.currentRenderPipeline != null;
        string shaderName = urp ? "Universal Render Pipeline/Lit" : "Standard";
        var shader = Shader.Find(shaderName);
        if (shader == null) shader = Shader.Find("Standard");

        var mat = new Material(shader) { name = name };
        mat.color = color;
        if (urp)
        {
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
        }
        else
        {
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", smoothness);
        }

        if (!Directory.Exists(MatDir))
            AssetDatabase.CreateFolder("Assets", "Materials");
        AssetDatabase.CreateAsset(mat, MatDir + "/" + name + ".mat");
        return mat;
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

    static void CreateFloor()
    {
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor";
        floor.transform.localScale = Vector3.one * 6f;
        var mat = CreateMat("FloorMat", new Color(0.45f, 0.47f, 0.5f), 0f, 0.35f);
        floor.GetComponent<Renderer>().sharedMaterial = mat;
    }

    static void CreateTable()
    {
        var table = GameObject.CreatePrimitive(PrimitiveType.Cube);
        table.name = "Table";
        table.transform.localScale = new Vector3(1.2f, 0.06f, 0.8f);
        table.transform.position = new Vector3(0f, 0.9f, -0.4f);
        var mat = CreateMat("TableMat", new Color(0.55f, 0.42f, 0.3f), 0.05f, 0.35f);
        table.GetComponent<Renderer>().sharedMaterial = mat;
    }

    static void EnsureAndroidPicoLoader()
    {
        var guids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
        if (guids.Length == 0)
        {
            Debug.LogWarning("[ScrewSceneBuilder] XRGeneralSettingsPerBuildTarget not found. Enable PICO loader manually: Edit > Project Settings > XR Plug-in Management > Android.");
            return;
        }
        var perBuild = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(AssetDatabase.GUIDToAssetPath(guids[0]));
        if (perBuild == null) return;

        if (!perBuild.HasSettingsForBuildTarget(BuildTargetGroup.Android))
            perBuild.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
        var settings = perBuild.SettingsForBuildTarget(BuildTargetGroup.Android);
        if (settings == null)
        {
            Debug.LogWarning("[ScrewSceneBuilder] Failed to create Android XR settings.");
            return;
        }
        if (settings.Manager == null)
            perBuild.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);

        var loader = AssetDatabase.LoadAssetAtPath<XRLoader>("Assets/XR/Loaders/PXR_Loader.asset");
        if (loader == null)
        {
            Debug.LogWarning("[ScrewSceneBuilder] PXR_Loader.asset not found. Enable PICO loader manually: Edit > Project Settings > XR Plug-in Management > Android.");
            return;
        }
        if (!settings.Manager.TryAddLoader(loader))
            Debug.Log("[ScrewSceneBuilder] PICO loader already present (or add failed).");

        EditorUtility.SetDirty(perBuild);
        AssetDatabase.SaveAssets();
        Debug.Log("[ScrewSceneBuilder] Android XR PICO loader ensured.");
    }
}
