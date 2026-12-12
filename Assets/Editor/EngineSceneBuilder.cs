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
/// One-click scene builder for the Engine demo (PICO 4 Ultra, MR).
/// Loads engine.fbx (4 parts: EngineBody, LinkRingA, LinkRingB, NacelleIntake),
/// keeps its imported materials/textures, adds XRI grab interaction per part,
/// sets up XR Origin + PICO 4U controller models, lighting and a floor reference plane.
/// Menu: Tools / EngineDemo / One-Click Build Scene
/// </summary>
public static class EngineSceneBuilder
{
    const string EngineFbxPath   = "Assets/Models/Engine/engine.fbx";
    const string EngineTexFbxPath = "Assets/Models/EngineTex/engine_tex.fbx";
    const string EngineTex2FbxPath = "Assets/Models/EngineTex2/engine_tex2.fbx";
    const string OriginPrefabPath = "Assets/XRI/StarterAssets/Prefabs/XR Origin (XR Rig).prefab";
    const string PicoLeftModelPath  = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U L.prefab";
    const string PicoRightModelPath = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U R.prefab";
    const string ScenePath = "Assets/Scenes/EngineDemo.unity";
    const string ScenePathGrab = "Assets/Scenes/EngineDemoGrab.unity";
    const string ScenePathTexGrab = "Assets/Scenes/EngineDemoTexGrab.unity";
    const string ScenePathTest1 = "Assets/Scenes/EngineDemoTest1.unity";
    const string ScenePathTest2 = "Assets/Scenes/EngineDemoTest2.unity";
    const string ScenePathTest3 = "Assets/Scenes/EngineDemoTest3.unity";
    const string ScenePathEngine = "Assets/Scenes/EngineDemoEngine.unity";
    const string OutlineMaterialPath = "Assets/Materials/PartOutline.mat";
    const string GhostMaterialPath = "Assets/Materials/GhostMarker.mat";

    // Placeholder world position; the EngineSpawnInFront runtime script re-places
    // the engine in front of the user's head after XR tracking is ready.
    static readonly Vector3 EngineSpawnPos = new Vector3(0f, 1.0f, -1.2f);

    /// <summary>Static showcase: each of the four parts is grabbable on its own.</summary>
    [MenuItem("Tools/EngineDemo/One-Click Build Scene")]
    public static void BuildScene() =>
        BuildSceneInternal(ScenePath, grabWholeAssembly: false, engineFbxPath: EngineFbxPath,
                           rightHandOnly: false);

    /// <summary>Drag showcase: the whole engine behaves as one grabbable object.</summary>
    [MenuItem("Tools/EngineDemo/One-Click Build Grab Scene")]
    public static void BuildGrabScene() =>
        BuildSceneInternal(ScenePathGrab, grabWholeAssembly: true, engineFbxPath: EngineFbxPath,
                           rightHandOnly: true);

    /// <summary>Drag showcase built from the 贴图减面后 model (full-density geometry,
    /// 4096px textures) - same interaction, different asset.</summary>
    [MenuItem("Tools/EngineDemo/One-Click Build Tex Grab Scene")]
    public static void BuildTexGrabScene() =>
        BuildSceneInternal(ScenePathTexGrab, grabWholeAssembly: true, engineFbxPath: EngineTexFbxPath,
                           rightHandOnly: true);

    /// <summary>test1: the 贴图减面后 model, spawned closer, draggable with either hand's
    /// index-finger trigger (no right-hand restriction).</summary>
    [MenuItem("Tools/EngineDemo/One-Click Build test1 Scene")]
    public static void BuildTest1Scene() =>
        BuildSceneInternal(ScenePathTest1, grabWholeAssembly: true, engineFbxPath: EngineTexFbxPath,
                           rightHandOnly: false, spawnDistance: Test1SpawnDistance);

