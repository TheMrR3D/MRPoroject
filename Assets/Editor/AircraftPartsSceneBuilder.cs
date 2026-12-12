using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;
using UnityEngine.XR.Management;

/// <summary>
/// Interactive build for the aircraft: the fuselage is a static statue, every other assembly can be
/// picked up with the controller trigger, moved around while the trigger is held, and stays exactly
/// where it was let go. A pale red ghost marks the slot it came from, so the take-apart keeps its
/// "this part belongs here" reading.
///
/// Picking up is done by <see cref="ToggleGrabController"/> on each hand, acting on the
/// <see cref="PartToggleDrag"/> on the part. XRGrabInteractable is deliberately NOT used: see the
/// comment on PartToggleDrag for why its release behaviour was wrong for this demo.
///
/// Structure comes from the Blender file's collections (D:\BaiduNetdiskDownload\工具箱＋完成体\
/// 完成体.blend):
///   飞机主体            Mesh_0                                  -> the static statue
///   发动机              D-30KP-2 Turbofan Engine                -> draggable
///   发动机蒙皮          12 skin pieces + 12 rivets              -> 12 draggable, rivets ride along
///   尾部蒙皮与钉子       1 skin piece + 4 rivets                 -> 1 draggable, rivets ride along
///
/// The rivets are 1-2 mm across, so a ray can never reliably hit one. Instead of making them
/// grabbable they are re-parented to the nearest skin piece of their own collection, which is what
/// they physically belong to - the panel takes its rivets with it. That is decided by proximity in
/// Unity rather than by exporting a parent hierarchy from Blender, because the parts all share a
/// single pivot at the model origin and re-parenting during FBX export moved parts in earlier jobs.
///
/// Menu: Tools / Aircraft / One-Click Build Parts Scene
/// </summary>
public static class AircraftPartsSceneBuilder
{
    const string Dir            = "Assets/Models/Aircraft";
    const string FbxPath        = Dir + "/aircraft.fbx";
    const string ScenePath      = "Assets/Scenes/AircraftPartsDemo.unity";
    const string OriginPrefabPath = "Assets/XRI/StarterAssets/Prefabs/XR Origin (XR Rig).prefab";
    const string PicoLeftModelPath  = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U L.prefab";
    const string PicoRightModelPath = "Packages/com.unity.xr.picoxr/Assets/Resources/Controller/PICO 4U R.prefab";
    const string OutlineMaterialPath = "Assets/Materials/PartOutline.mat";
    const string GhostMaterialPath   = "Assets/Materials/GhostMarker.mat";
    const string GhostGreenMaterialPath = "Assets/Materials/GhostMarkerGreen.mat";

    const string BodyName = "Mesh_0";              // 飞机主体
    const string PinToken = "aircraft_skin_flat_pin";
    const string GroupsPath = Dir + "/groups.json";  // Blender collection membership

    // The turbofan is 19 cm across inside a 2.4 m airframe, so it has to be looked at from about
    // 0.34 m. The mesh that already ships in aircraft.fbx is 100,000 triangles - ample at that
    // distance - so nothing is swapped in for it and no test3 asset is used anywhere.
    const string EngineToken = "Turbofan";

    // The two parts the user actually has to take apart. In the source they measure 7.7 x 8.7 x
    // 8.4 mm (Mesh_0.011, 1,683,852 triangles) and 15.4 x 6.8 x 2.7 mm (Mesh_0.013, 50,714), so the
    // aircraft pipeline decimated them to 10,000 / 8,000 and capped their maps at 512 px - at 2.4 m
    // airframe scale they cover ~35 screen pixels, where none of that mattered. For a disassembly
    // task it all matters, so they get the same treatment as the turbofan: full-density copies in
    // their own package, swapped in while held.
    const string HiPartDir        = "Assets/Models/AircraftHi";
    const string HiPart011Fbx     = HiPartDir + "/part_011_hi.fbx";
    const string HiPart013Fbx     = HiPartDir + "/part_013_hi.fbx";
    const string Part011Name      = "Mesh_0.011";
    const string Part013Name      = "Mesh_0.013";

    // ---- camera push-in framing -----------------------------------------------------------
    // The head is moved to the part, never the part to the head. The skin is a ~0.6 m patch of
    // airframe and the turbofan is 0.19 m across, so the engine gets the tighter framing.
    const float SkinModeDistanceMeters   = 0.60f;
    const float EngineModeDistanceMeters = 0.34f;
    const float MinModeDistanceMeters    = 0.22f;

    // ---- settings panel -------------------------------------------------------------------
    // Deliberately generous in pixels and small in metres: the panel ends up 0.41 m wide either
    // way, but doubling the pixel count doubles the glyph resolution, which is the difference
    // between crisp Chinese labels and grey mush at arm's length.
    const float PanelWidthPixels       = 680f;
    const float PanelHeightPixels      = 600f;
    const float MenuButtonHeightPixels = 112f;
    const float MenuPixelsToMeters     = 0.0006f;   // 680 px -> 0.41 m wide
    const string PointerMaterialPath   = "Assets/Materials/MenuPointer.mat";

    // Where the panels hang, as seen from the eye: ahead and above. 1.60 m at 30 degrees =
    // 1.39 m ahead + 0.80 m up. The previous 0.60 m put the panel inside arm's length and read as
    // "in my face" in the headset; a metre further back is the comfortable pointing distance now
    // that the panel is only ever aimed at, never touched.
    const float PanelDistanceMeters   = 1.60f;
    const float PanelElevationDegrees = 30f;

    // ---- tool drawer, to the right of the settings panel -----------------------------------
    // The seven hand tools are the ones the toolbox package already ships (工具箱.blend, pruned to
    // 152,996 triangles). Their FBX node names are Mesh_0.001 .. Mesh_0.007; Mesh_0 is the box
    // itself and is not part of the drawer.
    const string ToolboxDir   = "Assets/Models/Toolbox";
    const string ToolboxFbx   = ToolboxDir + "/toolbox.fbx";
    const string ToolSocketName = "ToolSocket";
    const float ToolPanelWidthPixels  = 420f;
    const float ToolRowHeightPixels   = 88f;
    const float ToolRowGapPixels      = 8f;
    const float ToolPanelGapPixels    = 26f;     // clear space between the two panels
    const float ToolListTopPadding    = 7f;

    // The drawer header is the one blue thing on the panels on purpose: at 2 m it is a 7 degree
    // wide tab next to a wall of dark grey, and "I did not see the tool menu" is exactly how that
    // goes wrong.
    static readonly Color ToolToggleColor = new Color(0.24f, 0.42f, 0.58f, 0.98f);
    // The "put the tool down" button: brown so it reads as a different action than the drawer tab.
    static readonly Color ToolDropColor = new Color(0.52f, 0.30f, 0.16f, 0.98f);
    const float ToolDropWidthPixels = 132f;
    const float ToolDropGapPixels = 10f;

    // The driver stays in row 1: it is the only tool that can undo a fastener, and the tutorial
    // names that row. Meshes are listed in the SAME order as the labels below - row i is mesh[i] -
    // so the two lists must always be edited together, and the labels follow what the models are
    // rather than what they are called in the FBX.
    static readonly string[] ToolMeshNames =
    {
        "Mesh_0.001", "Mesh_0.006", "Mesh_0.002", "Mesh_0.003",
        "Mesh_0.004", "Mesh_0.005", "Mesh_0.007",
    };

    // Row label for each mesh above, in the same order: what the drawer says, what the panel header
    // shows once the tool is in the hand, and what the log prints. Names confirmed against the
    // models in the headset, row by row - this is the mapping, not a guess from the mesh names.
    static readonly string[] ToolLabels =
    {
        "一字解刀", "开口扳手", "斜口钳", "力矩扳手",
        "套筒扳手", "内六角扳手", "锤头",
    };

    // Slot in the rack that undoes the fasteners. The flat-blade driver, first row of the drawer:
    // it is the tool a rivet-sized pin actually takes, and it is the one the tutorial names.
    const int DriverToolIndex = 0;

    // The guidance strip under the settings panel: one or two short lines, wide as the panel.
    const float TutorialPanelHeightPixels = 132f;
    const float TutorialPanelGapPixels    = 16f;
    const float TutorialTextPixels        = 38f;

    // Chinese labels need a CJK font; Unity's built-in font has no Chinese glyphs. Copied on the
    // first build so the panel does not come out as a row of empty boxes.
    const string UiFontPath   = "Assets/UI/Fonts/simhei.ttf";
    const string UiFontSource = @"C:\Windows\Fonts\simhei.ttf";

    // 2.4 m = the previous 1.6 m length scaled up by 1.5. The distance is now measured to the
    // bounds CENTRE by AircraftSpawn, so it means what it says; 0.9 m plus the 0.3 m standoff is
    // as close as the airframe can sit without half of it ending up next to the user's ear.
    const float TargetLengthMeters   = 2.4f;
    const float SpawnDistanceMeters  = 0.9f;
    const float SnapDistance         = 0.15f;      // same as test3
    const float MinColliderSize      = 0.02f;      // 2 cm floor so a 9 mm part can still be aimed at

    // Poke-grab radius around the hand. The skin mode frames the panels from 0.6 m, so the ray is
    // the main tool; this only catches the case where the user reaches out and touches a part that
    // is edge-on to the ray and therefore impossible to aim at.
    const float GrabSnapRadiusMeters = 0.12f;

    [MenuItem("Tools/Aircraft/One-Click Build Parts Scene")]
    public static void BuildScene()
    {
        Debug.Log("[AircraftParts] ====== SCENE BUILD START ======");

        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach (var file in Directory.GetFiles(Dir))
        {
            if (file.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)) continue;
            AssetDatabase.ImportAsset(file.Replace('\\', '/'),
                ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }
        AssetDatabase.SaveAssets();
        ModelSetup.Apply(Dir, FbxPath);
        // Same texture/material wiring for the held-part package (4K maps, packed metallic-
        // smoothness per material). Materials there are named Hi_* so they cannot be confused with
        // the 512 px set the airframe uses.
        ModelSetup.Apply(HiPartDir, HiPart011Fbx);
        ModelSetup.Apply(HiPartDir, HiPart013Fbx);

        // The seven tools in the drawer come from the toolbox package. Its materials are extracted
        // and wired the same way, otherwise the held tool arrives untextured - the FBX ships with
        // base/normal/metallic-smoothness maps per material and only ModelSetup binds them.
        AssetDatabase.ImportAsset(ToolboxFbx,
            ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        ModelSetup.Apply(ToolboxDir, ToolboxFbx);

        var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (modelAsset == null)
            throw new InvalidOperationException("[AircraftParts] model not found: " + FbxPath);

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        scene.name = "AircraftPartsDemo";

        var originPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(OriginPrefabPath);
        if (originPrefab == null)
            throw new InvalidOperationException("[AircraftParts] XR Origin prefab missing");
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

        BuildAssembly(modelAsset, origin);
        EnsureAndroidPicoLoader();

        if (!Directory.Exists("Assets/Scenes")) AssetDatabase.CreateFolder("Assets", "Scenes");
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

        Debug.Log("[AircraftParts] ====== SCENE READY: " + ScenePath + " ======");
    }

    static void BuildAssembly(GameObject modelAsset, GameObject origin)
    {
        var outlineMat = CreateOrLoadMaterial(OutlineMaterialPath, "EngineDemo/PartOutline");
        var ghostMat = CreateOrLoadMaterial(GhostMaterialPath, "EngineDemo/GhostMarker");
        outlineMat.SetFloat("_OutlineWidth", 0.001f);
        EditorUtility.SetDirty(outlineMat);

        // Same marker, green: the colour the ghost switches to while the part is in the hand, so
        // the user reads "drop it here" instead of just "the slot is empty".
        var ghostActiveMat = CreateOrLoadMaterial(GhostGreenMaterialPath, "EngineDemo/GhostMarker");
        ghostActiveMat.SetColor("_Color", new Color(0.35f, 1f, 0.45f, 0.30f));
        EditorUtility.SetDirty(ghostActiveMat);

        var root = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset);
        PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely,
                                           InteractionMode.AutomatedAction);
        root.name = "Aircraft";
        root.transform.position = new Vector3(0f, 1.1f, -1.6f);
        root.transform.rotation = Quaternion.identity;

        // ---- classify the flat FBX children ------------------------------------------------
        var parts = new List<Transform>();
        var pins = new List<Transform>();
        Transform body = null;

        foreach (Transform child in root.transform)
        {
            if (child.GetComponentInChildren<MeshRenderer>(true) == null) continue;
            if (child.name == BodyName) { body = child; continue; }
            if (child.name.IndexOf(PinToken, StringComparison.OrdinalIgnoreCase) >= 0) pins.Add(child);
            else parts.Add(child);
        }

        if (body == null)
            throw new InvalidOperationException(
                "[AircraftParts] fuselage (" + BodyName + ") not found - refusing to build.");
        Debug.Log($"[AircraftParts] classified: body=1, parts={parts.Count}, pins={pins.Count}");

