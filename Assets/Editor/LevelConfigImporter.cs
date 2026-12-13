using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor side of the table-driven level system. The CSV in Assets/Config is the single source
/// of truth; ConfigSync mirrors it into Resources/Config so runtime loads it from there.
/// These tools only validate the table, turn FBX sub-meshes into Resources-loadable prefabs and
/// optionally bake a level into the open scene (a packaging optimisation, not a requirement).
///
/// Menu: Tools / Aircraft / Level Config / ...
/// </summary>
public static class LevelConfigImporter
{
    const string CsvPath = "Assets/Config/levels.csv";
    const string ModelsDir = "Assets/Resources/Models";
    const string SourceFbx = "Assets/Models/EngineV21/engine_v21.fbx";
    /// <summary>Must match LevelDirector.defaultStartOffset when baking a start-pose scene.</summary>
    static readonly Vector3 DefaultStartOffset = new Vector3(0f, -0.25f, 0.55f);

    const string Menu = "Tools/Aircraft/Level Config/";

    static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

    [MenuItem(Menu + "Open Config CSV", false, 1)]
    public static void OpenConfig()
    {
        if (!File.Exists(Abs(CsvPath)))
        {
            Debug.LogError("[LevelConfig] missing " + CsvPath);
            return;
        }
        AssetDatabase.OpenAsset(AssetDatabase.LoadAssetAtPath<TextAsset>(CsvPath));
    }

    [MenuItem(Menu + "Validate Config", false, 2)]
    public static void Validate()
    {
        string csv = File.ReadAllText(Abs(CsvPath), Encoding.UTF8);
        var set = LevelConfig.Parse(csv);
        int parts = 0;
        foreach (var level in set.levels) parts += level.parts.Count;

        Debug.Log("[LevelConfig] ===== VALIDATE =====");
        Debug.Log("[LevelConfig] " + set.LevelCount + " level(s), " + parts + " part(s), " +
                  set.texts.Count + " text(s)");
        int animated = 0;
        foreach (var level in set.levels)
        {
            Debug.Log("[LevelConfig] level " + level.group + " '" + level.Title + "': " +
                      level.parts.Count + " step(s)");
            foreach (var part in level.parts)
            {
                if (part.flight.Animated) animated++;
                Debug.Log("[LevelConfig]   step " + part.order + " " + part.model +
                          " start " + (part.flight.hasStartPosition ? part.flight.startPosition.ToString("F3") : "(default offset)") +
                          " -> final " + part.finalPosition.ToString("F3") +
                          " | " + (part.flight.Animated
                              ? part.flight.curve + " " + part.flight.duration + "s delay " + part.flight.delay +
                                "s arc " + part.flight.arcHeight + "m interval " + part.flight.stepInterval + "s"
                              : "instant"));
            }
        }
        Debug.Log("[LevelConfig] " + animated + "/" + parts + " part(s) have a flight animation");

        int missing = 0;
        foreach (var level in set.levels)
            foreach (var part in level.parts)
            {
                string res = LevelConfig.ToResourcePath(part.modelPath);
                if (Resources.Load<GameObject>(res) == null)
                {
                    missing++;
                    Debug.LogWarning("[LevelConfig] missing model: " + part.model + " -> " + res +
                                     " (row " + (part.rowIndex + 1) + ")");
                }
            }
        foreach (var w in set.warnings) Debug.LogWarning("[LevelConfig] " + w);
        Debug.Log("[LevelConfig] ===== " + set.warnings.Count + " warning(s), " + missing +
                  " missing Resources model(s) =====");
        if (missing > 0)
            Debug.Log("[LevelConfig] run 'Bake Resources Models' to generate the prefabs from " + SourceFbx);
    }

    [MenuItem(Menu + "Bake Resources Models", false, 3)]
    public static void BakeModels() => BakeModels(false);

    [MenuItem(Menu + "Bake Resources Models (Force)", false, 4)]
    public static void BakeModelsForce() => BakeModels(true);