    /// <summary>test2: identical to test1 but built from the re-exported model whose part
    /// positions are verified against the Blender source (test1's model had three of its four
    /// parts rotated into the wrong place by the export script).</summary>
    [MenuItem("Tools/EngineDemo/One-Click Build test2 Scene")]
    public static void BuildTest2Scene() =>
        BuildSceneInternal(ScenePathTest2, grabWholeAssembly: true, engineFbxPath: EngineTex2FbxPath,
                           rightHandOnly: false, spawnDistance: Test1SpawnDistance);

    /// <summary>发动机: deliberately the same setup as test2 - same model, same whole-assembly
    /// drag, same placement, same interaction - so that the ONLY difference between the two apps
    /// is the texture import quality of the model (see <see cref="TextureQualityUpgrade"/>).</summary>
    [MenuItem("Tools/EngineDemo/One-Click Build 发动机 Scene")]
    public static void BuildEngineScene() =>
        BuildSceneInternal(ScenePathEngine, grabWholeAssembly: true, engineFbxPath: EngineTex2FbxPath,
                           rightHandOnly: false, spawnDistance: Test1SpawnDistance);

    /// <summary>test3: every part is grabbed on its own. Hovering lights up a green outline;
    /// the body is dragged by a handle on its underside platform; the two link rods and the
    /// intake leave a pale red ghost at their original spot and snap back when released near it.</summary>
    [MenuItem("Tools/EngineDemo/One-Click Build test3 Scene")]
    public static void BuildTest3Scene() =>
        BuildSceneInternal(ScenePathTest3, grabWholeAssembly: false, engineFbxPath: EngineTex2FbxPath,
                           rightHandOnly: false, spawnDistance: Test1SpawnDistance,
                           interactiveParts: true);

    // test1 puts the engine noticeably closer than the default 1.8 m - it is meant for
    // close inspection, so it trades a wider field of view for detail.
    const float Test1SpawnDistance = 1.0f;