        // ---- rivets ride along with a panel of their OWN assembly --------------------------
        // Proximity alone is not enough: all 16 rivets sit inside one 2 cm cluster, so the nearest
        // part is the same one for every rivet (it picked the tail skin for all of them). The
        // Blender collections say which assembly each rivet belongs to, so the candidates are
        // limited to the rivet's own group and proximity only breaks ties inside it.
        var groupOf = LoadGroupMap();
        int rehomed = 0;
        foreach (var pin in pins)
        {
            groupOf.TryGetValue(pin.name, out string pinGroup);

            var candidates = pinGroup == null
                ? parts
                : parts.Where(p => groupOf.TryGetValue(p.name, out var g) && g == pinGroup).ToList();
            if (candidates.Count == 0) candidates = parts;

            Vector3 pinCentre = RendererCentre(pin);
            Transform best = null;
            float bestDist = float.MaxValue;
            foreach (var candidate in candidates)
            {
                float d = Vector3.Distance(pinCentre, RendererCentre(candidate));
                if (d < bestDist) { bestDist = d; best = candidate; }
            }
            if (best == null) continue;
            pin.SetParent(best, true);          // keep world pose
            rehomed++;
            Debug.Log($"[AircraftParts] rivet {pin.name} -> {best.name} " +
                      $"({bestDist * 1000f:F0} mm, group={pinGroup ?? "?"}, {candidates.Count} candidate(s))");
        }
        Debug.Log($"[AircraftParts] {rehomed}/{pins.Count} rivet(s) re-parented onto their panel");

        // ---- the fuselage: a statue. No collider, no grab, no outline. --------------------
        var bodyRenderers = body.GetComponentsInChildren<MeshRenderer>(true).Length;
        Debug.Log($"[AircraftParts] fuselage left static: {bodyRenderers} renderer(s)");

        // ---- dense packages, and only for what needs one ---------------------------------
        // Nothing is presented in front of the head any more. Close-ups are reached by pushing
        // the camera in (AircraftViewMode), so the turbofan is simply looked at where it sits -
        // it is already 100,000 triangles in aircraft.fbx and no copy adds anything at 0.34 m.
        // The two 8 mm / 15 mm working parts ARE decimated in the airframe (10,000 / 8,000
        // triangles, 512 px maps), so those two do get a full-density package - swapped in
        // place, from 完成体.blend, never from test3.
        Transform hi011 = SpawnHighDetail(HiPart011Fbx, "Part011_HighDetail");
        Transform hi013 = SpawnHighDetail(HiPart013Fbx, "Part013_HighDetail");

        var skinDraggables   = new List<PartToggleDrag>();
        var engineDraggables = new List<PartToggleDrag>();
        var skinParts      = new List<Transform>();
        var engineParts    = new List<Transform>();
        var skinFocusParts = new List<Transform>();
        var detailSwaps    = new List<InPlaceLodSwap>();

        // ---- everything else: trigger drag + outline + ghost marker -----------------------
        foreach (var part in parts)
        {
            var outline = AttachOutline(part, outlineMat);
            ConfigureBody(part.gameObject, 0.5f);

            Bounds local = LocalBoundsIn(part.gameObject, part.gameObject);

            Vector3 size = local.size;
            size.x = Mathf.Max(size.x, MinColliderSize);
            size.y = Mathf.Max(size.y, MinColliderSize);
            size.z = Mathf.Max(size.z, MinColliderSize);

            var col = part.gameObject.AddComponent<BoxCollider>();
            col.center = local.center;
            col.size = size;

            var pi = part.gameObject.AddComponent<PartInteraction>();
            pi.outline = outline;
            pi.returnHome = true;
            pi.homeAnchor = body;
            pi.ghost = AttachGhost(body, part, ghostMat);
            pi.ghostActiveMaterial = ghostActiveMat;
            pi.snapDistance = SnapDistance;

            // The grab itself. No XRGrabInteractable any more: the part is driven straight from the
            // hand by PartToggleDrag, so it rides the hand exactly and simply stays where it is when
            // the trigger is let go (see the class comment there for the reasoning).
            var drag = part.gameObject.AddComponent<PartToggleDrag>();
            drag.interaction = pi;

            // Which take-apart the part belongs to. The turbofan is a mode of its own; every other
            // assembly is panel/skin work. Picking up is OFF in overview, which is what "the outside
            // can only be looked at" needs, and the mode switch turns it on.
            bool isEngine = part.name.IndexOf(EngineToken, StringComparison.OrdinalIgnoreCase) >= 0;
            if (isEngine) { engineParts.Add(part); engineDraggables.Add(drag); }
            else
            {
                skinParts.Add(part);
                skinDraggables.Add(drag);

                // Only the skin around the engine drives the framing. The tail panel sits ~2 m
                // away; folding it into the bounds would pull the camera back until every detail
                // is gone again. It stays grabbable, it just does not get to frame the shot.
                groupOf.TryGetValue(part.name, out string skinGroup);
                bool isTail = skinGroup != null &&
                              skinGroup.IndexOf("尾部", StringComparison.Ordinal) >= 0;
                if (!isTail) skinFocusParts.Add(part);
            }

            // Only the two working parts get a dense copy, and it is swapped in place - the detail
            // appears where the part actually sits, not floating in front of the face.
            Transform hi = part.name == Part011Name ? hi011
                         : part.name == Part013Name ? hi013
                         : null;
            if (hi != null)
            {
                var swap = part.gameObject.AddComponent<InPlaceLodSwap>();
                swap.inPlace = part;
                swap.highDetail = hi;
                detailSwaps.Add(swap);
                Debug.Log($"[AircraftParts] in-place detail swap wired: '{part.name}' <-> '{hi.name}'");
            }

            long tris = part.GetComponentsInChildren<MeshFilter>(true)
                            .Where(m => m.sharedMesh != null)
                            .Sum(m => (long)m.sharedMesh.triangles.Length / 3);
            Debug.Log($"[AircraftParts] draggable: {part.name} tris={tris} " +
                      $"collider={size} pivot={local.center} children={part.childCount}");
        }

        // ---- the settings panel on the right, and the mode switcher behind it ---------------
        // No more cycling views on the B button: the user picks a take-apart from the panel and
        // the camera is pushed in to it, so the detail they see is the part in its own place.
        var head = FindChild(origin.transform, "Main Camera");
        if (head == null) head = FindChild(origin.transform, "Camera");
        if (head == null)
        {
            var camComponent = origin.GetComponentInChildren<Camera>(true);
            if (camComponent != null) head = camComponent.transform;
        }
        var leftHand = FindChild(origin.transform, "Left Controller");
        var rightHand = FindRightHand(origin.transform);

        // Both triggers grab. Each hand gets its own controller component with its own held part, so
        // the two can pull two panels off at once and never fight over one.
        AttachGrabController(leftHand, XRNode.LeftHand);
        AttachGrabController(rightHand, XRNode.RightHand);

        var view = BuildViewMode(origin, skinFocusParts, engineParts, skinDraggables, engineDraggables,
                                 detailSwaps);
        CreateMenu(view, head, rightHand, origin.transform);

        // AircraftSpawn, not EngineSpawnInFront: every part shares one pivot at the model origin, so
        // placing that pivot at a distance put the visible aircraft somewhere else (out of MR
        // range). AircraftSpawn measures from the rendered bounds centre instead.
        var spawn = root.AddComponent<AircraftSpawn>();
        spawn.targetLengthMeters = TargetLengthMeters;
        spawn.distanceMeters = SpawnDistanceMeters;
        spawn.heightOffsetMeters = -0.15f;
        // Side-on presentation: this airframe reads best along its length, and nose-on hides both
        // wings behind the fuselage at this scale.
        spawn.yawOffsetDegrees = 90f;

