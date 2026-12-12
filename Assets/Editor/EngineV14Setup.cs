using System;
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
/// test1.4: the engine step runs on the decimated 发电机 model (Assets/Models/EngineV14) instead of
/// the local9 package's engine modules.
///
/// The asset is a Blender decimation of a 2.32 M-triangle / 111-texture source down to 325 k
/// triangles and 1024 px maps, plus a metallic-smoothness bake per material - the same packaging
/// <see cref="ModelSetup"/> already does for the other two models. This class does two jobs:
///
///   1. <see cref="SetupFromCommandLine"/> imports the model with the import settings the project
///      settled on, copies AircraftPartsTest13 to AircraftPartsTest14, drops the new assembly in
///      where Local9Engine stood, and points <see cref="AircraftViewMode"/> at it. test1.3's scene
///      is never touched, so that build stays reproducible.
///   2. <see cref="BuildTest14FromCommandLine"/> builds Builds/test1.4.apk from that scene, leaving
///      Builds/test1.3.apk alone.
/// </summary>
public static class EngineV14Setup
{
    const string Dir        = "Assets/Models/EngineV14";
    const string Fbx        = Dir + "/engine_v14.fbx";
    const string SourceScene = "Assets/Scenes/AircraftPartsTest13.unity";
    const string ScenePath   = "Assets/Scenes/AircraftPartsTest14.unity";
    const string AssemblyName = "EngineV14Assembly";

    const string ProductName = "test1.4";
    const string ApkPath     = "Builds/test1.4.apk";
    const string PackageId   = "com.defaultcompany.enginedemo.aircraftparts.test14";
    const int    VersionCode = 4;
    const string VersionName = "1.4";

    [MenuItem("Tools/Aircraft/V14 Setup Engine Model (import + scene)")]
    public static void SetupFromCommandLine()
    {
        ImportModel();

        var scene = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Single);
        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log($"[V14] {SourceScene} copied to {ScenePath}");

        var view = UnityEngine.Object.FindAnyObjectByType<AircraftViewMode>();
        if (view == null) throw new InvalidOperationException("[V14] no AircraftViewMode in scene");