    static void BuildSceneInternal(string scenePath, bool grabWholeAssembly, string engineFbxPath,
                                   bool rightHandOnly, float spawnDistance = 1.8f,
                                   bool interactiveParts = false)
    {
        Debug.Log($"[EngineSceneBuilder] ====== SCENE BUILD START ({scenePath}, grabWholeAssembly={grabWholeAssembly}, " +
                  $"interactiveParts={interactiveParts}, fbx={engineFbxPath}) ======");

        // A freshly copied FBX is imported lazily. Instantiating it before the import has
        // finished serializes the scene against a half-written import, which surfaces on the
        // device as: "The file '.../level0' is corrupted! [Position out of bounds!]".
        //
        // Enumerate the directory on disk rather than relying on AssetDatabase.FindAssets with
        // an empty filter - that filter is not guaranteed to match anything, which silently
        // turned this whole safety net into a no-op.
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        string engineDir = Path.GetDirectoryName(engineFbxPath).Replace('\\', '/');
        foreach (var file in Directory.GetFiles(engineDir))
        {
            if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
            string path = file.Replace('\\', '/');
            AssetDatabase.ImportAsset(path,
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }
        AssetDatabase.SaveAssets();

        // Prove the import actually completed before anything is placed into the scene.
        var engineAsset = AssetDatabase.LoadAssetAtPath<GameObject>(engineFbxPath);
        if (engineAsset == null)
            throw new InvalidOperationException(
                "[EngineSceneBuilder] model could not be loaded after import: " + engineFbxPath);

        long fbxTris = 0;
        int fbxParts = 0;
        foreach (Transform t in engineAsset.transform)
        {
            var smr = t.GetComponentInChildren<MeshRenderer>(true);
            if (smr == null) continue;
            fbxParts++;
            var mf = smr.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                fbxTris += mf.sharedMesh.triangles.Length / 3L;
        }
        Debug.Log($"[EngineSceneBuilder] model imported: {fbxParts} mesh parts, {fbxTris} triangles total ({engineFbxPath})");
        if (fbxParts != 4)
            throw new InvalidOperationException(
                $"[EngineSceneBuilder] {engineFbxPath} has {fbxParts} mesh parts, expected 4 - the import " +
                "is incomplete or the FBX is stale. Refusing to build a scene that would corrupt level0.");

        // 1. fresh empty scene
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        scene.name = "EngineDemo";

        // 2. XR Origin
        var originPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(OriginPrefabPath);
        if (originPrefab == null)
        {
            Debug.LogError("[EngineSceneBuilder] XR Origin prefab not found: " + OriginPrefabPath);
            return;
        }
        var origin = (GameObject)PrefabUtility.InstantiatePrefab(originPrefab);
        origin.name = "XR Origin (XR Rig)";

        // This is a stationary MR showcase - the user should not be able to walk/fly.
        // XRI's StarterAssets rig ships with a full locomotion stack; leaving it enabled was
        // actively breaking the demo: GravityProvider on the rig has a terminal velocity of
        // 90 m/s and, with no floor to land on, it free-falls the whole XR Origin at 90 m/s
        // forever. The head pose itself stays correct (it is relative to Camera Offset), so
        // the model gets left thousands of metres behind within seconds.
        DisableLocomotion(origin);

        // Some variants are driven by the right trigger only; test1 leaves both hands live.
        if (rightHandOnly)
            RestrictGrabbingToRightTrigger(origin);

        // MR: transparent camera background so PICO see-through (videoSeeThrough=1) shows through.
        var cam = origin.GetComponentInChildren<Camera>(true);
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        }

        // MR: PICO's own see-through building block adds this component to the XR Origin.
        // It bridges the passthrough colour pipeline (brightness/contrast/saturation) so the
        // real-world camera feed composites correctly behind the transparent eye buffer.
        if (origin.GetComponent<PXR_CameraEffectBlock>() == null)
            origin.AddComponent<PXR_CameraEffectBlock>();

        // MR: HDR must be off. PICO's DisableHDR() does exactly this; HDR render targets
        // carry no usable alpha and would make the see-through composite black.
        DisableHdr();

        // 3. PICO 4U controller models
        AttachModel(FindChild(origin.transform, "Left Controller"),  PicoLeftModelPath);
        AttachModel(FindChild(origin.transform, "Right Controller"), PicoRightModelPath);

        // 4. environment
        CreateLight();

        // 5. engine
        SpawnEngine(engineFbxPath, grabWholeAssembly, spawnDistance, interactiveParts);

        // 6. ensure PICO loader enabled
        EnsureAndroidPicoLoader();

        // 7. save scene + register in build settings
        if (!Directory.Exists("Assets/Scenes"))
            AssetDatabase.CreateFolder("Assets", "Scenes");
        EditorSceneManager.SaveScene(scene, scenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };

        Debug.Log("[EngineSceneBuilder] ====== SCENE READY: " + scenePath + " ======");
    }

    static void AttachModel(Transform parent, string prefabPath)
    {
        if (parent == null) { Debug.LogWarning("[EngineSceneBuilder] missing transform for " + prefabPath); return; }
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) { Debug.LogWarning("[EngineSceneBuilder] controller model missing: " + prefabPath); return; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
    }