        Debug.Log($"[AircraftParts] assembly built: {parts.Count} draggable part(s), " +
                  $"spawn {SpawnDistanceMeters} m away, normalized to {TargetLengthMeters} m");
    }

    /// <summary>
    /// Builds the mode switcher: overview / skin take-apart / turbofan take-apart. It owns the
    /// camera push-in and which parts are grabbable in each state.
    /// </summary>
    static AircraftViewMode BuildViewMode(GameObject origin,
                                          List<Transform> skinFocusParts, List<Transform> engineParts,
                                          List<PartToggleDrag> skinDraggables,
                                          List<PartToggleDrag> engineDraggables,
                                          List<InPlaceLodSwap> detailSwaps)
    {
        var go = new GameObject("AircraftModes");
        var view = go.AddComponent<AircraftViewMode>();

        view.xrOrigin = origin.transform;
        view.skinTargets = skinFocusParts.ToArray();
        view.engineTargets = engineParts.ToArray();
        view.skinDraggables = skinDraggables.ToArray();
        view.engineDraggables = engineDraggables.ToArray();
        view.skinDetailSwaps = detailSwaps.ToArray();

        view.skinDistanceMeters = SkinModeDistanceMeters;
        view.engineDistanceMeters = EngineModeDistanceMeters;
        view.minDistanceMeters = MinModeDistanceMeters;

        Debug.Log($"[AircraftParts] view modes: skin={skinDraggables.Count} pickable " +
                  $"({skinFocusParts.Count} used for framing), " +
                  $"engine={engineParts.Count} / {engineDraggables.Count}, " +
                  $"{detailSwaps.Count} in-place detail swap(s)");
        return view;
    }

    /// <summary>
    /// The panel that sits on the user's right: the two take-aparts plus a way back to the
    /// overview. Nothing is grabbable in the overview state, so the outside can only be looked at.
    /// </summary>
    static AircraftMenu CreateMenu(AircraftViewMode view, Transform head, Transform ray,
                                   Transform trackingOrigin)
    {
        var font = LoadUiFont();

        var canvasGo = new GameObject("AircraftMenu",
            typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 20;

        var rt = (RectTransform)canvasGo.transform;
        rt.sizeDelta = new Vector2(PanelWidthPixels, PanelHeightPixels);
        rt.localScale = Vector3.one * MenuPixelsToMeters;

        CreatePanelImage(rt, "Panel", new Vector2(PanelWidthPixels, PanelHeightPixels), Vector2.zero,
                         new Color(0.05f, 0.07f, 0.09f, 0.92f));
        CreatePanelText(rt, "Title", "飞机拆装", font, 56,
                        new Vector2(PanelWidthPixels - 80f, 88f), new Vector2(0f, 232f), Color.white);

        var menu = canvasGo.AddComponent<AircraftMenu>();
        menu.head = head;
        menu.rayOrigin = ray;
        menu.trackingOrigin = trackingOrigin;
        menu.viewMode = view;
        menu.entries = new[]
        {
            CreateMenuButton(rt, font, "发电机拆装", new Vector2(0f, 96f), AircraftMode.EngineDisassembly),
            CreateMenuButton(rt, font, "开始蒙皮拆装", new Vector2(0f, -48f), AircraftMode.SkinDisassembly),
            CreateMenuButton(rt, font, "返回总览", new Vector2(0f, -192f), AircraftMode.Overview),
        };
        menu.pointer = CreateMenuPointer();

        // The tool drawer hangs off the same canvas, to the right of the buttons. Being a child is
        // what makes it follow the panel through placement, re-anchoring and the drift lock without
        // a second copy of that logic.
        EnsureToolPanel(menu, ray, trackingOrigin);

        Debug.Log($"[AircraftParts] settings panel: {PanelWidthPixels}x{PanelHeightPixels} px at " +
                  $"{MenuPixelsToMeters} m/px, aim ray from '{(ray != null ? ray.name : "none")}'");
        return menu;
    }

    /// <summary>
    /// Builds (or re-wires) the tool drawer: the header button plus the seven tool rows, and the rack
    /// on the right controller that the rows hand their tool to. Idempotent, because the base scene
    /// already contains it once this has run and the test1.2 step opens that scene again.
    /// </summary>
    static AircraftToolMenu EnsureToolPanel(AircraftMenu menu, Transform ray, Transform trackingOrigin)
    {
        if (menu == null) return null;

        var font = LoadUiFont();
        var rack = EnsureToolRack(ray);
        var menuRt = (RectTransform)menu.transform;

        var existing = menu.GetComponentInChildren<AircraftToolMenu>(true);
        if (existing != null)
        {
            existing.rayOrigin = ray;
            existing.trackingOrigin = trackingOrigin;
            existing.rack = rack;
            // Keeps a scene built before the accent colour existed from coming back with a header
            // that blends into the settings panel.
            if (existing.toggleBackground != null) existing.toggleBackground.color = ToolToggleColor;
            EditorUtility.SetDirty(existing);
            if (existing.toggleBackground != null) EditorUtility.SetDirty(existing.toggleBackground);

            // Row captions come from ToolLabels, so a scene built when they still read "工具 1"
            // picks up the real tool names without being rebuilt from scratch.
            if (existing.rows != null)
            {
                for (int i = 0; i < existing.rows.Length && i < ToolLabels.Length; i++)
                {
                    var row = existing.rows[i];
                    if (row == null || row.label == null) continue;
                    row.label.text = ToolLabels[i];
                    EditorUtility.SetDirty(row.label);
                }
            }

            // Scenes built before the drop button existed get it here instead of being rebuilt.
            LayoutHeaderWithDropButton(existing, (RectTransform)existing.transform, font,
                                       PanelHeightPixels * 0.5f - MenuButtonHeightPixels * 0.5f);
            return existing;
        }

        var panelGo = new GameObject("ToolPanel", typeof(RectTransform));
        var panelRt = (RectTransform)panelGo.transform;
        panelRt.SetParent(menuRt, false);
        panelRt.sizeDelta = new Vector2(ToolPanelWidthPixels, PanelHeightPixels);
        panelRt.anchoredPosition = new Vector2(
            PanelWidthPixels * 0.5f + ToolPanelGapPixels + ToolPanelWidthPixels * 0.5f, 0f);

        // Header sits on the same line as the settings title: top edge of the canvas, one button tall.
        // Its backing is only as tall as the button, so a closed drawer reads as one tab beside the
        // settings panel instead of an empty 0.36 m board.
        float toggleY = PanelHeightPixels * 0.5f - MenuButtonHeightPixels * 0.5f;
        CreatePanelImage(panelRt, "Background",
                         new Vector2(ToolPanelWidthPixels, MenuButtonHeightPixels),
                         new Vector2(0f, toggleY), new Color(0.05f, 0.07f, 0.09f, 0.92f));

        var toggleGo = new GameObject("Toggle", typeof(RectTransform), typeof(Image));
        var toggleRt = (RectTransform)toggleGo.transform;
        toggleRt.SetParent(panelRt, false);
        toggleRt.sizeDelta = new Vector2(ToolPanelWidthPixels - 24f, MenuButtonHeightPixels);
        toggleRt.anchoredPosition = new Vector2(0f, toggleY);

        var toggleImage = toggleGo.GetComponent<Image>();
        toggleImage.color = ToolToggleColor;
        toggleImage.raycastTarget = false;

        var toggleText = CreatePanelText(toggleRt, "Label", "工具", font, 48,
                                         new Vector2(toggleRt.sizeDelta.x - 24f,
                                                     MenuButtonHeightPixels - 16f),
                                         Vector2.zero, Color.white);

        var toggleBox = toggleGo.AddComponent<BoxCollider>();
        toggleBox.center = Vector3.zero;
        toggleBox.size = new Vector3(toggleRt.sizeDelta.x, toggleRt.sizeDelta.y, 48f);

        // The dropdown hangs under the header, top-aligned: seven rows, an 8 px gap and a 7 px
        // border, so a full drawer is 686 px tall - it runs below the settings panel on purpose,
        // there is nothing behind it at 2 m.
        float spacing = ToolRowHeightPixels + ToolRowGapPixels;
        float listHeight = spacing * ToolMeshNames.Length + ToolListTopPadding * 2f;
        float listTop = toggleY - MenuButtonHeightPixels * 0.5f - 12f;

        var listGo = new GameObject("List", typeof(RectTransform), typeof(Image));
        var listRt = (RectTransform)listGo.transform;
        listRt.SetParent(panelRt, false);
        listRt.sizeDelta = new Vector2(ToolPanelWidthPixels - 14f, listHeight);
        listRt.anchoredPosition = new Vector2(0f, listTop - listHeight * 0.5f);

        var listImage = listGo.GetComponent<Image>();
        listImage.color = new Color(0.09f, 0.12f, 0.16f, 0.95f);
        listImage.raycastTarget = false;

        var rows = new List<AircraftToolMenu.Row>();
        for (int i = 0; i < ToolMeshNames.Length; i++)
        {
            float rowY = listHeight * 0.5f - ToolListTopPadding
                         - (ToolRowHeightPixels + ToolRowGapPixels) * 0.5f - i * spacing;
            rows.Add(CreateToolRow(listRt, font, ToolLabels[i], new Vector2(0f, rowY), i));
        }

        var toolMenu = panelGo.AddComponent<AircraftToolMenu>();
        toolMenu.rayOrigin = ray;
        toolMenu.trackingOrigin = trackingOrigin;
        toolMenu.rack = rack;
        toolMenu.toggleHitBox = toggleBox;
        toolMenu.toggleBackground = toggleImage;
        toolMenu.toggleLabel = toggleText;
        toolMenu.listRoot = listGo;
        toolMenu.rows = rows.ToArray();
        toolMenu.pointer = CreatePointer("ToolPointer");
        toolMenu.startOpen = false;
        listGo.SetActive(false);
        LayoutHeaderWithDropButton(toolMenu, panelRt, font, toggleY);
        EditorUtility.SetDirty(toolMenu);

        int mounted = rack != null && rack.tools != null ? rack.tools.Length : 0;
        Debug.Log($"[AircraftParts] tool drawer: {rows.Count} row(s) at " +
                  $"{ToolPanelWidthPixels}x{PanelHeightPixels} px beside the settings panel, " +
                  $"{mounted} tool(s) mounted on '{(ray != null ? ray.name : "no hand")}'");
        return toolMenu;
    }

    /// <summary>
    /// Adds (or re-fits) the drawer's "put the tool down" button on a scene that was not built by
    /// this class. The 2.x lesson scenes inherit their tool drawer from the 1.3 scene, so the button
    /// has to be laid out from there instead of waiting for a rebuild of the base scene.
    /// </summary>
    public static void EnsureDropToolButton(AircraftToolMenu menu)
    {
        if (menu == null) return;

        LayoutHeaderWithDropButton(menu, (RectTransform)menu.transform, LoadUiFont(),
                                   PanelHeightPixels * 0.5f - MenuButtonHeightPixels * 0.5f);
        Debug.Log($"[AircraftParts] drop-tool button laid out on '{menu.name}': " +
                  $"hitBox={(menu.dropHitBox != null ? menu.dropHitBox.name : "MISSING")}");
    }

    /// <summary>
    /// Splits the drawer's header line into the tab on the left and a "put the tool down" button on
    /// the right. Idempotent: the button is reused when the scene already carries one, so an older
    /// scene picks it up without being rebuilt.
    /// </summary>
    static void LayoutHeaderWithDropButton(AircraftToolMenu menu, RectTransform panelRt,
                                           Font font, float toggleY)
    {
        if (menu == null || panelRt == null) return;

        const string dropName = "DropTool";
        float contentWidth = ToolPanelWidthPixels - 24f;
        float toggleWidth = contentWidth - ToolDropWidthPixels - ToolDropGapPixels;
        float toggleX = -contentWidth * 0.5f + toggleWidth * 0.5f;
        float dropX = contentWidth * 0.5f - ToolDropWidthPixels * 0.5f;

        if (menu.toggleBackground != null)
        {
            var rt = (RectTransform)menu.toggleBackground.transform;
            rt.sizeDelta = new Vector2(toggleWidth, MenuButtonHeightPixels);
            rt.anchoredPosition = new Vector2(toggleX, toggleY);
            menu.toggleBackground.color = ToolToggleColor;
            EditorUtility.SetDirty(menu.toggleBackground);
        }

        if (menu.toggleLabel != null)
        {
            var rt = (RectTransform)menu.toggleLabel.transform;
            rt.sizeDelta = new Vector2(toggleWidth - 24f, MenuButtonHeightPixels - 16f);
            EditorUtility.SetDirty(menu.toggleLabel);
        }

        if (menu.toggleHitBox is BoxCollider toggleBox)
        {
            toggleBox.center = Vector3.zero;
            toggleBox.size = new Vector3(toggleWidth, MenuButtonHeightPixels, 48f);
            EditorUtility.SetDirty(toggleBox);
        }

        var existing = panelRt.Find(dropName);
        GameObject go;
        if (existing != null)
        {
            go = existing.gameObject;
        }
        else
        {
            go = new GameObject(dropName, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(panelRt, false);
        }

        var dropRt = (RectTransform)go.transform;
        dropRt.sizeDelta = new Vector2(ToolDropWidthPixels, MenuButtonHeightPixels);
        dropRt.anchoredPosition = new Vector2(dropX, toggleY);

        var dropImage = go.GetComponent<Image>();
        if (dropImage == null) dropImage = go.AddComponent<Image>();
        dropImage.color = ToolDropColor;
        dropImage.raycastTarget = false;

        var label = go.GetComponentInChildren<Text>(true);
        if (label == null)
        {
            label = CreatePanelText(dropRt, "Label", menu.dropText, font, 40,
                                    new Vector2(ToolDropWidthPixels - 16f, MenuButtonHeightPixels - 16f),
                                    Vector2.zero, Color.white);
        }
        label.text = menu.dropText;

        var box = go.GetComponent<BoxCollider>();
        if (box == null) box = go.AddComponent<BoxCollider>();
        box.center = Vector3.zero;
        box.size = new Vector3(ToolDropWidthPixels, MenuButtonHeightPixels, 48f);

        menu.dropHitBox = box;
        menu.dropBackground = dropImage;
        menu.dropLabel = label;

        EditorUtility.SetDirty(go);
        EditorUtility.SetDirty(box);
        EditorUtility.SetDirty(dropImage);
        EditorUtility.SetDirty(label);
        EditorUtility.SetDirty(menu);
    }

    static AircraftToolMenu.Row CreateToolRow(RectTransform parent, Font font, string label,
                                              Vector2 position, int toolIndex)
    {
        var go = new GameObject("Tool_" + (toolIndex + 1), typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.sizeDelta = new Vector2(ToolPanelWidthPixels - 40f, ToolRowHeightPixels);
        rt.anchoredPosition = position;

        var image = go.GetComponent<Image>();
        image.color = new Color(0.16f, 0.20f, 0.26f, 0.96f);
        image.raycastTarget = false;

        var text = CreatePanelText(rt, "Label", label, font, 44,
                                   new Vector2(rt.sizeDelta.x - 20f, rt.sizeDelta.y - 12f),
                                   Vector2.zero, Color.white);

        // Collider, not raycastTarget: same reason as the settings buttons.
        var box = go.AddComponent<BoxCollider>();
        box.center = Vector3.zero;
        box.size = new Vector3(rt.sizeDelta.x, rt.sizeDelta.y, 48f);

        return new AircraftToolMenu.Row
        {
            toolIndex = toolIndex,
            hitBox = box,
            background = image,
            label = text,
        };
    }

    /// <summary>
    /// Mounts the seven toolbox tools on the right controller, one wrapper each, all hidden. The
    /// fitting itself happens at run time in <see cref="ToolRack"/>: the FBX leaves every tool at
    /// the offset it had in the Blender drawer, and the grip that looks right is a matter of taste
    /// (gripEuler / gripPushMeters), so it is tunable in the Inspector instead of baked in here.
    /// </summary>
    static ToolRack EnsureToolRack(Transform rightHand)
    {
        if (rightHand == null)
        {
            Debug.LogWarning("[AircraftParts] no right controller - the tool drawer cannot hand " +
                             "anything over. The panel is still built.");
            return null;
        }

        var socket = FindChild(rightHand, ToolSocketName);
        if (socket == null)
        {
            var socketGo = new GameObject(ToolSocketName);
            socket = socketGo.transform;
            socket.SetParent(rightHand, false);
            // Just below and ahead of the controller pose: roughly where a fist closes around a
            // handle, not where the pointer tip is.
            socket.localPosition = new Vector3(0f, -0.02f, 0.05f);
            socket.localRotation = Quaternion.identity;
            socket.localScale = Vector3.one;
        }

        var rack = socket.GetComponent<ToolRack>();
        if (rack == null) rack = socket.gameObject.AddComponent<ToolRack>();
        rack.socket = socket;

        if (rack.tools != null && rack.tools.Length > 0)
        {
            // Rack already mounted. The order is part of the demo - the drawer reads top to bottom
            // and the tutorial names row 1 - so it is re-derived from the meshes inside each
            // wrapper rather than trusting the saved array. A scene built with the old order keeps
            // its seven models and simply gets re-ordered and re-labelled.
            if (TryReorderTools(rack, out int matched))
            {
                for (int i = 0; i < rack.tools.Length && i < ToolLabels.Length; i++)
                {
                    if (rack.tools[i] == null) continue;
                    rack.tools[i].label = ToolLabels[i];
                }
                EditorUtility.SetDirty(rack);
                Debug.Log($"[AircraftParts] tool rack ordered {matched} tool(s): " +
                          string.Join(" / ", ToolLabels));
                return rack;
            }

            // Wrappers could not be identified (renamed by hand, say): drop them and mount again.
            Debug.LogWarning("[AircraftParts] tool wrappers do not match the mesh list - " +
                             "remounting all seven tools");
            foreach (var stale in rack.tools)
                if (stale != null && stale.root != null)
                    UnityEngine.Object.DestroyImmediate(stale.root.gameObject);
            rack.tools = new ToolRack.Tool[0];
        }

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ToolboxFbx);
        if (prefab == null)
        {
            Debug.LogWarning("[AircraftParts] tool models missing at " + ToolboxFbx +
                             " - the drawer will be empty.");
            return rack;
        }

        // Instantiated and unpacked at the scene root on purpose: the socket lives inside the XR
        // Origin prefab instance, and unpacking a prefab that was nested under another prefab
        // instance is exactly the kind of edit Unity refuses. The meshes are re-parented into the
        // socket afterwards, which is a plain "added GameObject" override the rig already carries
        // for its grab controller.
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely,
                                           InteractionMode.AutomatedAction);

        var tools = new List<ToolRack.Tool>();
        foreach (var meshName in ToolMeshNames)
        {
            var mesh = FindChild(instance.transform, meshName);
            if (mesh == null)
            {
                Debug.LogWarning($"[AircraftParts] {meshName} not found in {ToolboxFbx} - " +
                                 "that row stays empty.");
                continue;
            }

            // A wrapper per tool, so the measured grip pose is a single rigid transform on top of
            // whatever local pose the FBX gave the mesh.
            var wrapper = new GameObject("Tool_" + (tools.Count + 1));
            var wrapperRt = wrapper.transform;
            wrapperRt.SetParent(socket, false);
            wrapperRt.localPosition = Vector3.zero;
            wrapperRt.localRotation = Quaternion.identity;
            wrapperRt.localScale = Vector3.one;

            mesh.SetParent(wrapperRt, true);          // keep the pose the export gave it
            wrapper.SetActive(false);

            tools.Add(new ToolRack.Tool
            {
                label = tools.Count < ToolLabels.Length ? ToolLabels[tools.Count] : meshName,
                root = wrapperRt,
            });
        }

        // Only the shells were needed; the FBX root is empty after the re-parenting above.
        UnityEngine.Object.DestroyImmediate(instance);
        rack.tools = tools.ToArray();
        EditorUtility.SetDirty(rack);

        Debug.Log($"[AircraftParts] tool rack: {tools.Count}/{ToolMeshNames.Length} tool(s) " +
                  $"hanging under '{rightHand.name}/{ToolSocketName}'");
        return rack;
    }

    /// <summary>
    /// Rebuilds the rack's tool array in <see cref="ToolMeshNames"/> order by looking at which mesh
    /// each wrapper actually contains. Returns false when a wrapper cannot be identified, which
    /// sends the caller down the remount path instead of shipping a drawer whose labels and models
    /// disagree.
    /// </summary>
    static bool TryReorderTools(ToolRack rack, out int matched)
    {
        matched = 0;
        if (rack == null || rack.tools == null) return false;

        var ordered = new List<ToolRack.Tool>();
        var used = new HashSet<ToolRack.Tool>();

        for (int i = 0; i < ToolMeshNames.Length; i++)
        {
            ToolRack.Tool found = null;
            foreach (var tool in rack.tools)
            {
                if (tool == null || tool.root == null) continue;
                if (used.Contains(tool)) continue;
                if (!ContainsMeshName(tool.root, ToolMeshNames[i])) continue;
                found = tool;
                break;
            }

            if (found == null) return false;
            used.Add(found);
            ordered.Add(found);
        }

        rack.tools = ordered.ToArray();
        matched = ordered.Count;
        return true;
    }

    static bool ContainsMeshName(Transform root, string meshName)
    {
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == meshName) return true;
        return false;
    }

    /// <summary>
    /// Hangs both panels ahead of the eye and a little above it, and makes sure the tool drawer is
    /// in the scene. Shared by the test1.2 build and by the drawer refresh below, so the two paths
    /// can never disagree about where the panels sit.
    /// </summary>
    static void ApplyPanelPlacement(AircraftMenu menu)
    {
        if (menu == null) return;

        float radians = PanelElevationDegrees * Mathf.Deg2Rad;
        float ahead = PanelDistanceMeters * Mathf.Cos(radians);
        float up = PanelDistanceMeters * Mathf.Sin(radians);

        menu.followHead = false;
        menu.fixedDistanceMeters = ahead;
        menu.fixedHeightMeters = up;
        // Pinned for good: hung once over the spot the user started from and never moved again, no
        // matter which subject is picked. The subject switches teleport the rig to the part, so the
        // panels stay behind at the launch spot by design - that is what "always in the same place"
        // means once the camera is allowed to travel.
        menu.reanchorOnModeChange = false;
        EditorUtility.SetDirty(menu);

        // The drawer rides on the settings panel, so it is normally already in the scene. A scene
        // saved before it existed would not have it - ensure instead of shipping a build where the
        // tools are simply missing.
        var panel = EnsureToolPanel(menu, menu.rayOrigin, menu.trackingOrigin);
        var tutorial = EnsureTutorialPanel(menu, panel);

        Debug.Log($"[AircraftParts] panels hung {ahead:F2} m ahead + {up:F2} m up = " +
                  $"{PanelDistanceMeters:F2} m at {PanelElevationDegrees:F0} deg from the eye; " +
                  $"drawer rows={(panel != null ? panel.rows?.Length ?? 0 : 0)}, " +
                  $"tools={(panel != null && panel.rack != null ? panel.rack.tools?.Length ?? 0 : 0)}, " +
                  $"tutorial={(tutorial != null ? "wired" : "MISSING")}");
    }

    /// <summary>
    /// The guidance strip under the settings panel: one line of text saying what to do next. It is
    /// a child of the menu canvas so it inherits the panel's placement, drift lock and mode
    /// behaviour instead of duplicating them, and its own <see cref="Text"/> is what
    /// <see cref="AircraftTutorial"/> rewrites at run time.
    /// </summary>
    static AircraftTutorial EnsureTutorialPanel(AircraftMenu menu, AircraftToolMenu toolPanel)
    {
        if (menu == null) return null;

        var view = UnityEngine.Object.FindAnyObjectByType<AircraftViewMode>();
        var rack = toolPanel != null ? toolPanel.rack : null;

        var existing = menu.GetComponentInChildren<AircraftTutorial>(true);
        if (existing != null)
        {
            existing.view = view;
            existing.rack = rack;
            existing.driverToolIndex = DriverToolIndex;
            EditorUtility.SetDirty(existing);
            return existing;
        }

        var font = LoadUiFont();

        // Off the bottom edge of the settings panel, in the empty air below the three buttons: it
        // must not push the buttons around, and being outside the panel's own rect is fine on a
        // world-space canvas.
        float y = -PanelHeightPixels * 0.5f - TutorialPanelGapPixels
                  - TutorialPanelHeightPixels * 0.5f;

        var go = new GameObject("TutorialPanel", typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent((RectTransform)menu.transform, false);
        rt.sizeDelta = new Vector2(PanelWidthPixels - 24f, TutorialPanelHeightPixels);
        rt.anchoredPosition = new Vector2(0f, y);

        var image = go.GetComponent<Image>();
        image.color = new Color(0.10f, 0.14f, 0.19f, 0.96f);
        image.raycastTarget = false;

        var text = CreatePanelText(rt, "Label", "准备中…", font, (int)TutorialTextPixels,
                                   new Vector2(rt.sizeDelta.x - 28f, rt.sizeDelta.y - 12f),
                                   Vector2.zero, Color.white);
        // Left-aligned and wrapping: the line changes length every step, and centred text that
        // re-centres on every change is hard to read while looking at your hands.
        text.alignment = TextAnchor.MiddleLeft;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;

        var tutorial = go.AddComponent<AircraftTutorial>();
        tutorial.view = view;
        tutorial.rack = rack;
        tutorial.label = text;
        tutorial.background = image;
        tutorial.driverToolIndex = DriverToolIndex;
        EditorUtility.SetDirty(tutorial);

        Debug.Log($"[AircraftParts] tutorial strip: {PanelWidthPixels - 24f}x" +
                  $"{TutorialPanelHeightPixels} px under the panel, " +
                  $"view={(view != null ? "wired" : "MISSING")}, " +
                  $"rack={(rack != null ? "wired" : "MISSING")}");
        return tutorial;
    }

    /// <summary>
    /// Puts the panel placement and the tool drawer into the saved test1.2 scene without running
    /// the whole APK build. Both live in the scene, not in code, so a scene saved before they
    /// existed keeps coming back without them - this rewrites that one scene in place.
    /// </summary>
    [MenuItem("Tools/Aircraft/Refresh Tool Drawer In test1.2 Scene")]
    public static void RefreshToolDrawerInTest12()
    {
        if (!File.Exists(Test12ScenePath))
        {
            Debug.LogWarning("[ToolDrawer] " + Test12ScenePath + " does not exist yet - run the " +
                             "test1.2 APK build once first.");
            return;
        }

        var scene = EditorSceneManager.OpenScene(Test12ScenePath);
        var menu = UnityEngine.Object.FindAnyObjectByType<AircraftMenu>();
        if (menu == null)
        {
            Debug.LogWarning("[ToolDrawer] no AircraftMenu in " + Test12ScenePath);
            return;
        }

        ApplyPanelPlacement(menu);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        Debug.Log("[ToolDrawer] " + Test12ScenePath + " updated - re-run the APK build to see the " +
                  "drawer in the headset");
    }

    static AircraftMenu.Entry CreateMenuButton(RectTransform parent, Font font, string label,
                                               Vector2 position, AircraftMode mode)
    {
        var go = new GameObject("Button_" + mode, typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.sizeDelta = new Vector2(PanelWidthPixels - 44f, MenuButtonHeightPixels);
        rt.anchoredPosition = position;

        var image = go.GetComponent<Image>();
        image.color = new Color(0.16f, 0.20f, 0.26f, 0.96f);
        image.raycastTarget = false;

        CreatePanelText(rt, "Label", label, font, 48,
                        new Vector2(rt.sizeDelta.x - 24f, MenuButtonHeightPixels - 16f),
                        Vector2.zero, Color.white);

        // A collider, not a UGUI raycast target: no EventSystem or XRUIInputModule needed, so the
        // panel cannot silently stop responding on device.
        var box = go.AddComponent<BoxCollider>();
        box.center = Vector3.zero;
        box.size = new Vector3(rt.sizeDelta.x, rt.sizeDelta.y, 48f);

        return new AircraftMenu.Entry { mode = mode, hitBox = box, background = image };
    }

    static Image CreatePanelImage(Transform parent, string name, Vector2 size, Vector2 position,
                                  Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.sizeDelta = size;
        rt.anchoredPosition = position;

        var image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    static Text CreatePanelText(Transform parent, string name, string content, Font font, int size,
                                Vector2 area, Vector2 position, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.sizeDelta = area;
        rt.anchoredPosition = position;

        var text = go.GetComponent<Text>();
        text.text = content;
        if (font != null) text.font = font;
        text.fontSize = size;
        text.alignment = TextAnchor.MiddleCenter;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;
        text.color = color;
        return text;
    }

    static LineRenderer CreateMenuPointer() => CreatePointer("MenuPointer");

    static LineRenderer CreatePointer(string objectName)
    {
        var go = new GameObject(objectName);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.startWidth = 0.004f;
        line.endWidth = 0.002f;
        line.numCapVertices = 2;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;

        var mat = CreateOrLoadMaterial(PointerMaterialPath, "Universal Render Pipeline/Unlit");
        mat.SetColor("_BaseColor", new Color(0.35f, 0.75f, 1f, 1f));
        EditorUtility.SetDirty(mat);

        line.sharedMaterial = mat;
        line.enabled = false;
        return line;
    }

    /// <summary>
    /// Copies a CJK font out of the OS into the project on the first build. The panel labels are
    /// Chinese and Unity's built-in font carries no Chinese glyphs - without this every label is a
    /// row of empty boxes.
    /// </summary>
    static Font LoadUiFont()
    {
        var existing = AssetDatabase.LoadAssetAtPath<Font>(UiFontPath);
        if (existing != null) return existing;

        if (!File.Exists(UiFontSource))
        {
            Debug.LogWarning("[AircraftParts] no CJK font at " + UiFontSource +
                             " - panel labels will come out as empty boxes. Drop a .ttf at " +
                             UiFontPath + " to fix it.");
            return null;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(UiFontPath));
        File.Copy(UiFontSource, Path.GetFullPath(UiFontPath), true);
        AssetDatabase.ImportAsset(UiFontPath, ImportAssetOptions.ForceSynchronousImport);

        // Dynamic, so glyphs are rasterised on demand instead of baking all 20 k+ of a 9 MB font
        // into the build.
        if (AssetImporter.GetAtPath(UiFontPath) is TrueTypeFontImporter importer)
        {
            importer.fontTextureCase = FontTextureCase.Dynamic;
            importer.SaveAndReimport();
        }

        var font = AssetDatabase.LoadAssetAtPath<Font>(UiFontPath);
        Debug.Log("[AircraftParts] menu font imported from " + UiFontSource);
        return font;
    }

    /// <summary>
    /// Instantiates a full-density package at scene root and leaves it disabled. Its pose here does
    /// not matter: InPlaceLodSwap lines it up with the in-place part every time it is shown, so
    /// there is no alignment to keep in sync by hand.
    /// </summary>
    static Transform SpawnHighDetail(string fbxPath, string objectName)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (prefab == null)
        {
            Debug.LogWarning("[AircraftParts] high-detail asset missing at " + fbxPath +
                             " - the part keeps its in-place mesh only, no inspect swap.");
            return null;
        }

        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely,
                                           InteractionMode.AutomatedAction);
        go.name = objectName;

        long tris = 0;
        int meshes = 0;
        foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf == null || mf.sharedMesh == null) continue;
            tris += mf.sharedMesh.triangles.Length / 3L;
            meshes++;
        }

        go.SetActive(false);
        Debug.Log($"[AircraftParts] high-detail '{objectName}': {meshes} mesh part(s), " +
                  $"{tris} triangles, kept disabled until grabbed ({fbxPath})");
        return go.transform;
    }

    [Serializable] class GroupFile { public List<GroupEntry> groups; }
    [Serializable] class GroupEntry { public string name; public List<string> objects; }

    /// <summary>object name -> Blender collection name, from the JSON dumped beside the FBX.</summary>
    static Dictionary<string, string> LoadGroupMap() => LoadGroupMap(GroupsPath);

    static Dictionary<string, string> LoadGroupMap(string groupsPath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ta = AssetDatabase.LoadAssetAtPath<TextAsset>(groupsPath);
        if (ta == null)
        {
            Debug.LogWarning("[AircraftParts] no " + groupsPath +
                             " - rivets fall back to plain proximity");
            return map;
        }

        var parsed = JsonUtility.FromJson<GroupFile>(ta.text);
        if (parsed?.groups == null) return map;
        foreach (var g in parsed.groups)
        {
            if (g?.objects == null) continue;
            foreach (var o in g.objects) map[o] = g.name;
        }
        Debug.Log($"[AircraftParts] groups loaded: " +
                  string.Join(", ", parsed.groups.Select(g => $"{g.name}={g.objects.Count}")));
        return map;
    }

    static Vector3 RendererCentre(Transform t)
    {
        var renderers = t.GetComponentsInChildren<MeshRenderer>(true);
        if (renderers.Length == 0) return t.position;
        Bounds b = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
        return b.center;
    }

    /// <summary>Silhouette copy of every mesh under the part, hidden until a hand hovers it.</summary>
    static GameObject AttachOutline(Transform target, Material outlineMat)
    {
        var go = new GameObject(target.name + "_Outline");
        go.transform.SetParent(target, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        int n = 0;
        foreach (var src in target.GetComponentsInChildren<MeshFilter>(true))
        {
            if (src.sharedMesh == null) continue;

            var shell = new GameObject(src.gameObject.name + "_Outline");
            shell.transform.SetParent(go.transform, false);
            // The shells must sit exactly on top of the meshes they trace, and those meshes are
            // scattered inside the part, so carry the full relative transform over.
            shell.transform.localPosition = go.transform.InverseTransformPoint(src.transform.position);
            shell.transform.localRotation = Quaternion.Inverse(go.transform.rotation) * src.transform.rotation;
            // RELATIVE to the shell's new parent: writing the absolute lossy scale here squared the
            // node scale, which is invisible on the airframe (its parts sit at scale 1) but turned
            // the local9 shells into a 0.01x speck - and, worse, blew up the collider bounds that
            // are measured from the renderers under the part.
            shell.transform.localScale = RelativeScale(src.transform.lossyScale,
                                                       go.transform.lossyScale);

            shell.AddComponent<MeshFilter>().sharedMesh = src.sharedMesh;
            var mr = shell.AddComponent<MeshRenderer>();
            mr.sharedMaterial = outlineMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            n++;
        }

        go.SetActive(false);
        Debug.Log($"[AircraftParts] outline for {target.name}: {n} mesh shell(s)");
        return go;
    }

    /// <summary>Pale red marker at the part's original pose, parented to the fuselage so it travels
    /// with the assembly. Posed in the BODY's local space: the body carries the model's scale, so
    /// copying the part's local scale directly would square it.</summary>
    static GameObject AttachGhost(Transform body, Transform part, Material ghostMat)
    {
        var go = new GameObject(part.name + "_Ghost");
        go.transform.SetParent(body, false);
        go.transform.localPosition = body.InverseTransformPoint(part.position);
        go.transform.localRotation = Quaternion.Inverse(body.rotation) * part.rotation;
        Vector3 ps = part.lossyScale, bs = body.lossyScale;
        go.transform.localScale = new Vector3(
            bs.x != 0f ? ps.x / bs.x : 1f,
            bs.y != 0f ? ps.y / bs.y : 1f,
            bs.z != 0f ? ps.z / bs.z : 1f);

        int n = 0;
        foreach (var src in part.GetComponentsInChildren<MeshFilter>(true))
        {
            if (src.sharedMesh == null) continue;
            var shell = new GameObject(src.gameObject.name + "_Ghost");
            shell.transform.SetParent(go.transform, false);
            shell.transform.localPosition = go.transform.InverseTransformPoint(src.transform.position);
            shell.transform.localRotation = Quaternion.Inverse(go.transform.rotation) * src.transform.rotation;
            shell.transform.localScale = RelativeScale(src.transform.lossyScale,
                                                       go.transform.lossyScale);

            shell.AddComponent<MeshFilter>().sharedMesh = src.sharedMesh;
            var mr = shell.AddComponent<MeshRenderer>();
            mr.sharedMaterial = ghostMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            n++;
        }

        go.SetActive(false);
        return go;
    }

    static void AttachModel(Transform parent, string prefabPath)
    {
        if (parent == null) return;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) { Debug.LogWarning("[AircraftParts] controller model missing: " + prefabPath); return; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
    }

    /// <summary>
    /// Batch helper, diagnostics only: prints every child under both controllers of the built scene
    /// - name, active flag, renderer count, local pose - so "which controller model is which" is a
    /// fact from the log instead of a guess.
    ///   -executeMethod AircraftPartsSceneBuilder.DumpHandsFromCommandLine
    /// </summary>
    public static void DumpHandsFromCommandLine()
    {
        const string scenePath = "Assets/Scenes/AircraftPartsTest13.unity";
        if (System.IO.File.Exists(scenePath)) EditorSceneManager.OpenScene(scenePath);

        var origin = FindSceneTransform("XR Origin (XR Rig)");
        if (origin == null)
        {
            Debug.LogWarning("[Dump] no XR Origin in the scene");
            return;
        }

        foreach (var handName in new[] { "Left Controller", "Right Controller" })
        {
            var hand = FindChild(origin, handName);
            if (hand == null)
            {
                Debug.LogWarning("[Dump] missing " + handName);
                continue;
            }

            Debug.Log($"[Dump] {handName}: {hand.childCount} child(ren)");
            foreach (Transform child in hand)
            {
                var renderers = child.GetComponentsInChildren<Renderer>(true);
                int visible = 0;
                for (int i = 0; i < renderers.Length; i++)
                    if (renderers[i] != null && renderers[i].enabled &&
                        renderers[i].gameObject.activeInHierarchy) visible++;

                Debug.Log($"[Dump]   - '{child.name}' active={child.gameObject.activeSelf} " +
                          $"renderers={renderers.Length}/{visible} " +
                          $"scale={child.localScale.ToString("F3")} " +
                          $"pos={child.localPosition.ToString("F3")}");
            }
        }
    }

    /// <summary>
    /// Takes XRI's own controller visual off both hands and keeps the PICO 4U model.
    ///
    /// Each hand carries TWO controller models: XRI's "Left/Right Controller Visual" (nine renderers,
    /// part of the XR Origin prefab) and the PICO 4U model this project hangs on the hands on
    /// purpose. Both are visible in the headset, which is what looked like "a second, smaller
    /// controller sitting under my controller". The PICO model is the one the demo was built
    /// around, so XRI's copy is the one that goes.
    /// </summary>
    static void RemoveControllerModels(Transform origin)
    {
        if (origin == null)
        {
            Debug.LogWarning("[AircraftParts] no XR Origin - controller visuals left in place");
            return;
        }

        var leftHand = FindChild(origin, "Left Controller");
        var rightHand = FindChild(origin, "Right Controller");

        int left = RemoveChildContaining(leftHand, "Controller Visual");
        int right = RemoveChildContaining(rightHand, "Controller Visual");

        // The right PICO model steps aside while a tool is held. The rack owns that switch at run
        // time, so the model has to be handed to it here.
        var rack = UnityEngine.Object.FindAnyObjectByType<ToolRack>();
        var picoRight = rightHand != null ? FindChild(rightHand, "PICO 4U R") : null;
        bool wired = rack != null && picoRight != null;
        if (wired)
        {
            rack.controllerModel = picoRight.gameObject;
            EditorUtility.SetDirty(rack);
        }

        Debug.Log($"[AircraftParts] XRI controller visual removed: left={left}, right={right}; " +
                  $"PICO 4U models stay on the hands; right model hides while a tool is held " +
                  $"({(wired ? "wired" : "NOT WIRED")})");
    }

    static int RemoveChildContaining(Transform handRoot, string token)
    {
        if (handRoot == null) return 0;

        var doomed = new List<GameObject>();
        foreach (Transform child in handRoot)
        {
            if (child.name.IndexOf(token, StringComparison.OrdinalIgnoreCase) < 0) continue;
            doomed.Add(child.gameObject);
        }

        foreach (var go in doomed) UnityEngine.Object.DestroyImmediate(go);
        return doomed.Count;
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

    static Transform FindRightHand(Transform origin)
    {
        var direct = FindChild(origin, "Right Controller");
        if (direct != null) return direct;

        foreach (Transform t in origin.GetComponentsInChildren<Transform>(true))
        {
            string n = t.name;
            if (n.IndexOf("Right", StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (n.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) < 0) continue;
            return t;
        }

        Debug.LogWarning("[AircraftParts] no right controller found in the XR rig - the menu " +
                         "falls back to the tracked device pose at run time.");
        return null;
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
        void Off(UniversalRenderPipelineAsset a)
        {
            if (a == null || !handled.Add(a)) return;
            if (a.supportsHDR) { a.supportsHDR = false; EditorUtility.SetDirty(a); }
        }
        Off(QualitySettings.renderPipeline as UniversalRenderPipelineAsset);
        Off(GraphicsSettings.defaultRenderPipeline as UniversalRenderPipelineAsset);
        foreach (var guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset", new[] { "Assets/Settings" }))
            Off(AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid)));
        AssetDatabase.SaveAssets();
    }

    static Material CreateOrLoadMaterial(string path, string shaderName)
    {
        var shader = Shader.Find(shaderName);
        if (shader == null)
            throw new InvalidOperationException($"[AircraftParts] shader '{shaderName}' not found");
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
        return acc;
    }

    static Rigidbody ConfigureBody(GameObject go, float mass)
    {
        // No gravity: a part that has been pulled off must hang where it is dropped, not fall. The
        // rotation is frozen as well - these parts are inspected, not thrown around.
        var rb = go.GetComponent<Rigidbody>();
        if (rb == null) rb = go.AddComponent<Rigidbody>();
        rb.mass = mass;
        rb.useGravity = false;
        rb.collisionDetectionMode = CollisionDetectionMode.Discrete;
        rb.interpolation = RigidbodyInterpolation.None;
        rb.constraints = RigidbodyConstraints.FreezeRotation;
        return rb;
    }

    /// <summary>
    /// One trigger-driven grabber per hand. The aim ray starts at the controller transform, which is
    /// the same pose <see cref="AircraftMenu"/> aims its buttons with, so what the user points at
    /// and what the panel highlights agree.
    /// </summary>
    static ToggleGrabController AttachGrabController(Transform hand, XRNode node)
    {
        if (hand == null)
        {
            Debug.LogWarning($"[AircraftParts] no controller transform for {node} - that hand " +
                             "cannot grab anything.");
            return null;
        }

        var ctrl = hand.gameObject.AddComponent<ToggleGrabController>();
        ctrl.rayOrigin = hand;
        ctrl.hand = node;
        ctrl.snapRadiusMeters = GrabSnapRadiusMeters;
        ctrl.pointer = CreatePointer(node + " GrabPointer");

        Debug.Log($"[AircraftParts] grabber on {hand.name} ({node}), aim ray from its own pose, " +
                  $"hand sphere {GrabSnapRadiusMeters:F2} m");
        return ctrl;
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
        var loader = AssetDatabase.LoadAssetAtPath<UnityEngine.XR.Management.XRLoader>(
            "Assets/XR/Loaders/PXR_Loader.asset");
        if (loader != null) settings.Manager.TryAddLoader(loader);

        // This is the one that actually decides whether the headset shows anything at all. With
        // these two off, the PICO loader sits in the list but is never initialised: the scene runs
        // as a flat 2D app, the compositor never receives a VR layer, and the headset sits on its
        // loading spinner for ever ("No app layer ... loading error 0x0602" in logcat).
        settings.Manager.automaticLoading = true;
        settings.Manager.automaticRunning = true;

        EditorUtility.SetDirty(perBuild);
        AssetDatabase.SaveAssets();

        Debug.Log($"[AircraftParts] Android XR: automaticLoading={settings.Manager.automaticLoading}, " +
                  $"automaticRunning={settings.Manager.automaticRunning}, " +
                  $"loaders={settings.Manager.activeLoaders.Count}");
    }

    /// <summary>
    /// Builds the demo scene into an Android APK for the headset. Separate from the scene build so
    /// a scene tweak does not force a full IL2CPP pass, and so the batch pipeline can call it.
    /// </summary>
    /// <summary>
    /// The demo scene with the two dense packages stripped out. They are 1,683,852 and 50,714
    /// triangles plus their 4K maps - by far the heaviest thing in the scene, and the first thing
    /// to suspect when the player never manages to submit its first VR frame.
    /// </summary>
    [MenuItem("Tools/Aircraft/Build Light APK (no dense parts)")]
    public static void BuildLightApk() => BuildSceneVariant(
        "AircraftLight",
        "com.defaultcompany.enginedemo.aircraftlight",
        "Assets/Scenes/AircraftPartsLight.unity",
        "Builds/AircraftLight.apk",
        dropDenseParts: true);

    static void BuildSceneVariant(string productName, string packageId, string scenePath,
                                  string apkPath, bool dropDenseParts)
    {
        EnsureAndroidPicoLoader();

        var scene = EditorSceneManager.OpenScene(ScenePath);

        if (dropDenseParts)
        {
            int removed = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != "Part011_HighDetail" && root.name != "Part013_HighDetail") continue;
                Debug.Log("[AircraftParts] light build: dropping " + root.name);
                UnityEngine.Object.DestroyImmediate(root);
                removed++;
            }
            Debug.Log($"[AircraftParts] light build: {removed} dense package(s) removed");
        }

        EditorSceneManager.SaveScene(scene, scenePath);

        var namedTarget = NamedBuildTarget.Android;
        string originalId = PlayerSettings.GetApplicationIdentifier(namedTarget);
        string originalName = PlayerSettings.productName;

        PlayerSettings.SetApplicationIdentifier(namedTarget, packageId);
        PlayerSettings.productName = productName;

        string fullApk = Path.GetFullPath(apkPath);
        string dir = Path.GetDirectoryName(fullApk);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

        BuildReport report;
        try
        {
            Debug.Log("[AircraftParts] ====== VARIANT APK BUILD START: " + fullApk + " ======");
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = fullApk,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
            });
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(namedTarget, originalId);
            PlayerSettings.productName = originalName;
            AssetDatabase.SaveAssets();
        }

        Debug.Log($"[AircraftParts] ====== VARIANT APK {report.summary.result}: {fullApk} " +
                  $"({report.summary.totalErrors} error(s), " +
                  $"{report.summary.totalTime.TotalSeconds:F0} s) ======");
    }

    // ---- test1.1: the turbofan's interior at full density --------------------------------
    // Mesh_0.006 in 完成体.blend is the engine interior: 4,015,013 triangles with an 8K base map,
    // against the heavily decimated copy inside aircraft.fbx - which is what reads as "very blurry"
    // the moment the skin panels come off. The dense package is swapped in place for the skin
    // take-apart, exactly like parts 011/013, so the detail appears where the engine actually sits.
    const string HiEngineFbx        = HiPartDir + "/engine_006_hi.fbx";
    const string HiEngineObjectName = "EngineInterior_HighDetail";
    const string EngineInteriorName = "Mesh_0.006";
    const string Test11ScenePath    = "Assets/Scenes/AircraftPartsTest11.unity";
    const string Test11ApkPath      = "Builds/test1.1.apk";
    const string Test11ProductName  = "test1.1";
    const string Test11PackageId    = "com.defaultcompany.enginedemo.aircraftparts.test11";

    [MenuItem("Tools/Aircraft/Build test1.1 APK (dense engine interior)")]
    public static void BuildTest11Apk() => BuildTest11(false);

    [MenuItem("Tools/Aircraft/Build And Run test1.1 APK (dense engine interior)")]
    public static void BuildTest11AndRun() => BuildTest11(true);

    /// <summary>
    /// Variant build: the shipped 飞机拆装 scene plus the full-density turbofan interior. The demo
    /// scene is only ever read - the variant is saved under its own path - so the existing 飞机拆装
    /// build cannot change because of this one.
    /// </summary>
    static void BuildTest11(bool autoRun)
    {
        EnsureAndroidPicoLoader();

        AssetDatabase.ImportAsset(HiEngineFbx,
            ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        // Same treatment as the other full-density packages: 4K maps, packed metallic-smoothness,
        // external materials so the fixes survive a reimport.
        ModelSetup.Apply(HiPartDir, HiEngineFbx);

        var scene = EditorSceneManager.OpenScene(ScenePath);

        var part = FindSceneTransform(EngineInteriorName, typeof(PartToggleDrag));
        if (part == null)
            throw new InvalidOperationException(
                "[test1.1] '" + EngineInteriorName + "' not found in " + ScenePath);

        var hi = SpawnHighDetail(HiEngineFbx, HiEngineObjectName);
        if (hi == null)
            throw new InvalidOperationException("[test1.1] dense package missing: " + HiEngineFbx);

        var swap = part.GetComponent<InPlaceLodSwap>();
        if (swap == null) swap = part.gameObject.AddComponent<InPlaceLodSwap>();
        swap.inPlace = part;
        swap.highDetail = hi;
        EditorUtility.SetDirty(swap);

        var view = UnityEngine.Object.FindAnyObjectByType<AircraftViewMode>();
        if (view == null)
            throw new InvalidOperationException("[test1.1] no AircraftViewMode in " + ScenePath);

        var swaps = new List<InPlaceLodSwap>(view.skinDetailSwaps ?? new InPlaceLodSwap[0]);
        if (!swaps.Contains(swap)) swaps.Add(swap);
        view.skinDetailSwaps = swaps.ToArray();
        EditorUtility.SetDirty(view);

        Debug.Log($"[test1.1] dense engine interior wired to '{part.name}' at " +
                  $"{part.position.ToString("F3")}; {swaps.Count} skin detail swap(s) total");

        if (!Directory.Exists("Assets/Scenes")) AssetDatabase.CreateFolder("Assets", "Scenes");
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, Test11ScenePath);
        Debug.Log("[test1.1] variant scene saved: " + Test11ScenePath);

        var namedTarget = NamedBuildTarget.Android;
        string originalId = PlayerSettings.GetApplicationIdentifier(namedTarget);
        string originalName = PlayerSettings.productName;

        PlayerSettings.SetApplicationIdentifier(namedTarget, Test11PackageId);
        PlayerSettings.productName = Test11ProductName;

        string fullApk = Path.GetFullPath(Test11ApkPath);
        string dir = Path.GetDirectoryName(fullApk);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

        BuildReport report;
        try
        {
            Debug.Log("[test1.1] ====== APK BUILD START: " + fullApk + " ======");
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { Test11ScenePath },
                locationPathName = fullApk,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = autoRun ? BuildOptions.AutoRunPlayer : BuildOptions.None,
            });
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(namedTarget, originalId);
            PlayerSettings.productName = originalName;
            AssetDatabase.SaveAssets();
        }

        Debug.Log($"[test1.1] ====== APK BUILD {report.summary.result}: {fullApk} " +
                  $"({report.summary.totalErrors} error(s), " +
                  $"{report.summary.totalTime.TotalSeconds:F0} s) ======");
    }

    // ---- test1.2: the local9 assembly takes over the skin take-apart ----------------------
    // 完成体（局部9）.blend is the engine bay on its own: 30 modules, ~4.2 M triangles, the dense
    // engine interior kept at 2.93 M. In skin mode the overview airframe is switched off entirely
    // and this assembly is shown in its place, so every module the user sees is the detailed one.
    const string Local9Dir         = "Assets/Models/AircraftLocal9";
    const string Local9Fbx         = Local9Dir + "/local9.fbx";
    const string Local9GroupsPath  = Local9Dir + "/groups.json";
    const string Local9ObjectName  = "Local9";
    const string Local9EngineObjectName = "Local9Engine";
    // The engine step gets its own package at roughly 3x the density (1.55 M triangles, 4K maps):
    // it only ever draws three objects, and it is presented at 3x, so the extra geometry is where
    // the user can actually see it.
    const string EngineHiDir = "Assets/Models/AircraftEngine";
    const string EngineHiFbx = EngineHiDir + "/engine_hi.fbx";
    const string Test12ScenePath   = "Assets/Scenes/AircraftPartsTest12.unity";
    const string Test12ApkPath     = "Builds/test1.2.apk";
    const string Test12ProductName = "test1.2";
    const string Test12PackageId   = "com.defaultcompany.enginedemo.aircraftparts.test12";

    // ---- test1.3: the installable build ---------------------------------------------------
    // Same content as test1.2, but a variant of its own: its own scene, its own APK, its own
    // package id. Installing it therefore sits next to test1.2 on the headset instead of replacing
    // it, and rebuilding 1.3 never touches the 1.2 artefacts.
    const string Test13ScenePath   = "Assets/Scenes/AircraftPartsTest13.unity";
    const string Test13ApkPath     = "Builds/test1.3.apk";
    const string Test13ProductName = "test1.3";
    const string Test13PackageId   = "com.defaultcompany.enginedemo.aircraftparts.test13";
    const int    Test13VersionCode = 3;
    const string Test13VersionName = "1.3";

    // The ghost marker is a second copy of the part, drawn only while the part is off its slot.
    // Building one for a 2.9 M triangle module would double that cost the moment it is picked up,
    // so the marker is limited to the parts where it stays cheap.
    const long GhostTriangleBudget = 300000;

    [MenuItem("Tools/Aircraft/Build test1.2 APK (local9 skin assembly)")]
    public static void BuildTest12Apk() => BuildLocal9Variant(
        false, Test12ProductName, Test12ScenePath, Test12ApkPath, Test12ProductName, Test12PackageId);

    [MenuItem("Tools/Aircraft/Build And Run test1.2 APK (local9 skin assembly)")]
    public static void BuildTest12AndRun() => BuildLocal9Variant(
        true, Test12ProductName, Test12ScenePath, Test12ApkPath, Test12ProductName, Test12PackageId);

    [MenuItem("Tools/Aircraft/Build test1.3 APK (installable, keeps test1.2)")]
    public static void BuildTest13Apk() => BuildTest13(false);

    [MenuItem("Tools/Aircraft/Build And Run test1.3 APK (installable, keeps test1.2)")]
    public static void BuildTest13AndRun() => BuildTest13(true);

    /// <summary>Batch entry point: -executeMethod AircraftPartsSceneBuilder.BuildTest13FromCommandLine</summary>
    public static void BuildTest13FromCommandLine() => BuildTest13(false);

    static void BuildTest13(bool autoRun)
    {
        int originalCode = PlayerSettings.Android.bundleVersionCode;
        string originalVersion = PlayerSettings.bundleVersion;
        PlayerSettings.Android.bundleVersionCode = Test13VersionCode;
        PlayerSettings.bundleVersion = Test13VersionName;
        try
        {
            BuildLocal9Variant(autoRun, Test13ProductName, Test13ScenePath, Test13ApkPath,
                               Test13ProductName, Test13PackageId);
        }
        finally
        {
            PlayerSettings.Android.bundleVersionCode = originalCode;
            PlayerSettings.bundleVersion = originalVersion;
        }
    }

    static void BuildLocal9Variant(bool autoRun, string tag, string scenePath, string apkPath,
                                   string productName, string packageId)
    {
        EnsureAndroidPicoLoader();

        AssetDatabase.ImportAsset(Local9Fbx,
            ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        // 8.5 M triangles is a lot of vertex data to push at an XR2 every frame; the light setting
        // keeps it compressed without touching the silhouette.
        var importer = AssetImporter.GetAtPath(Local9Fbx) as ModelImporter;
        if (importer != null && importer.meshCompression != ModelImporterMeshCompression.Low)
        {
            importer.meshCompression = ModelImporterMeshCompression.Low;
            importer.SaveAndReimport();
            Debug.Log($"[{tag}] mesh compression set to Low");
        }

        ModelSetup.Apply(Local9Dir, Local9Fbx);

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Local9Fbx);
        if (prefab == null)
            throw new InvalidOperationException($"[{tag}] missing model: " + Local9Fbx);

        // ---- the engine step's own, denser package -----------------------------------------
        AssetDatabase.ImportAsset(EngineHiFbx,
            ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

        var engineImporter = AssetImporter.GetAtPath(EngineHiFbx) as ModelImporter;
        if (engineImporter != null && engineImporter.meshCompression != ModelImporterMeshCompression.Low)
        {
            engineImporter.meshCompression = ModelImporterMeshCompression.Low;
            engineImporter.SaveAndReimport();
        }

        ModelSetup.Apply(EngineHiDir, EngineHiFbx);

        var enginePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(EngineHiFbx);
        if (enginePrefab == null)
            throw new InvalidOperationException($"[{tag}] missing model: " + EngineHiFbx);

        var scene = EditorSceneManager.OpenScene(ScenePath);

        var aircraft = FindSceneTransform("Aircraft");
        if (aircraft == null)
            throw new InvalidOperationException($"[{tag}] airframe not found in " + ScenePath);

        var outlineMat = CreateOrLoadMaterial(OutlineMaterialPath, "EngineDemo/PartOutline");
        var ghostMat = CreateOrLoadMaterial(GhostMaterialPath, "EngineDemo/GhostMarker");
        outlineMat.SetFloat("_OutlineWidth", 0.001f);
        EditorUtility.SetDirty(outlineMat);

        // Same marker, green: it is what the part's ghost turns into while the part is in the hand,
        // so the user knows dropping it there puts it back.
        var ghostActiveMat = CreateOrLoadMaterial(GhostGreenMaterialPath, "EngineDemo/GhostMarker");
        ghostActiveMat.SetColor("_Color", new Color(0.35f, 1f, 0.45f, 0.30f));
        EditorUtility.SetDirty(ghostActiveMat);

        // The airframe's own content moves under one wrapper first. Both assemblies have to stay
        // children of "Aircraft" - that is what applies AircraftSpawn's placement and the runtime
        // 2.4 m normalisation to them - and they can only be switched on and off independently if
        // neither of them IS that shared parent. Switching off the Aircraft root itself took the
        // local assembly with it, which is why skin mode came up empty.
        Transform airframe = FindChild(aircraft, "Airframe");
        if (airframe == null)
        {
            airframe = new GameObject("Airframe").transform;
            airframe.SetParent(aircraft, false);
            airframe.localPosition = Vector3.zero;
            airframe.localRotation = Quaternion.identity;
            airframe.localScale = Vector3.one;

            var inherited = new List<Transform>();
            foreach (Transform child in aircraft)
            {
                if (child == airframe) continue;
                inherited.Add(child);
            }
            foreach (var child in inherited) child.SetParent(airframe, true);
            Debug.Log($"[{tag}] airframe wrapper created, {inherited.Count} child(ren) moved into it");
        }

        // ---- two assemblies off the same package -------------------------------------------
        // Skin: the whole engine bay. The engine itself (006/011/013) is the thing the user is
        //       meant to look at there, so it stays put - no collider, no drag.
        // Engine: nothing but those three modules, so that step can work on them at full detail with
        //       no airframe behind them, and they keep the normal drag.
        var engineOnly = new[] { "Mesh_0.006", "Mesh_0.011", "Mesh_0.013" };

        var skin = BuildLocal9Assembly(prefab, aircraft, Local9ObjectName, outlineMat, ghostMat,
                                       ghostActiveMat, null, engineOnly);
        AlignLocalToAirframe(skin.root.transform, aircraft, EngineInteriorName);

        // Built from the dense engine package, not from local9: same three modules, ~3x the triangles
        // and 4K maps.
        // The engine body stays put in that step too: the user takes the surrounding parts off around
        // it, so it is the fixed reference frame rather than something to drag away.
        var engineBodyFixed = new[] { "Mesh_0.006" };
        var engine = BuildLocal9Assembly(enginePrefab, aircraft, Local9EngineObjectName, outlineMat,
                                         ghostMat, ghostActiveMat, null, engineBodyFixed);
        AlignLocalToAirframe(engine.root.transform, aircraft, EngineInteriorName);

        // The bare engine bay is only ~17 cm across, which is fiddly to work on at arm's length, so
        // the engine step presents it at triple size. Scaled about its own centre: the package pivot
        // sits at the model origin, well away from the bay, and scaling about that would slide the
        // whole assembly out of position.
        ScaleAboutCentre(engine.root.transform, 3f);

        // The airframe is a pure backdrop in this variant: the overview must not be draggable at all.
        // Its interaction is deleted rather than switched off, because 'interactable' is a private
        // runtime field - SetInteractable(false) does not survive the save, and every part would come
        // back grabbable on load.
        int stripped = 0;
        foreach (var d in airframe.GetComponentsInChildren<PartToggleDrag>(true))
        {
            UnityEngine.Object.DestroyImmediate(d);
            stripped++;
        }
        foreach (var pi in airframe.GetComponentsInChildren<PartInteraction>(true))
        {
            UnityEngine.Object.DestroyImmediate(pi);
            stripped++;
        }
        foreach (var c in airframe.GetComponentsInChildren<Collider>(true))
        {
            UnityEngine.Object.DestroyImmediate(c);
            stripped++;
        }
        Debug.Log($"[{tag}] stripped {stripped} interaction component(s) from the overview airframe");

        // Overview placement, in the user's own frame, measured from the head. The approach offset
        // is now 0: the airframe sits at AircraftSpawn's own distance, one metre further out than
        // the previous pass. The presentation yaw is turned end for end (the FBX default of 90 is
        // what showed the model one way round, 270 shows the other).
        var spawn = aircraft.GetComponent<AircraftSpawn>();
        if (spawn != null)
        {
            spawn.approachOffsetMeters = 0f;
            spawn.lateralOffsetMeters = 0f;
            spawn.yawOffsetDegrees = 270f;
            EditorUtility.SetDirty(spawn);
            Debug.Log($"[{tag}] airframe placement: approach={spawn.approachOffsetMeters:F1} m " +
                      $"(+ = away), lateral={spawn.lateralOffsetMeters:F1} m (+ = user's right), " +
                      $"yaw={spawn.yawOffsetDegrees:F0} deg");
        }
        else
        {
            Debug.LogWarning($"[{tag}] no AircraftSpawn on the airframe - placement left as it was");
        }

        // Menu: ahead of the eye and a little above it, drawer included.
        var menu = UnityEngine.Object.FindAnyObjectByType<AircraftMenu>();
        ApplyPanelPlacement(menu);

        var view = UnityEngine.Object.FindAnyObjectByType<AircraftViewMode>();
        if (view == null) throw new InvalidOperationException($"[{tag}] no AircraftViewMode in scene");

        view.skinAssembly = skin.root.transform;
        view.engineAssembly = engine.root.transform;
        // The wrapper, not the "Aircraft" root: switching the root off would take both assemblies
        // with it.
        view.overviewAssembly = airframe;
        view.skinDraggables = skin.draggables.ToArray();
        view.skinTargets = skin.modules.ToArray();
        view.engineDraggables = engine.draggables.ToArray();
        view.engineTargets = engine.modules.ToArray();
        // The airframe's own dense packages are never shown now, so they are dropped from the build.
        view.skinDetailSwaps = new InPlaceLodSwap[0];
        // A 17 cm engine bay has to be framed from ~0.3 m, not from the 0.6 m the airframe needed.
        view.skinDistanceMeters = 0.32f;
        // The engine assembly is presented at 3x, so its framing distance goes up with it - still
        // much closer relative to the model than the 0.35 m the 1x bay used.
        // 0.5 m from the head to the centre of the bay, straight ahead: the step opens with the engine
        // right in front of the user and no sideways nudge.
        view.engineDistanceMeters = 0.50f;
        view.engineAssemblyOffset = Vector3.zero;
        // The rig stays put. Each subject brings its assembly in front of the user instead of the
        // camera being pushed to the part, so the panels - pinned in the room - never move when the
        // subject changes. The two distances above are then measured from the head to the part.
        view.bringPartToUser = true;
        view.partDropMeters = 0.10f;
        // The assemblies were exported facing the way the camera used to be parked; with the camera
        // staying put they need a quarter turn about the vertical axis to be worked on head-on.
        view.partYawDegrees = 90f;
        // Per-mode extra yaw, against the airframe's presentation yaw of 270 above. The assemblies
        // are children of that airframe, so their resting pose already carries its half turn; these
        // two numbers pick the facing each step is seen at on top of it.
        //   skin   0 -> 90 + 0   on top of the airframe's 270
        //   engine 180 -> the bay is presented from the other side, which is the way it was
        //                 framed before the airframe was turned end for end.
        view.skinExtraYawDegrees = 0f;
        view.engineExtraYawDegrees = 180f;
        EditorUtility.SetDirty(view);

        // The rig still carries the plastic controller models that used to be the only thing on the
        // hands. The headset draws the controller the user is actually holding, so those copies sit
        // a few centimetres below it and read as a second, smaller controller hanging under the
        // real one - which is exactly how it looked in the headset.
        var rig = view.xrOrigin != null ? view.xrOrigin : FindSceneTransform("XR Origin (XR Rig)");
        RemoveControllerModels(rig);

        int dropped = 0;
        foreach (var go in scene.GetRootGameObjects())
        {
            if (go.name != "Part011_HighDetail" && go.name != "Part013_HighDetail") continue;
            UnityEngine.Object.DestroyImmediate(go);
            dropped++;
        }
        Debug.Log($"[{tag}] dropped {dropped} airframe dense package(s); " +
                  $"skin {skin.modules.Count} module(s)/{skin.draggables.Count} draggable, " +
                  $"engine {engine.modules.Count} module(s)/{engine.draggables.Count} draggable");

        if (!Directory.Exists("Assets/Scenes")) AssetDatabase.CreateFolder("Assets", "Scenes");
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, scenePath);
        Debug.Log($"[{tag}] variant scene saved: " + scenePath);

        var namedTarget = NamedBuildTarget.Android;
        string originalId = PlayerSettings.GetApplicationIdentifier(namedTarget);
        string originalName = PlayerSettings.productName;

        PlayerSettings.SetApplicationIdentifier(namedTarget, packageId);
        PlayerSettings.productName = productName;

        string fullApk = Path.GetFullPath(apkPath);
        string dir = Path.GetDirectoryName(fullApk);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

        BuildReport report;
        try
        {
            Debug.Log($"[{tag}] ====== APK BUILD START: " + fullApk + " ======");
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = fullApk,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = autoRun ? BuildOptions.AutoRunPlayer : BuildOptions.None,
            });
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(namedTarget, originalId);
            PlayerSettings.productName = originalName;
            AssetDatabase.SaveAssets();
        }

        Debug.Log($"[{tag}] ====== APK BUILD {report.summary.result}: {fullApk} " +
                  $"({report.summary.totalErrors} error(s), " +
                  $"{report.summary.totalTime.TotalSeconds:F0} s) ======");
    }

    /// <summary>
    /// Both packages were exported from the same Blender objects, so an identity local transform is
    /// already correct. This measures the one module they share and nudges the root if the two
    /// exports ever disagree, instead of shipping a local model that quietly sits a few centimetres
    /// away from the engine it belongs to.
    /// </summary>
    static void AlignLocalToAirframe(Transform localRoot, Transform aircraft, string anchorName)
    {
        var mine = FindChild(localRoot, anchorName);
        var theirs = FindChild(aircraft, anchorName);

        if (mine == null || theirs == null)
        {
            Debug.LogWarning($"[test1.2] anchor '{anchorName}' missing on one side " +
                             $"(local={(mine != null)}, airframe={(theirs != null)}) - no cross-check");
            return;
        }

        if (!TryWorldBounds(mine, out Bounds local) || !TryWorldBounds(theirs, out Bounds target))
        {
            Debug.LogWarning("[test1.2] anchor bounds unavailable - no cross-check");
            return;
        }

        float a = MaxExtent(local), b = MaxExtent(target);
        float ratio = b / Mathf.Max(a, 1e-6f);
        if (ratio > 0.5f && ratio < 2f && Mathf.Abs(ratio - 1f) > 0.001f)
        {
            localRoot.localScale *= ratio;
            Debug.Log($"[test1.2] anchor scale corrected by x{ratio:F4}");
        }

        if (!TryWorldBounds(mine, out Bounds after)) return;
        Vector3 delta = target.center - after.center;
        if (delta.sqrMagnitude > 1e-10f)
        {
            localRoot.position += delta;
            Debug.Log($"[test1.2] anchor moved by {delta.ToString("F4")} m");
        }

        Debug.Log($"[test1.2] anchor check '{anchorName}': local {after.size.ToString("F4")} @ " +
                  $"{after.center.ToString("F4")} vs airframe {target.size.ToString("F4")} @ " +
                  $"{target.center.ToString("F4")}");
    }

    /// <summary>Triangle count plus the bounds a BoxCollider on that module needs.</summary>
    class ModuleMeasure
    {
        public long tris;
        public Bounds localBounds;
    }

    /// <summary>
    /// Reads a module's own meshes once: how many triangles it costs and where its geometry sits in
    /// the module's local space. The bounds are converted out of world space on purpose - these
    /// modules come in at node scales of 0.005-0.09, and a world-sized box handed to the collider
    /// ended up ten times too big, so every module's hit box swallowed its neighbours.
    /// </summary>
    static ModuleMeasure MeasureModule(Transform part)
    {
        var measure = new ModuleMeasure();

        bool started = false;
        Bounds world = new Bounds();
        long tris = 0;

        foreach (var mr in part.GetComponentsInChildren<MeshRenderer>(true))
        {
            var mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;

            tris += mf.sharedMesh.triangles.Length / 3L;
            if (!started) { world = mr.bounds; started = true; }
            else world.Encapsulate(mr.bounds);
        }

        measure.tris = tris;

        if (!started)
        {
            measure.localBounds = new Bounds(Vector3.zero, Vector3.one * MinColliderSize);
            return measure;
        }

        // The minimum size is a real-world one, so it has to be applied before the conversion: these
        // modules live at node scales around 100, where a 0.02 local box is two millimetres across.
        Vector3 size = world.size;
        size = new Vector3(Mathf.Max(size.x, MinColliderSize),
                           Mathf.Max(size.y, MinColliderSize),
                           Mathf.Max(size.z, MinColliderSize));

        Vector3 centre = part.InverseTransformPoint(world.center);
        float sx = part.InverseTransformVector(new Vector3(size.x, 0f, 0f)).magnitude;
        float sy = part.InverseTransformVector(new Vector3(0f, size.y, 0f)).magnitude;
        float sz = part.InverseTransformVector(new Vector3(0f, 0f, size.z)).magnitude;
        measure.localBounds = new Bounds(centre, new Vector3(sx, sy, sz));
        return measure;
    }

    /// <summary>
    /// Scale for a child that has to render exactly like a source transform further away in the
    /// hierarchy: a local scale is relative to its parent, so the parent's own scale has to be
    /// divided out. Writing the absolute lossy scale there squares whatever the node carries.
    /// </summary>
    static Vector3 RelativeScale(Vector3 child, Vector3 parent)
    {
        return new Vector3(
            Mathf.Approximately(parent.x, 0f) ? 1f : child.x / parent.x,
            Mathf.Approximately(parent.y, 0f) ? 1f : child.y / parent.y,
            Mathf.Approximately(parent.z, 0f) ? 1f : child.z / parent.z);
    }

    static bool TryWorldBounds(Transform root, out Bounds bounds)
    {
        bool started = false;
        bounds = new Bounds();

        foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf == null || mf.sharedMesh == null) continue;
            if (!mf.gameObject.activeInHierarchy) continue;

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
        return started;
    }

    static float MaxExtent(Bounds b) => Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));

    /// <summary>
    /// Enlarges (or shrinks) an assembly around its own centre instead of around the hierarchy pivot.
    /// These packages keep every pivot at the model origin, up to half a metre from the geometry, so
    /// a plain localScale change would throw the assembly out of the spot it was just aligned to.
    /// </summary>
    static void ScaleAboutCentre(Transform root, float factor)
    {
        if (!TryWorldBounds(root, out Bounds before))
        {
            root.localScale = root.localScale * factor;
            Debug.LogWarning($"[test1.2] {root.name}: no bounds, scaled about the pivot instead");
            return;
        }

        Vector3 anchorWorld = before.center;
        Vector3 anchorLocal = root.InverseTransformPoint(anchorWorld);

        root.localScale = root.localScale * factor;

        Vector3 movedWorld = root.TransformPoint(anchorLocal);
        root.position += anchorWorld - movedWorld;

        if (TryWorldBounds(root, out Bounds after))
        {
            Debug.Log($"[test1.2] {root.name}: x{factor:F1} -> {after.size.ToString("F3")} m " +
                      $"across at {after.center.ToString("F3")} (was {before.size.ToString("F3")})");
        }
    }

    /// <summary>
    /// Makes a module read as an object hanging still in the room.
    ///
    /// Kinematic on purpose: a dynamic body with a box collider that overlaps its neighbours gets a
    /// little solver push every frame, and at these node scales that shows up as the whole assembly
    /// shivering while the head moves. A kinematic body cannot be moved by the simulation at all -
    /// only by the explicit transform writes the drag already does - and 'bodyWasKinematic' in
    /// PartToggleDrag then remembers to leave it that way after a drag.
    ///
    /// Shadow casting is switched off as well: the take-apart assemblies are several hundred thousand
    /// triangles, and casting them would draw all of it a second time into the shadow map every frame.
    /// </summary>
    static void SettleForDisplay(Transform part, Rigidbody body)
    {
        if (body != null) body.isKinematic = true;

        foreach (var mr in part.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (mr == null) continue;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    /// <summary>One instantiated local9 package plus the parts that were made grabbable in it.</summary>
    class LocalAssembly
    {
        public GameObject root;
        public Transform body;
        public List<Transform> modules = new List<Transform>();
        public List<PartToggleDrag> draggables = new List<PartToggleDrag>();
    }

    /// <summary>
    /// Instantiates the local9 package under the airframe and turns the requested modules into
    /// grabbable parts, with exactly the treatment the engine step uses: outline, world-sized box
    /// collider, body-relative home, ghost marker when it is cheap, and a PartToggleDrag on top.
    ///
    /// <paramref name="onlyNames"/> limits the instance to those modules (that is the engine-only
    /// assembly); <paramref name="fixedNames"/> modules stay visible but get nothing at all - no
    /// collider, no drag - so they hold their position as a fixed exhibit.
    /// </summary>
    static LocalAssembly BuildLocal9Assembly(GameObject prefab, Transform aircraft, string name,
                                             Material outlineMat, Material ghostMat,
                                             Material ghostActiveMat,
                                             string[] onlyNames, string[] fixedNames)
    {
        var asm = new LocalAssembly();

        var root = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely,
                                           InteractionMode.AutomatedAction);
        root.name = name;

        // Identity local transform under the airframe on purpose: this package was exported from the
        // same Blender objects, so it lands exactly where those modules sit inside aircraft.fbx.
        root.transform.SetParent(aircraft, false);
        root.transform.localPosition = Vector3.zero;
        root.transform.localRotation = Quaternion.identity;
        root.transform.localScale = Vector3.one;

        asm.root = root;

        if (onlyNames != null && onlyNames.Length > 0)
        {
            var keep = new HashSet<string>(onlyNames, StringComparer.OrdinalIgnoreCase);
            var doomed = new List<GameObject>();
            foreach (Transform child in root.transform)
            {
                if (child.GetComponentInChildren<MeshRenderer>(true) == null) continue;
                if (!keep.Contains(child.name)) doomed.Add(child.gameObject);
            }
            foreach (var go in doomed) UnityEngine.Object.DestroyImmediate(go);
            Debug.Log($"[{name}] trimmed to {root.transform.childCount} module(s)");
        }

        var fixedSet = new HashSet<string>(fixedNames ?? new string[0],
                                           StringComparer.OrdinalIgnoreCase);

        var modules = new List<Transform>();
        var pins = new List<Transform>();

        foreach (Transform child in root.transform)
        {
            if (child.GetComponentInChildren<MeshRenderer>(true) == null) continue;
            if (child.name == BodyName) { asm.body = child; continue; }
            if (child.name.IndexOf(PinToken, StringComparison.OrdinalIgnoreCase) >= 0) pins.Add(child);
            else modules.Add(child);
        }
        if (asm.body == null) asm.body = root.transform;

        // Measured before a single outline shell or rivet hangs off these modules: both would land
        // inside the bounds it reads.
        var measured = new Dictionary<Transform, ModuleMeasure>();
        long totalTris = 0;
        foreach (var m in modules)
        {
            var mm = MeasureModule(m);
            measured[m] = mm;
            totalTris += mm.tris;
        }

        // Rivets ride the module they sit on. The Blender collection decides the candidates first,
        // the same rule the airframe build uses: these modules all share one pivot cluster, so plain
        // proximity put every rivet on the tail skin.
        if (pins.Count > 0)
        {
            var groupOf = LoadGroupMap(Local9GroupsPath);
            int rehomed = 0;
            foreach (var pin in pins)
            {
                Vector3 c = RendererCentre(pin);
                string group;
                groupOf.TryGetValue(pin.name, out group);

                Transform best = null;
                float bestDist = float.MaxValue;
                foreach (var m in modules)
                {
                    if (!string.IsNullOrEmpty(group))
                    {
                        string mg;
                        groupOf.TryGetValue(m.name, out mg);
                        if (!string.Equals(mg, group, StringComparison.OrdinalIgnoreCase)) continue;
                    }
                    float d = Vector3.Distance(c, RendererCentre(m));
                    if (d < bestDist) { bestDist = d; best = m; }
                }
                if (best == null) continue;
                pin.SetParent(best, true);
                rehomed++;
                Debug.Log($"[{name}] pin {pin.name} [{group}] -> {best.name} ({bestDist * 1000f:F0} mm)");
            }
            Debug.Log($"[{name}] {rehomed}/{pins.Count} pin(s) parented onto their module");
        }

        foreach (var part in modules)
        {
            asm.modules.Add(part);

            if (fixedSet.Contains(part.name))
            {
                // Fixed exhibit: no collider means the hand ray passes straight through it, so it can
                // neither be hovered nor picked up, and it simply stays where the model puts it.
                SettleForDisplay(part, null);
                Debug.Log($"[{name}] {part.name}: fixed in place ({measured[part].tris} tris, not pickable)");
                continue;
            }

            ModuleMeasure mm = measured[part];

            var outline = AttachOutline(part, outlineMat);
            SettleForDisplay(part, ConfigureBody(part.gameObject, 0.5f));

            // Already clamped in world units by MeasureModule; clamping again here would be in the
            // module's own import space and swallow the value.
            var col = part.gameObject.AddComponent<BoxCollider>();
            col.center = mm.localBounds.center;
            col.size = mm.localBounds.size;

            var pi = part.gameObject.AddComponent<PartInteraction>();
            pi.outline = outline;
            pi.returnHome = true;
            pi.homeAnchor = asm.body;
            // 30 cm: dropping the part anywhere within a hand's width of its marker puts it back.
            pi.snapDistance = 0.30f;
            if (mm.tris <= GhostTriangleBudget)
            {
                pi.ghost = AttachGhost(asm.body, part, ghostMat);
                pi.ghostActiveMaterial = ghostActiveMat;
            }

            var drag = part.gameObject.AddComponent<PartToggleDrag>();
            drag.interaction = pi;
            asm.draggables.Add(drag);

            AttachFasteners(part, name);

            Debug.Log($"[{name}] {part.name}: {mm.tris} tris, collider={mm.localBounds.size.ToString("F3")}, " +
                      $"ghost={(pi.ghost != null ? "yes" : "no (too dense)")}");
        }

        Debug.Log($"[{name}] {asm.draggables.Count} draggable of {asm.modules.Count} module(s), " +
                  $"{totalTris} triangles");
        return asm;
    }

    /// <summary>
    /// Turns the pins that the assembly step re-parented onto <paramref name="panel"/> into
    /// removable fasteners, and gives the panel the group that keeps it in place until they are all
    /// out. A panel with no pins gets no group at all, so it stays liftable straight away - the
    /// take-apart is only a two-step job where the model actually has fasteners.
    /// </summary>
    static void AttachFasteners(Transform panel, string tag)
    {
        var bolts = new List<FastenerBolt>();

        foreach (Transform child in panel)
        {
            if (child.name.IndexOf(PinToken, StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (child.GetComponentInChildren<MeshRenderer>(true) == null) continue;

            var bolt = child.GetComponent<FastenerBolt>();
            if (bolt == null) bolt = child.gameObject.AddComponent<FastenerBolt>();
            EditorUtility.SetDirty(bolt);
            bolts.Add(bolt);
        }

        var group = panel.GetComponent<FastenerGroup>();
        if (bolts.Count == 0)
        {
            // Rebuild of a scene that used to fasten this panel: never leave a lock behind with
            // nothing left to undo it.
            if (group != null) UnityEngine.Object.DestroyImmediate(group);
            return;
        }

        if (group == null) group = panel.gameObject.AddComponent<FastenerGroup>();
        group.bolts = bolts.ToArray();
        // The whole set comes off in one gesture, so the tool that undoes it is a property of the
        // set, not of each pin.
        group.driverToolIndices = new[] { DriverToolIndex };
        EditorUtility.SetDirty(group);

        Debug.Log($"[{tag}] {panel.name}: {bolts.Count} pin(s) treated as ONE set -> undone with " +
                  $"'{ToolLabels[DriverToolIndex]}', panel stays fastened until the set is off");
    }

    /// <summary>Scene-wide lookup by exact name, optionally requiring a component on the object.</summary>
    static Transform FindSceneTransform(string objectName, Type required = null)
    {
        foreach (var root in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != objectName) continue;
                if (required != null && t.GetComponent(required) == null) continue;
                return t;
            }
        }
        return null;
    }

    /// <summary>
    /// Deliberately dumb scene: XR rig + one cube + a solid background. This exists to separate
    /// "the project cannot put anything on the headset at all" from "the aircraft scene is too
    /// heavy / trips something". Nothing from the demo is in it on purpose.
    /// </summary>
    [MenuItem("Tools/Aircraft/Build Minimal VR Test APK")]
    public static void BuildMinimalApk()
    {
        EnsureAndroidPicoLoader();

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var lightGo = new GameObject("Directional Light");
        var light = lightGo.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.2f;
        lightGo.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = "TestCube";
        cube.transform.position = new Vector3(0f, 1.4f, -1.5f);
        cube.transform.localScale = Vector3.one * 0.3f;
        UnityEngine.Object.DestroyImmediate(cube.GetComponent<Collider>());

        var originPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(OriginPrefabPath);
        if (originPrefab != null)
        {
            var origin = (GameObject)PrefabUtility.InstantiatePrefab(originPrefab);
            origin.name = "XR Origin (XR Rig)";
            DisableLocomotion(origin);
            var cam = origin.GetComponentInChildren<Camera>(true);
            if (cam != null)
            {
                // Opaque on purpose: a transparent background drags see-through into the test.
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.08f, 0.10f, 0.16f, 1f);
            }
        }

        if (!Directory.Exists("Assets/Scenes")) AssetDatabase.CreateFolder("Assets", "Scenes");
        string scenePath = "Assets/Scenes/MinimalVR.unity";
        EditorSceneManager.SaveScene(scene, scenePath);

        string buildDir = Path.GetFullPath("Builds");
        if (!Directory.Exists(buildDir)) Directory.CreateDirectory(buildDir);
        string apk = Path.Combine(buildDir, "MinimalVR.apk");

        // A separate package name so the test installs ALONGSIDE the demo instead of replacing it.
        var namedTarget = NamedBuildTarget.Android;
        string originalId = PlayerSettings.GetApplicationIdentifier(namedTarget);
        string originalName = PlayerSettings.productName;

        PlayerSettings.SetApplicationIdentifier(namedTarget, "com.defaultcompany.enginedemo.minimalvr");
        PlayerSettings.productName = "MinimalVR";

        BuildReport report;
        try
        {
            Debug.Log("[AircraftParts] ====== MINIMAL APK BUILD START: " + apk + " ======");
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = apk,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
            });
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(namedTarget, originalId);
            PlayerSettings.productName = originalName;
            AssetDatabase.SaveAssets();
        }

        Debug.Log($"[AircraftParts] ====== MINIMAL APK {report.summary.result}: {apk} " +
                  $"({report.summary.totalErrors} error(s), " +
                  $"{report.summary.totalTime.TotalSeconds:F0} s) ======");
    }

    [MenuItem("Tools/Aircraft/Build APK (PICO)")]
    public static void BuildApk() => BuildApkInternal(false);

    [MenuItem("Tools/Aircraft/Build And Run APK (PICO)")]
    public static void BuildApkAndRun() => BuildApkInternal(true);

    static void BuildApkInternal(bool autoRun)
    {
        // Unity 6's Android toolchain (Gradle 9 / AGP 9) refuses a project path with non-ASCII
        // characters and fails with "Invalid project path" before Gradle even starts. This project
        // lives under a Chinese folder, so building only works through an ASCII alias:
        //   subst X: "<project folder>"   then open / batch-build with X:\
        string projectDir = Path.GetDirectoryName(Application.dataPath);
        if (!string.IsNullOrEmpty(projectDir) && projectDir.Any(c => c > 127))
        {
            Debug.LogWarning("[AircraftParts] project path has non-ASCII characters (" + projectDir +
                             ") - the Android build will be rejected. Map it to an ASCII drive: " +
                             "subst X: \"" + projectDir + "\" and build from X:\\");
        }

        EnsureAndroidPicoLoader();

        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            Debug.Log("[AircraftParts] switching active build target to Android first...");
            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
                throw new InvalidOperationException("[AircraftParts] cannot switch to Android");
        }

        // Absolute, not relative: the batch pipeline runs with a different working directory and
        // BuildPipeline rejects the relative form with "Invalid project path".
        string buildDir = Path.GetFullPath("Builds");
        if (!Directory.Exists(buildDir)) Directory.CreateDirectory(buildDir);
        string path = Path.Combine(buildDir, "AircraftParts.apk");

        var options = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = path,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = autoRun ? BuildOptions.AutoRunPlayer : BuildOptions.None,
        };

        Debug.Log("[AircraftParts] ====== APK BUILD START: " + path + " ======");
        var report = BuildPipeline.BuildPlayer(options);
        var summary = report.summary;

        Debug.Log($"[AircraftParts] ====== APK BUILD {summary.result}: {path} " +
                  $"({summary.totalSize / (1024f * 1024f):F1} MB, {summary.totalErrors} error(s), " +
                  $"{summary.totalTime.TotalSeconds:F0} s) ======");

        if (summary.result != BuildResult.Succeeded)
            throw new InvalidOperationException("[AircraftParts] APK build failed: " + summary.result);
    }
}