    /// <summary>
    /// The runtime cannot load an FBX file, only imported assets. This takes every 模型 name in the
    /// sheet, finds the matching child inside the engine FBX and saves it as an individual prefab in
    /// Assets/Resources/Models, so 模型路径 in the sheet resolves through Resources.Load.
    /// Replace a model later by overwriting its prefab (or pointing 模型路径 somewhere else).
    /// </summary>
    public static void BakeModels(bool force)
    {
        if (!Directory.Exists(Abs(ModelsDir))) Directory.CreateDirectory(Abs(ModelsDir));

        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(SourceFbx);
        if (fbx == null)
        {
            Debug.LogError("[LevelConfig] source FBX not found: " + SourceFbx);
            return;
        }

        string csv = File.ReadAllText(Abs(CsvPath), Encoding.UTF8);
        var set = LevelConfig.Parse(csv);
        var names = new HashSet<string>();
        foreach (var level in set.levels)
            foreach (var part in level.parts)
                if (!string.IsNullOrEmpty(part.model)) names.Add(part.model);

        int made = 0, skipped = 0, failed = 0;
        foreach (string name in names)
        {
            string path = ModelsDir + "/" + name + ".prefab";
            if (!force && AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) { skipped++; continue; }

            Transform child = FindChild(fbx.transform, name);
            if (child == null)
            {
                failed++;
                Debug.LogWarning("[LevelConfig] no child '" + name + "' in " + SourceFbx);
                continue;
            }

            var temp = new GameObject(name);
            try
            {
                var copy = UnityEngine.Object.Instantiate(child.gameObject, temp.transform);
                copy.name = name;
                copy.transform.localPosition = Vector3.zero;
                copy.transform.localRotation = Quaternion.identity;
                copy.transform.localScale = Vector3.one;
                PrefabUtility.SaveAsPrefabAsset(temp, path);
                made++;
            }
            catch (Exception e)
            {
                failed++;
                Debug.LogError("[LevelConfig] bake '" + name + "' failed: " + e.Message);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[LevelConfig] baked " + made + " prefab(s), skipped " + skipped +
                  ", failed " + failed + " -> " + ModelsDir);
    }

    static Transform FindChild(Transform root, string name)
    {
        if (root.name == name) return root;
        for (int i = 0; i < root.childCount; i++)
        {
            var hit = FindChild(root.GetChild(i), name);
            if (hit != null) return hit;
        }
        return null;
    }

    [MenuItem(Menu + "Add Level Director To Scene", false, 10)]
    public static void AddDirector()
    {
        if (UnityEngine.Object.FindAnyObjectByType<LevelDirector>() != null)
        {
            Debug.Log("[LevelConfig] scene already has a LevelDirector");
            return;
        }
        var go = new GameObject("LevelSystem");
        go.AddComponent<LevelDirector>();
        go.AddComponent<LevelSelector>();
        go.AddComponent<LevelHud>();
        EditorUtility.SetDirty(go);
        Debug.Log("[LevelConfig] added LevelSystem (LevelDirector + LevelSelector + LevelHud) to the open scene");
    }

    /// <summary>Optional: materialise one level's parts into the open scene with their final
    /// transforms. Useful for packages that must avoid any run-time Resources load.</summary>
    [MenuItem(Menu + "Bake Level 1 Into Scene", false, 11)]
    public static void BakeFirstLevel() => BakeLevelIntoScene(1);

    [MenuItem(Menu + "Bake Level 1 At Start Pose", false, 12)]
    public static void BakeFirstLevelStartPose() => BakeLevelIntoScene(1, true);

    [MenuItem(Menu + "Print Column Guide", false, 20)]
    public static void PrintColumnGuide()
    {
        string[] guide =
        {
            "id                  行 id（同一表内唯一）",
            "模型                零件名 / 文本行的键（FBX 子网格名）",
            "模型组              关卡号；0 = 纯文本行（不是零件）",
            "安装顺序            关内步骤序号，从小到大依次加装",
            "模型路径            Resources 相对路径，如 Assets/Resources/Models/X.prefab",
            "模型放大倍率        单值或 x:y:z（最终倍率）",
            "最终位置模型坐标(x:y:z)   米，最终位置",
            "最终位置的模型旋转(x:y:z) 欧拉角度；兼容两轴 (x:y:) 自动补 z=0",
            "描述                该步骤说明；可写 \\n 换行、{0} 占位符",
            "起始位置(x:y:z)     零件待装位置；留空 = 最终位置 + 默认偏移",
            "起始旋转(x:y:z)     待装旋转；留空 = 最终旋转",
            "起始倍率(x:y:z)     待装倍率；留空 = 最终倍率",
            "飞行时长(秒)        起始→最终的飞行时间；0/空 = 瞬间到位",
            "飞行延迟(秒)        触发后延迟多久起飞",
            "飞行曲线            instant/linear/easeIn/easeOut/easeInOut/arc（或 瞬间/线性/弧线）",
            "飞行弧高(m)         curve=arc 时的抬升高度；其它曲线忽略",
            "步骤间隔(秒)         自动播放(autoPlay)时，本步落位后等多久再装下一步",
        };
        Debug.Log("[LevelConfig] ===== COLUMN GUIDE (append columns 10-17 to the online sheet) =====");
        for (int i = 0; i < guide.Length; i++) Debug.Log("[LevelConfig] " + (i + 1) + ". " + guide[i]);
        Debug.Log("[LevelConfig] 9-column sheets remain valid; every extra column is optional.");
    }

    public static void BakeLevelIntoScene(int group) => BakeLevelIntoScene(group, false);

    /// <summary>startPose = true bakes the parts at their configured start pose (ready to fly in),
    /// false bakes them at their final pose (the finished assembly).</summary>
    public static void BakeLevelIntoScene(int group, bool startPose)
    {
        string csv = File.ReadAllText(Abs(CsvPath), Encoding.UTF8);
        var set = LevelConfig.Parse(csv);
        var level = set.Find(group);
        if (level == null)
        {
            Debug.LogError("[LevelConfig] no level with 模型组=" + group);
            return;
        }

        var root = new GameObject("Level_" + group + "_" + level.Title);
        int ok = 0;
        foreach (var part in level.parts)
        {
            string assetPath = part.modelPath.Replace('\\', '/');
            if (!assetPath.StartsWith("Assets/", StringComparison.Ordinal)) assetPath = "Assets/" + assetPath.TrimStart('/');
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
            {
                Debug.LogWarning("[LevelConfig] cannot bake '" + part.model + "': " + assetPath);
                continue;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, root.transform);
            go.name = part.model;
            go.transform.localPosition = startPose ? part.StartPosition(DefaultStartOffset) : part.finalPosition;
            go.transform.localEulerAngles = startPose ? part.StartEuler : part.finalEuler;
            go.transform.localScale = startPose ? part.StartScale : part.scale;
            ok++;
        }
        EditorUtility.SetDirty(root);
        Debug.Log("[LevelConfig] baked level " + group + ": " + ok + "/" + level.parts.Count +
                  " part(s) at " + (startPose ? "START" : "FINAL") + " pose");
    }

    static string Abs(string assetPath) => Path.Combine(ProjectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
}