    /// <summary>
    /// Switches off the XRI StarterAssets locomotion stack. A stationary MR showcase only
    /// needs head tracking plus grabbing; any component that moves the rig can drag the whole
    /// play space - and every placed object - away from the user.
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
            Debug.Log("[EngineSceneBuilder] locomotion disabled: " + typeName + " on " + mb.gameObject.name);
        }
    }

    /// <summary>
    /// Makes the right hand the only way to grab anything:
    ///  - every interactor under "Left Controller" is switched off, so the left hand is inert;
    ///  - poke interactors are switched off everywhere, because they select on proximity rather
    ///    than on the trigger, which would let the model be picked up without pulling it.
    /// </summary>
    static void RestrictGrabbingToRightTrigger(GameObject origin)
    {
        var left = FindChild(origin.transform, "Left Controller");
        if (left == null)
            Debug.LogWarning("[EngineSceneBuilder] 'Left Controller' not found - cannot mute the left hand.");
        else
            DisableComponentsNamed(left.gameObject, "Interactor", "left-hand");

        DisableComponentsNamed(origin, "PokeInteractor", "proximity-poke");
    }

    static void DisableComponentsNamed(GameObject root, string typeNameContains, string label)
    {
        foreach (var mb in root.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb == null) continue;
            if (mb.GetType().Name.IndexOf(typeNameContains, StringComparison.Ordinal) < 0) continue;
            if (!mb.enabled) continue;
            mb.enabled = false;
            Debug.Log($"[EngineSceneBuilder] {label} interactor disabled: {mb.GetType().Name} on {mb.gameObject.name}");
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

    /// <summary>
    /// HDR must be disabled for PICO video see-through: an HDR (float) eye buffer
    /// carries no meaningful alpha, so the compositor would blend the passthrough
    /// feed against an opaque buffer and the real world stays black.
    /// Mirrors PICO's own PXR_Utils.DisableHDR().
    /// </summary>
    static void DisableHdr()
    {
        var handled = new System.Collections.Generic.HashSet<UniversalRenderPipelineAsset>();

        void Off(UniversalRenderPipelineAsset a, string label)
        {
            if (a == null || !handled.Add(a)) return;
            if (a.supportsHDR)
            {
                a.supportsHDR = false;
                EditorUtility.SetDirty(a);
                Debug.Log("[EngineSceneBuilder] HDR disabled on " + label + " (" + a.name + ")");
            }
            else
            {
                Debug.Log("[EngineSceneBuilder] HDR already off on " + label + " (" + a.name + ")");
            }
        }

        Off(QualitySettings.renderPipeline as UniversalRenderPipelineAsset, "quality level");
        Off(GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset, "graphics default");

        // Also catch every URP asset shipped in Assets/Settings, in case quality levels
        // point at a different one than the active pipeline.
        foreach (var guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset", new[] { "Assets/Settings" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            Off(AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path), path);
        }

        AssetDatabase.SaveAssets();
    }

    static void SpawnEngine(string fbxPath, bool grabWholeAssembly, float spawnDistance,
                            bool interactiveParts)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (prefab == null)
        {
            Debug.LogError("[EngineSceneBuilder] model not found: " + fbxPath);
            return;
        }

        var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        // Break the prefab link so the hierarchy is made of plain, editable scene objects. Children
        // of an intact prefab instance behave surprisingly - SetParent on one appears to work but
        // the scene is saved with the original hierarchy - and this scene grows child objects (the
        // ghost markers and the outline shells) that are easier to reason about without it.
        PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely,
                                           InteractionMode.AutomatedAction);
        root.name = "Engine";
        root.transform.position = EngineSpawnPos;
        root.transform.rotation = Quaternion.identity;

        if (interactiveParts)
            MakeInteractiveParts(root);
        else if (grabWholeAssembly)
            MakeWholeAssemblyGrabbable(root);
        else
            MakeEachPartGrabbable(root);

        // Runtime placement: places engine in front of the user's head after XR
        // tracking starts, normalizes size (~1.4 m long), faces the user.
        var spawn = root.AddComponent<EngineSpawnInFront>();
        spawn.distanceMeters = spawnDistance;

        // Temporary: the whole-assembly grab does not fire, and "the trigger does nothing" has
        // four look-alike causes. This reports which link is broken from inside the running app.
        if (grabWholeAssembly)
            root.AddComponent<EngineGrabDiagnostics>();

        if (interactiveParts)
        {
            // test3 sits lower and is presented turned 90 degrees, so the two link rods and the
            // intake all fall comfortably in front of the user instead of lining up nose-on.
            spawn.heightOffsetMeters = -0.45f;
            spawn.yawOffsetDegrees = 90f;
        }
        Debug.Log($"[EngineSceneBuilder] spawn distance = {spawnDistance} m, " +
                  $"height offset = {spawn.heightOffsetMeters} m, " +
                  $"yaw offset = {spawn.yawOffsetDegrees} deg");

        // NOTE: deliberately no EngineAutoRotate. The model must sit perfectly still -
        // any idle spin reads as "the thing keeps moving" and makes it hard to inspect.
    }

    /// <summary>Each of the four sub-meshes gets its own collider, rigidbody and grab.</summary>
    static void MakeEachPartGrabbable(GameObject root)
    {
        // For each child mesh part, add grab + physics. Keep imported materials untouched.
        foreach (Transform part in root.transform)
        {
            if (part.GetComponentInChildren<MeshRenderer>(true) == null) continue;

            // Box collider built from the mesh bounds in the PART's own local space. The
            // InverseTransformVector approach used here before returned a zero-thickness box,
            // because these parts carry a 270 degree axis-conversion rotation that maps world Y
            // onto local Z, so the local .y it measured was always 0.
            var mr = part.GetComponentInChildren<MeshRenderer>(true);
            var b = mr.bounds;
            Bounds localBox = LocalBoundsIn(part.gameObject, part.gameObject);
            var col = part.gameObject.AddComponent<BoxCollider>();
            col.center = localBox.center;
            col.size = localBox.size;

            // Rigidbody (no gravity - MR; follows hand physics).
            var rb = part.gameObject.AddComponent<Rigidbody>();
            rb.mass = 0.5f;
            rb.useGravity = false;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            AttachGrab(part.gameObject);

            var partMf = mr.GetComponent<MeshFilter>();
            long partTris = (partMf != null && partMf.sharedMesh != null)
                ? partMf.sharedMesh.triangles.Length / 3L : -1L;
            Debug.Log($"[EngineSceneBuilder] grabbable part: {part.name}  bbox={b.size}  tris={partTris}");
        }
    }

    /// <summary>
    /// The whole engine is a single grabbable object: one collider + one rigidbody on the root,
    /// so the trigger drags the entire assembly rather than one sub-mesh. The parts own no
    /// physics at all, which also means they can never shove each other around.
    /// </summary>
    static void MakeWholeAssemblyGrabbable(GameObject root)
    {
        Bounds local = LocalBoundsOf(root);

        var col = root.AddComponent<BoxCollider>();
        col.center = local.center;
        col.size = local.size;

        var rb = root.AddComponent<Rigidbody>();
        rb.mass = 2.0f;
        rb.useGravity = false;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        // The engine must hang in space with a fixed orientation: dragging may only translate
        // it. Freezing rotation also means no amount of residual angular velocity can ever
        // make it spin, whatever the grab does on release.
        rb.constraints = RigidbodyConstraints.FreezeRotation;

        AttachGrab(root);
        Debug.Log($"[EngineSceneBuilder] whole-assembly grab: collider center={local.center} " +
                  $"size={local.size}, rotation frozen");
    }

    /// <summary>
    /// test3 setup: the engine body is a static statue and only the two link rods and the intake
    /// are interactive. Hovering one lights a green outline; dragging it away and releasing leaves
    /// a pale red ghost at its original slot, and releasing it near that slot snaps it back.
    ///
    /// The body deliberately gets no collider and no interactable. It stays put in front of the
    /// user, and with no collider a ray can never be stopped by it - which matters because both
    /// link rods sit inside the body's silhouette and were previously unreachable behind it.
    /// </summary>
    static void MakeInteractiveParts(GameObject root)
    {
        var outlineMat = CreateOrLoadMaterial(OutlineMaterialPath, "EngineDemo/PartOutline");
        var ghostMat = CreateOrLoadMaterial(GhostMaterialPath, "EngineDemo/GhostMarker");

        // Only the material default; PartInteraction recomputes a world-space width per part.
        outlineMat.SetFloat("_OutlineWidth", 0.001f);
        EditorUtility.SetDirty(outlineMat);

        var parts = new List<Transform>();
        foreach (Transform part in root.transform)
            if (part.GetComponentInChildren<MeshRenderer>(true) != null)
                parts.Add(part);

        Transform body = null;
        foreach (var part in parts)
            if (part.name == "EngineBody") body = part;

        if (body == null)
            throw new InvalidOperationException(
                "[EngineSceneBuilder] EngineBody not found - cannot build the interactive assembly.");

        var movables = new List<Transform>();
        foreach (var part in parts)
            if (part != body) movables.Add(part);

        // ---- body: a statue. No outline, no collider, no Rigidbody, no interactable ----
        // It is only the reference frame the removable parts belong to, and what their ghost
        // markers hang off. Leaving it without a collider also means a ray can never be blocked
        // by it, so the two link rods sitting inside its silhouette stay easy to aim at.
        Debug.Log($"[EngineSceneBuilder] EngineBody left static: " +
                  $"{body.GetComponentsInChildren<MeshRenderer>(true).Length} renderer(s), " +
                  "no outline, no grab");

        // ---- the two link rods and the intake: the only draggable things in the scene ----
        foreach (var part in movables)
        {
            var partOutline = AttachOutline(part, outlineMat);
            ConfigureBody(part.gameObject, 0.5f);
            var grab = AttachGrab(part.gameObject);

            // Bounds of this part's own mesh, in the part's local space - needed twice below.
            // (The old InverseTransformVector trick produced a zero-thickness collider: these
            // parts carry a 270 deg rotation mapping world Y onto local Z, so the local .y it
            // read was always 0.)
            Bounds local = LocalBoundsIn(part.gameObject, part.gameObject);

            var col = part.gameObject.AddComponent<BoxCollider>();
            col.center = local.center;
            col.size = local.size;

            // XRI attaches a grabbed object at its attachTransform, which defaults to the object's
            // own transform. All four FBX parts share ONE transform sitting at the engine's centre
            // - each part's real position is baked into its mesh data instead - so that default
            // pivot sits far from the part itself (roughly 0.5 m out for the intake). Anything the
            // grab does around its pivot then shows up as the part jumping by that offset the moment
            // the trigger is pressed. An attach transform on the part's own mesh centre fixes it.
            var attachGo = new GameObject(part.name + "_AttachPoint");
            attachGo.transform.SetParent(part, false);
            attachGo.transform.localPosition = local.center;
            attachGo.transform.localRotation = Quaternion.identity;
            attachGo.transform.localScale = Vector3.one;
            grab.attachTransform = attachGo.transform;

            var pi = part.gameObject.AddComponent<PartInteraction>();
            pi.outline = partOutline;
            pi.returnHome = true;
            // Home is expressed relative to the engine body. The body never moves, so this is a
            // fixed world spot in practice, but keeping it relative means the marker still holds
            // if the engine is ever re-placed.
            pi.homeAnchor = body;
            pi.ghost = AttachGhost(body, part, ghostMat);
            // 15 cm. Tuned by hand in the headset: wide enough that "put it back roughly where it
            // was" triggers the snap, tight enough that a part parked somewhere else stays put.
            pi.snapDistance = 0.15f;

            Debug.Log($"[EngineSceneBuilder] {part.name}: draggable + returns home, " +
                      $"collider size={col.size}, grab pivot (mesh-local) {local.center}, " +
                      $"FBX origin {part.localPosition}");
        }
    }

    /// <summary>Hidden child that re-renders the same mesh with the outline material, so the
    /// green silhouette follows the part. Returns it for PartInteraction to toggle.</summary>
    static GameObject AttachOutline(Transform target, Material outlineMat)
    {
        var mr = target.GetComponentInChildren<MeshRenderer>(true);
        if (mr == null)
        {
            Debug.LogWarning("[EngineSceneBuilder] no MeshRenderer on " + target.name + ", no outline");
            return null;
        }

        var go = new GameObject(target.name + "_Outline");
        go.transform.SetParent(target, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mr.GetComponent<MeshFilter>().sharedMesh;
        var omr = go.AddComponent<MeshRenderer>();
        omr.sharedMaterial = outlineMat;
        omr.shadowCastingMode = ShadowCastingMode.Off;
        omr.receiveShadows = false;
        go.SetActive(false);
        return go;
    }

    /// <summary>Pale red placeholder at the part's original position. Parented to the BODY so it
    /// travels with the engine - which is what "the original position" has to mean once the whole
    /// engine can be repositioned - but posed so that it coincides exactly with the part, so it
    /// stays behind (relative to the engine) when the part itself is dragged away.
    ///
    /// The local pose has to be derived from the part's WORLD pose: the body already carries the
    /// model's 100x import scale, so simply copying the part's local scale would square it.</summary>
    static GameObject AttachGhost(Transform body, Transform part, Material ghostMat)
    {
        var src = part.GetComponentInChildren<MeshFilter>(true);
        var go = new GameObject(part.name + "_Ghost");
        go.transform.SetParent(body, false);
        go.transform.localPosition = body.InverseTransformPoint(part.position);
        go.transform.localRotation = Quaternion.Inverse(body.rotation) * part.rotation;
        Vector3 ps = part.lossyScale, bs = body.lossyScale;
        go.transform.localScale = new Vector3(
            bs.x != 0f ? ps.x / bs.x : 1f,
            bs.y != 0f ? ps.y / bs.y : 1f,
            bs.z != 0f ? ps.z / bs.z : 1f);

        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = src.sharedMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = ghostMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        go.SetActive(false);
        return go;
    }

    static Material CreateOrLoadMaterial(string path, string shaderName)
    {
        var shader = Shader.Find(shaderName);
        if (shader == null)
            throw new InvalidOperationException(
                $"[EngineSceneBuilder] shader '{shaderName}' not found - is the .shader file imported?");

        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        if (mat.shader != shader) mat.shader = shader;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    /// <summary>
    /// Combined bounds of every mesh under <paramref name="subtree"/>, expressed in
    /// <paramref name="referenceRoot"/>'s local space. Use this when the thing being measured
    /// has its own import scale/rotation (the engine parts carry a 100x scale and a 270 deg
    /// rotation), in which case LocalBoundsOf on the subtree would return raw mesh bounds.
    /// </summary>
    static Bounds LocalBoundsIn(GameObject referenceRoot, GameObject subtree)
    {
        bool started = false;
        Bounds acc = new Bounds();
        Matrix4x4 toRef = referenceRoot.transform.worldToLocalMatrix;

        foreach (var mr in subtree.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;

            Bounds mb = mf.sharedMesh.bounds;
            Matrix4x4 m = toRef * mf.transform.localToWorldMatrix;
            Vector3 c = mb.center, e = mb.extents;

            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = c + new Vector3(
                    (i & 1) == 0 ? -e.x : e.x,
                    (i & 2) == 0 ? -e.y : e.y,
                    (i & 4) == 0 ? -e.z : e.z);
                Vector3 p = m.MultiplyPoint3x4(corner);
                if (!started) { acc = new Bounds(p, Vector3.zero); started = true; }
                else acc.Encapsulate(p);
            }
        }

        if (!started)
            Debug.LogWarning("[EngineSceneBuilder] LocalBoundsIn found no meshes under " + subtree.name);
        return acc;
    }

    /// <summary>
    /// Combined bounds of every mesh under <paramref name="root"/>, expressed in root-local
    /// space. An FBX root normally carries an axis-conversion rotation, so world bounds cannot
    /// be reused directly - every mesh bound is pushed through the full transform chain.
    /// </summary>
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

        if (!started)
            Debug.LogWarning("[EngineSceneBuilder] LocalBoundsOf found no meshes under " + root.name);
        return acc;
    }

    /// <summary>Creates or configures the Rigidbody a grabbable part needs.
    /// Must run BEFORE AttachGrab: XRGrabInteractable carries [RequireComponent(typeof(Rigidbody))],
    /// so AddComponent&lt;XRGrabInteractable&gt;() silently adds a Rigidbody of its own - and a
    /// later AddComponent&lt;Rigidbody&gt;() then returns null and throws on first use.</summary>
    static Rigidbody ConfigureBody(GameObject go, float mass)
    {
        var rb = go.GetComponent<Rigidbody>();
        if (rb == null) rb = go.AddComponent<Rigidbody>();
        rb.mass = mass;
        rb.useGravity = false;
        // Discrete is enough: parts are never pushed around by the simulation (gravity is off and
        // every part-to-part / part-to-body collision pair is ignored), only moved by the grab.
        rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
        // Interpolation must stay OFF. Unity writes the transform from the physics body every
        // frame when it is on, which fights the direct transform writes the grab uses and shows
        // up as the object trailing behind the hand.
        rb.interpolation = RigidbodyInterpolation.None;
        rb.constraints = RigidbodyConstraints.FreezeRotation;
        return rb;
    }

    static XRGrabInteractable AttachGrab(GameObject go)
    {
        var grab = go.AddComponent<XRGrabInteractable>();

        // Instantaneous writes the transform straight from the interactor's pose every frame, so
        // the part sits exactly where the hand is. The alternatives both lag: VelocityTracking
        // steers the object towards its target by setting velocities (it trails the hand and
        // keeps coasting after it stops - "dragging air"), and Kinematic only applies through
        // MovePosition in FixedUpdate, which is slower than the render rate.
        // Collisions do not matter here: gravity is off and every part pair is ignored.
        grab.movementType = XRBaseInteractable.MovementType.Instantaneous;

        // Both OFF on purpose. XRI's built-in movement re-derives the object's pose from the
        // interactor's attach transform every frame, and with these FBX parts that showed up as a
        // one-off drift the moment the trigger was pressed: the part slid until the controller
        // landed on its centre. (All four parts share a single pivot at the engine's centre while
        // their real positions live in the mesh data - see the attach point created below.)
        // PartInteraction drives the object straight from the hand instead, holding the offset it
        // had at the instant of the grab, so the part does not move at all until the hand does.
        grab.trackPosition = false;
        grab.trackRotation = false;

        // Never let a grab rescale the engine. These parts carry a 100x import scale, so any
        // scale tracking multiplies it again and the model visibly jumps in size.
        grab.trackScale = false;

        // Ease-in slides the object from its pose at grab time towards the attach pose over this
        // many seconds. Even 60 ms was enough to show up as "the part shifts when I pull the
        // trigger", so it has to be exactly zero.
        grab.attachEaseInTime = 0f;

        grab.throwOnDetach = false;
        return grab;
    }

    static void EnsureAndroidPicoLoader()
    {
        var guids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
        if (guids.Length == 0)
        {
            Debug.LogWarning("[EngineSceneBuilder] XRGeneralSettingsPerBuildTarget not found.");
            return;
        }
        var perBuild = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(AssetDatabase.GUIDToAssetPath(guids[0]));
        if (perBuild == null) return;

        if (!perBuild.HasSettingsForBuildTarget(BuildTargetGroup.Android))
            perBuild.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
        var settings = perBuild.SettingsForBuildTarget(BuildTargetGroup.Android);
        if (settings == null) return;
        if (settings.Manager == null)
            perBuild.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);

        var loader = AssetDatabase.LoadAssetAtPath<UnityEngine.XR.Management.XRLoader>("Assets/XR/Loaders/PXR_Loader.asset");
        if (loader == null) return;
        if (!settings.Manager.TryAddLoader(loader))
            Debug.Log("[EngineSceneBuilder] PICO loader already present.");

        EditorUtility.SetDirty(perBuild);
        AssetDatabase.SaveAssets();
        Debug.Log("[EngineSceneBuilder] Android XR PICO loader ensured.");
    }
}