        WireEngineStep(view);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.SaveAssets();
        Debug.Log("[V14] scene saved: " + ScenePath);
    }

    // ---- model import ---------------------------------------------------------------------

    static void ImportModel()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var importer = AssetImporter.GetAtPath(Fbx) as ModelImporter;
        if (importer == null) throw new InvalidOperationException("[V14] missing model: " + Fbx);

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
        // The mesh is 325 k triangles: the importer's own optimisation pass is the cheapest win
        // left once the polycount and the maps are already down.
        importer.optimizeMeshPolygons = true;
        importer.optimizeMeshVertices = true;
        importer.weldVertices = true;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
        importer.SaveAndReimport();
        Debug.Log("[V14] mesh import settings applied");

        // Same texture / material treatment the aircraft and local9 packages get, so the engine
        // reads as metal instead of matte plastic and the maps come in block compressed.
        ModelSetup.Apply(Dir, Fbx);
        Debug.Log("[V14] textures and materials wired");
    }

    // ---- scene wiring ---------------------------------------------------------------------

    /// <summary>
    /// test1.4's engine step, in three moves:
    ///   0. the step opens on the model test1.3 already ships (Local9Engine), untouched;
    ///   1. its two removable modules are merged into ONE part, so a single grab takes the casing off;
    ///   2. that grab swaps the dense interior (Mesh_0.006) for the decimated 发电机 model, held in
    ///      front of the head; putting the part back brings the interior back.
    /// </summary>
    static void WireEngineStep(AircraftViewMode view)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Fbx);
        if (prefab == null) throw new InvalidOperationException("[V14] model did not import: " + Fbx);

        var engine = view.engineAssembly;
        if (engine == null) throw new InvalidOperationException("[V14] view has no engine assembly");

        var parts = (view.engineDraggables ?? new PartToggleDrag[0]).Where(d => d != null).ToList();
        if (parts.Count < 2)
            throw new InvalidOperationException(
                $"[V14] expected the 1.3 step's two removable modules, found {parts.Count}");

        var host = parts[0].transform;                    // the casing the hand takes off
        var merged = parts.Skip(1).Select(d => d.transform).ToList();

        // --- the 发电机 copy, staged with the bay and switched off until the grab ----------
        var stale = engine.parent.Find(AssemblyName);
        if (stale != null) UnityEngine.Object.DestroyImmediate(stale.gameObject);

        var root = new GameObject(AssemblyName);
        root.transform.SetParent(engine.parent, false);
        root.transform.SetPositionAndRotation(engine.position, engine.rotation);
        root.transform.localScale = Vector3.one;

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one;
        root.SetActive(false);

        // --- merge the two removable modules into one part ---------------------------------
        foreach (var m in merged)
        {
            StripDriver(m);
            m.SetParent(host, true);
            Debug.Log($"[V14] merged {m.name} into {host.name}");
        }

        // One pick box for the pair. The casing's own box would leave the merged module dead to the
        // hand ray, and a second module that has to be pulled separately is what 1.4 removes.
        var col = host.GetComponent<BoxCollider>();
        if (col == null) col = host.gameObject.AddComponent<BoxCollider>();
        Bounds local = LocalBoundsOf(host);
        col.center = local.center;
        col.size = local.size;
        EditorUtility.SetDirty(col);

        // --- click the merged part -> the whole 1.3 engine goes, the 发电机 copy takes its place --
        var interior = engine.Find("Mesh_0.006");
        if (interior == null)
            throw new InvalidOperationException("[V14] old engine interior Mesh_0.006 not found under " + engine.name);

        var inspect = host.GetComponent<EngineInspect>();
        if (inspect == null) inspect = host.gameObject.AddComponent<EngineInspect>();
        // The whole bay goes, not just the interior: one click replaces the model the user is looking
        // at, so anything left behind would read as the swap having failed.
        inspect.lowDetail = engine;
        inspect.highDetail = root.transform;
        // Framing from the measured sweep (Builds/v14_reveal_yaw*.png): 180 turns the machine
        // broadside with its good side to the user, while 0 shows the back of the loose panels and
        // reads as a flat gold sheet. 0.55 m at 0.60 m fills about two thirds of the view.
        inspect.targetLengthMeters = 0.55f;
        inspect.distanceMeters = 0.60f;
        inspect.heightOffsetMeters = -0.10f;
        inspect.yawOffsetDegrees = 180f;
        // NOT head-locked: the copy is placed once, where the user was looking when they clicked,
        // and then hangs there in the room. Following the head made it swim along with every turn.
        inspect.followHead = false;
        EditorUtility.SetDirty(inspect);

        var hostPi = host.GetComponent<PartInteraction>();
        if (hostPi == null) hostPi = host.gameObject.AddComponent<PartInteraction>();
        hostPi.inspect = inspect;
        EditorUtility.SetDirty(hostPi);

        // --- the view keeps test1.3's framing ---------------------------------------------
        view.engineAssembly = engine;
        view.engineDraggables = new[] { host.GetComponent<PartToggleDrag>() };
        EditorUtility.SetDirty(view);

        Debug.Log($"[V14] engine step: {engine.name} on stage (1.3 look), " +
                  $"{merged.Count} module(s) merged into {host.name}, " +
                  $"grab -> {AssemblyName} ({interior.name} hidden)");
    }

    /// <summary>Removes everything that would let a merged module be picked up or reset on its own.</summary>
    static void StripDriver(Transform m)
    {
        foreach (var c in m.GetComponents<Component>())
        {
            if (c is PartToggleDrag || c is PartInteraction || c is Rigidbody || c is Collider)
                UnityEngine.Object.DestroyImmediate(c);
        }
    }

    static Bounds BoundsOf(GameObject go)
    {
        var renderers = go.GetComponentsInChildren<Renderer>(true);
        bool any = false;
        Bounds b = new Bounds(go.transform.position, Vector3.zero);
        foreach (var r in renderers)
        {
            if (r is TrailRenderer || r is LineRenderer) continue;
            if (!any) { b = r.bounds; any = true; }
            else b.Encapsulate(r.bounds);
        }
        return b;
    }

    static Bounds LocalBoundsOf(Transform target)
    {
        var mfs = target.GetComponentsInChildren<MeshFilter>(true);
        bool any = false;
        Bounds b = new Bounds(Vector3.zero, Vector3.zero);
        foreach (var mf in mfs)
        {
            if (mf.sharedMesh == null) continue;
            Bounds mb = mf.sharedMesh.bounds;
            // Corners, not sizes: a rotated or mirrored module gives a negative "size" the moment the
            // extent vector is pushed through InverseTransformVector, and a BoxCollider with a
            // negative size silently collapses.
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? mb.min.x : mb.max.x,
                    (i & 2) == 0 ? mb.min.y : mb.max.y,
                    (i & 4) == 0 ? mb.min.z : mb.max.z);
                Vector3 local = target.InverseTransformPoint(mf.transform.TransformPoint(corner));
                if (!any) { b = new Bounds(local, Vector3.zero); any = true; }
                else b.Encapsulate(local);
            }
        }
        return any ? b : new Bounds(Vector3.zero, Vector3.one * 0.05f);
    }

    // ---- preview --------------------------------------------------------------------------

    /// <summary>
    /// Batch entry point for a look at the step before spending 20 minutes on an IL2CPP build:
    /// reproduces <see cref="AircraftViewMode"/>'s bring-the-part-to-user maths with a stand-in
    /// head, renders the engine at four presentation yaws and writes them next to the APKs.
    /// Nothing is saved, so the scene is untouched.
    /// </summary>
    [MenuItem("Tools/Aircraft/V14 Preview Engine Step (4 yaws)")]
    public static void PreviewFromCommandLine()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var view = UnityEngine.Object.FindAnyObjectByType<AircraftViewMode>();
        if (view == null || view.engineAssembly == null)
            throw new InvalidOperationException("[V14] scene has no engine assembly to preview");

        var engine = view.engineAssembly;
        engine.gameObject.SetActive(true);
        if (view.overviewAssembly != null) view.overviewAssembly.gameObject.SetActive(false);
        if (view.skinAssembly != null) view.skinAssembly.gameObject.SetActive(false);
        foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            canvas.gameObject.SetActive(false);

        Vector3 head = new Vector3(0f, 1.6f, 0f);
        Vector3 forward = Vector3.forward;

        var camGo = new GameObject("PreviewCam");
        var cam = camGo.AddComponent<Camera>();
        cam.fieldOfView = 60f;
        cam.nearClipPlane = 0.02f;
        cam.farClipPlane = 50f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 1f);
        camGo.transform.position = head;

        var lightGo = new GameObject("PreviewLight");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 2.5f;
        lightGo.transform.rotation = Quaternion.Euler(45f, -35f, 0f);

        int resX = 960, resY = 640;
        var rt = new RenderTexture(resX, resY, 24);
        cam.targetTexture = rt;
        var tex = new Texture2D(resX, resY, TextureFormat.RGB24, false);

        // ---- 1. the step as it opens, exactly as AircraftViewMode frames it ---------------
        Bounds b = BoundsOf(engine.gameObject);
        float radius = Mathf.Max(b.extents.x, Mathf.Max(b.extents.y, b.extents.z));
        float want = view.engineDistanceMeters;
        float distance = Mathf.Clamp(Mathf.Max(want, radius * 1.05f), view.minDistanceMeters, 1.20f);
        Vector3 target = head + forward * distance + Vector3.down * view.partDropMeters;
        float yaw = view.partYawDegrees + view.engineExtraYawDegrees;

        if (Mathf.Abs(yaw) > 0.01f) engine.RotateAround(b.center, Vector3.up, yaw);
        engine.position += target - b.center;

        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        engine.position += right * view.engineAssemblyOffset.x
                         + Vector3.up * view.engineAssemblyOffset.y
                         + forward * view.engineAssemblyOffset.z;

        camGo.transform.LookAt(target);
        Render(cam, rt, tex, "Builds/v14_step.png");
        Debug.Log($"[V14] preview step: yaw={yaw:F0} distance={distance:F2} m -> Builds/v14_step.png");

        // ---- 2. what the grab reveals, at the presentation yaw it ships with --------------
        var inspect = engine.GetComponentInChildren<EngineInspect>(true);
        if (inspect != null)
        {
            // The casing is in the user's hand by then: without this the preview draws the 1.3
            // engine still in its slot and the reveal looks like it overlaps it.
            foreach (var drag in view.engineDraggables)
                if (drag != null)
                    foreach (var r in drag.GetComponentsInChildren<Renderer>(true))
                        r.enabled = false;

            EnterInspect(inspect, cam, inspect.yawOffsetDegrees);
            camGo.transform.LookAt(camGo.transform.position + forward * inspect.distanceMeters
                                   + Vector3.up * inspect.heightOffsetMeters);
            Render(cam, rt, tex, "Builds/v14_inspect.png");
            Debug.Log($"[V14] preview inspect yaw={inspect.yawOffsetDegrees:F0} -> Builds/v14_inspect.png " +
                      $"(low={inspect.lowDetail.name} hidden, high={inspect.highDetail.name})");
        }
        else
        {
            Debug.LogWarning("[V14] no EngineInspect on the merged part - reveal not wired");
        }

        cam.targetTexture = null;
        EditorSceneManager.CloseScene(scene, false);
    }

    static void EnterInspect(EngineInspect inspect, Camera cam, float yaw)
    {
        inspect.Exit();
        inspect.yawOffsetDegrees = yaw;
        inspect.Enter(cam);
    }

    /// <summary>Diagnostic: the reveal at four presentation yaws, to pick the one that shows the
    /// model broadside instead of end-on. Nothing is saved.</summary>
    [MenuItem("Tools/Aircraft/V14 Calibrate Reveal Yaw")]
    public static void CalibrateFromCommandLine()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        var view = UnityEngine.Object.FindAnyObjectByType<AircraftViewMode>();
        if (view == null || view.engineAssembly == null)
            throw new InvalidOperationException("[V14] scene has no engine assembly to calibrate");

        var engine = view.engineAssembly;
        engine.gameObject.SetActive(true);
        if (view.overviewAssembly != null) view.overviewAssembly.gameObject.SetActive(false);
        if (view.skinAssembly != null) view.skinAssembly.gameObject.SetActive(false);
        foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            canvas.gameObject.SetActive(false);

        // Everything the step shows at rest goes away: only the revealed copy is being judged.
        foreach (var r in engine.GetComponentsInChildren<Renderer>(true)) r.enabled = false;

        var camGo = new GameObject("CalibCam");
        var cam = camGo.AddComponent<Camera>();
        cam.fieldOfView = 60f;
        cam.nearClipPlane = 0.02f;
        cam.farClipPlane = 50f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.06f, 0.08f, 1f);
        camGo.transform.position = new Vector3(0f, 1.6f, 0f);
        camGo.transform.rotation = Quaternion.identity;

        var lightGo = new GameObject("CalibLight");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 2.5f;
        lightGo.transform.rotation = Quaternion.Euler(45f, -35f, 0f);

        int resX = 960, resY = 640;
        var rt = new RenderTexture(resX, resY, 24);
        cam.targetTexture = rt;
        var tex = new Texture2D(resX, resY, TextureFormat.RGB24, false);

        var inspect = engine.GetComponentInChildren<EngineInspect>(true);
        if (inspect == null) throw new InvalidOperationException("[V14] no EngineInspect in the scene");

        foreach (float yaw in new[] { 0f, 90f, 180f, 270f })
        {
            EnterInspect(inspect, cam, yaw);
            camGo.transform.LookAt(camGo.transform.position + Vector3.forward * inspect.distanceMeters
                                   + Vector3.up * inspect.heightOffsetMeters);
            Render(cam, rt, tex, $"Builds/v14_reveal_yaw{yaw:F0}.png");
            Debug.Log($"[V14] reveal yaw={yaw:F0} -> Builds/v14_reveal_yaw{yaw:F0}.png");
        }

        cam.targetTexture = null;
        EditorSceneManager.CloseScene(scene, false);
    }

    static void Render(Camera cam, RenderTexture rt, Texture2D tex, string relativePath)
    {
        cam.Render();
        RenderTexture.active = rt;
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        File.WriteAllBytes(Path.GetFullPath(relativePath), tex.EncodeToPNG());
    }

    // ---- build ----------------------------------------------------------------------------

    [MenuItem("Tools/Aircraft/Build test1.4 APK (engine v14, keeps test1.3)")]
    public static void BuildTest14FromCommandLine() => BuildTest14();

    static void BuildTest14()
    {
        if (!File.Exists(ScenePath))
            throw new InvalidOperationException("[V14] scene missing, run the V14 setup first: " + ScenePath);

        EnsureAndroidPicoLoader();

        int code = PlayerSettings.Android.bundleVersionCode;
        string version = PlayerSettings.bundleVersion;
        var namedTarget = NamedBuildTarget.Android;
        string id = PlayerSettings.GetApplicationIdentifier(namedTarget);
        string product = PlayerSettings.productName;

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

            Debug.Log($"[V14] ====== APK BUILD START: {fullApk} (v{VersionName} / {VersionCode}) ======");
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
            PlayerSettings.Android.bundleVersionCode = code;
            PlayerSettings.bundleVersion = version;
            PlayerSettings.SetApplicationIdentifier(namedTarget, id);
            PlayerSettings.productName = product;
            AssetDatabase.SaveAssets();
        }

        Debug.Log($"[V14] ====== APK {report.summary.result}: {fullApk} " +
                  $"({report.summary.totalErrors} error(s), {report.summary.totalTime.TotalSeconds:F0} s) ======");
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new InvalidOperationException("[V14] build failed: " + report.summary.result);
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
        Debug.Log($"[V14] Android XR loaders={settings.Manager.activeLoaders.Count}");
    }
}
