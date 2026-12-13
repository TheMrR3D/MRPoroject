using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

/// <summary>
/// Table-driven level configuration. One CSV row is one part placement, matching the columns of
/// the "MR 模型文档" sheet:
///
///   id, 模型, 模型组, 安装顺序, 模型路径, 模型放大倍率,
///   最终位置模型坐标(x:y:z), 最终位置的模型旋转(x:y:z), 描述,
///   起始位置(x:y:z), 起始旋转(x:y:z), 起始倍率(x:y:z),
///   飞行时长(秒), 飞行延迟(秒), 飞行曲线, 飞行弧高(m), 步骤间隔(秒)
///
/// The first 9 columns are the original "MR 模型文档" sheet (描述 is the extra text column).
/// Columns 10..17 are optional: a 9-column export still parses and behaves exactly like the old
/// instant-placement system, so an old sheet can be dropped in unchanged.
///
/// 模型组 (group) is the level. 安装顺序 (order) is the step inside that level. Rows whose group
/// is TextGroup (0) carry no model and are pure text entries: 模型 is the key, 描述 is the text.
/// That lets the same sheet own both the level parts and every step sentence that used to be hard
/// coded in EngineCourse / AircraftTutorial.
///
/// Deliberately a plain POCO layer: no ScriptableObject, no inspector wiring, so an exported CSV
/// from the online sheet can be dropped into Assets/Config and used as-is. ConfigSync mirrors it
/// into Assets/Resources/Config so Resources.Load still works in built players.
/// </summary>
public static class LevelConfig
{
    /// <summary>Group id reserved for text-only rows (no model, 模型 = key, 描述 = text).</summary>
    public const int TextGroup = 0;

    /// <summary>Runtime path for Resources.Load. Must stay under a Resources folder; the file there
    /// is a byte-identical mirror of Assets/Config/levels.csv maintained by ConfigSync.</summary>
    public const string DefaultResourcePath = "Config/levels";
    public const string ExternalFileName = "Levels/levels.csv";

    /// <summary>How a part travels from its start pose to its final pose.</summary>
    public enum FlightCurve
    {
        /// <summary>Snap to the final pose (the legacy behaviour).</summary>
        Instant,
        Linear,
        EaseIn,
        EaseOut,
        EaseInOut,
        /// <summary>EaseInOut plus an upward arc of 飞行弧高 metres.</summary>
        Arc
    }

    /// <summary>Start pose + flight parameters, all optional columns. Empty = legacy behaviour.</summary>
    public sealed class Flight
    {
        public bool hasStartPosition;
        public Vector3 startPosition;
        public bool hasStartEuler;
        public Vector3 startEuler;
        public bool hasStartScale;
        public Vector3 startScale;

        public float duration;      // 飞行时长(秒)
        public float delay;         // 飞行延迟(秒)
        public float arcHeight;     // 飞行弧高(m)
        public float stepInterval;  // 步骤间隔(秒), used by LevelDirector.autoPlay
        public FlightCurve curve = FlightCurve.Instant;

        public bool Animated => duration > 0f && curve != FlightCurve.Instant;
    }

    public sealed class Part
    {
        public int id;
        public string model = "";
        public int group;
        public int order;
        public string modelPath = "";
        /// <summary>模型放大倍率: a single number, or x:y:z (the engine FBX has non-uniform screws).</summary>
        public Vector3 scale = Vector3.one;
        public Vector3 finalPosition;
        public Vector3 finalEuler;
        public string description = "";
        public int rowIndex;
        public readonly Flight flight = new Flight();

        /// <summary>Absolute start position, or final position + fallbackOffset when the column is empty.</summary>
        public Vector3 StartPosition(Vector3 fallbackOffset) =>
            flight.hasStartPosition ? flight.startPosition : finalPosition + fallbackOffset;
        public Vector3 StartEuler => flight.hasStartEuler ? flight.startEuler : finalEuler;
        public Vector3 StartScale => flight.hasStartScale ? flight.startScale : scale;
    }

    public sealed class Level
    {
        public int group;
        public readonly List<Part> parts = new List<Part>();

        public string Title
        {
            get
            {
                // A text row named "level.<group>" wins, otherwise a plain "第 N 关".
                string key = "level." + group;
                string text = LevelText.Get(key, null);
                return string.IsNullOrEmpty(text) ? "第 " + group + " 关" : text;
            }
        }
    }

    public sealed class Set
    {
        public readonly List<Level> levels = new List<Level>();
        public readonly Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly List<string> warnings = new List<string>();

        public int LevelCount => levels.Count;

        public Level Find(int group)
        {
            for (int i = 0; i < levels.Count; i++)
                if (levels[i].group == group) return levels[i];
            return null;
        }

        public int IndexOf(int group)
        {
            for (int i = 0; i < levels.Count; i++)
                if (levels[i].group == group) return i;
            return -1;
        }
    }

    static Set cached;

    /// <summary>Loads the config once. External override (persistentDataPath) wins over the packed
    /// TextAsset, so parameters can be changed on a headset without rebuilding the APK.</summary>
    public static Set Current
    {
        get
        {
            if (cached == null) cached = Load();
            return cached;
        }
    }

    public static void Reload()
    {
        cached = null;
        LevelText.Reload();
    }

    public static Set Load()
    {
        string csv = null;
        string origin = "";

        string external = System.IO.Path.Combine(Application.persistentDataPath, ExternalFileName);
        try
        {
            if (System.IO.File.Exists(external))
            {
                csv = System.IO.File.ReadAllText(external, Encoding.UTF8);
                origin = external;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[LevelConfig] cannot read external config: " + e.Message);
        }

        if (csv == null)
        {
            var asset = Resources.Load<TextAsset>(DefaultResourcePath);
            if (asset != null)
            {
                csv = asset.text;
                origin = "Resources/" + DefaultResourcePath + ".csv";
            }
        }

        if (string.IsNullOrEmpty(csv))
        {
            Debug.LogWarning("[LevelConfig] no config found at Resources/" + DefaultResourcePath +
                             " or " + external + " - using empty config");
            return new Set();
        }

        Set set = Parse(csv);
        Debug.Log("[LevelConfig] loaded " + set.LevelCount + " level(s), " + set.texts.Count +
                  " text(s) from " + origin +
                  (set.warnings.Count > 0 ? " (" + set.warnings.Count + " warning(s))" : ""));
        for (int i = 0; i < set.warnings.Count && i < 20; i++)
            Debug.LogWarning("[LevelConfig] " + set.warnings[i]);
        return set;
    }

    /// <summary>RFC4180-ish CSV parse: quoted fields, escaped quotes, CRLF/LF, UTF-8 BOM.
    /// Static so the editor importer validates exactly the same bytes the runtime reads.</summary>
    public static Set Parse(string csv)
    {
        var set = new Set();
        if (csv == null) return set;
        if (csv.Length > 0 && csv[0] == '\uFEFF') csv = csv.Substring(1);

        List<string[]> rows = ParseRows(csv);
        if (rows.Count == 0) return set;

        // Header is matched by name when possible, so reordered / renamed sheets still work;
        // falls back to positional when a column is missing.
        string[] header = rows[0];
        var col = ColumnMap(header);
        var seenIds = new HashSet<int>();
        var seenOrders = new Dictionary<int, HashSet<int>>();

        for (int r = 1; r < rows.Count; r++)
        {
            string[] row = rows[r];
            if (IsBlank(row)) continue;

            string Get(string key, int fallback)
            {
                int i;
                if (!col.TryGetValue(key, out i)) i = fallback;
                return i >= 0 && i < row.Length ? row[i].Trim() : "";
            }

            var part = new Part { rowIndex = r };
            int.TryParse(Get("id", 0), NumberStyles.Integer, CultureInfo.InvariantCulture, out part.id);
            part.model = Get("模型", 1);
            int.TryParse(Get("模型组", 2), NumberStyles.Integer, CultureInfo.InvariantCulture, out part.group);
            int.TryParse(Get("安装顺序", 3), NumberStyles.Integer, CultureInfo.InvariantCulture, out part.order);
            part.modelPath = Get("模型路径", 4);
            part.scale = ParseScale(Get("模型放大倍率", 5), r, set);
            part.finalPosition = ParseVec3(Get("最终位置", 6), r, set);
            part.finalEuler = ParseVec3(Get("最终旋转", 7), r, set);
            // Sheets store line breaks as a literal \n inside the cell.
            part.description = Get("描述", 8).Replace("\\n", "\n");
            ParseFlight(part, Get, r, set);

            if (part.group == TextGroup)
            {
                if (string.IsNullOrEmpty(part.model))
                    set.warnings.Add("row " + (r + 1) + ": text row without a key");
                else
                    set.texts[part.model] = part.description;
                continue;
            }

            if (part.id > 0 && !seenIds.Add(part.id))
                set.warnings.Add("row " + (r + 1) + ": duplicate id " + part.id);
            if (string.IsNullOrEmpty(part.model))
                set.warnings.Add("row " + (r + 1) + ": empty 模型");
            if (string.IsNullOrEmpty(part.modelPath))
                set.warnings.Add("row " + (r + 1) + ": empty 模型路径 (" + part.model + ")");

            HashSet<int> orders;
            if (!seenOrders.TryGetValue(part.group, out orders))
            {
                orders = new HashSet<int>();
                seenOrders[part.group] = orders;
            }
            if (!orders.Add(part.order))
                set.warnings.Add("row " + (r + 1) + ": duplicate 安装顺序 " + part.order + " in group " + part.group);

            Level level = set.Find(part.group);
            if (level == null)
            {
                level = new Level { group = part.group };
                set.levels.Add(level);
            }
            level.parts.Add(part);
        }

        set.levels.Sort((a, b) => a.group.CompareTo(b.group));
        foreach (var level in set.levels)
            level.parts.Sort((a, b) => a.order != b.order ? a.order.CompareTo(b.order) : a.id.CompareTo(b.id));

        return set;
    }

    static void ParseFlight(Part part, Func<string, int, string> get, int row, Set set)
    {
        var f = part.flight;
        string p = get("起始位置", 9);
        if (!string.IsNullOrEmpty(p))
        {
            f.hasStartPosition = true;
            f.startPosition = ParseVec3(p, row, set);
        }
        string e = get("起始旋转", 10);
        if (!string.IsNullOrEmpty(e))
        {
            f.hasStartEuler = true;
            f.startEuler = ParseVec3(e, row, set);
        }
        string s = get("起始倍率", 11);
        if (!string.IsNullOrEmpty(s))
        {
            f.hasStartScale = true;
            f.startScale = ParseScale(s, row, set);
        }

        f.duration = ParseFloat(get("飞行时长", 12), row, set, "飞行时长");
        f.delay = ParseFloat(get("飞行延迟", 13), row, set, "飞行延迟");
        f.arcHeight = ParseFloat(get("飞行弧高", 15), row, set, "飞行弧高");
        f.stepInterval = ParseFloat(get("步骤间隔", 16), row, set, "步骤间隔");
        if (f.duration < 0f) { Warn(row, set, "negative 飞行时长 '" + f.duration + "'"); f.duration = 0f; }
        if (f.delay < 0f) { Warn(row, set, "negative 飞行延迟 '" + f.delay + "'"); f.delay = 0f; }
        if (f.stepInterval < 0f) { Warn(row, set, "negative 步骤间隔 '" + f.stepInterval + "'"); f.stepInterval = 0f; }

        string curve = get("飞行曲线", 14).Trim();
        if (!string.IsNullOrEmpty(curve))
        {
            switch (curve.ToLowerInvariant())
            {
                case "instant": case "瞬间": case "none": case "0": f.curve = FlightCurve.Instant; break;
                case "linear": case "线性": case "1": f.curve = FlightCurve.Linear; break;
                case "easein": case "缓入": f.curve = FlightCurve.EaseIn; break;
                case "easeout": case "缓出": f.curve = FlightCurve.EaseOut; break;
                case "easeinout": case "smoothstep": case "缓入缓出": f.curve = FlightCurve.EaseInOut; break;
                case "arc": case "弧线": case "抛物线": f.curve = FlightCurve.Arc; break;
                default:
                    Warn(row, set, "unknown 飞行曲线 '" + curve + "', using EaseInOut");
                    f.curve = FlightCurve.EaseInOut;
                    break;
            }
        }
        else if (f.duration > 0f)
        {
            f.curve = f.arcHeight != 0f ? FlightCurve.Arc : FlightCurve.EaseInOut;
        }

        if (f.duration <= 0f && f.curve != FlightCurve.Instant)
            Warn(row, set, "飞行曲线 is '" + f.curve + "' but 飞行时长 is empty/0 - the part will snap instantly");
        if (f.arcHeight != 0f && f.curve != FlightCurve.Arc)
            Warn(row, set, "飞行弧高 is set but 飞行曲线 is not 'arc' - arc height will be ignored");
    }

    static float ParseFloat(string raw, int row, Set set, string column)
    {
        if (string.IsNullOrEmpty(raw)) return 0f;
        float v;
        if (float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
        Warn(row, set, "bad " + column + " '" + raw + "'");
        return 0f;
    }

    static void Warn(int row, Set set, string message) => set.warnings.Add("row " + (row + 1) + ": " + message);

    static Vector3 ParseScale(string raw, int row, Set set)
    {
        if (string.IsNullOrEmpty(raw)) return Vector3.one;
        if (raw.IndexOf(':') < 0)
        {
            float v;
            if (float.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0f)
                return Vector3.one * v;
            set.warnings.Add("row " + (row + 1) + ": bad 模型放大倍率 '" + raw + "'");
            return Vector3.one;
        }
        Vector3 v3 = ParseVec3(raw, row, set);
        if (v3.x <= 0f && v3.y <= 0f && v3.z <= 0f) return Vector3.one;
        return v3;
    }

    static Vector3 ParseVec3(string raw, int row, Set set)
    {
        if (string.IsNullOrEmpty(raw)) return Vector3.zero;
        string[] bits = raw.Split(':');
        if (bits.Length < 2)
        {
            set.warnings.Add("row " + (row + 1) + ": bad vector '" + raw + "' (want x:y:z)");
            return Vector3.zero;
        }
        float x = 0f, y = 0f, z = 0f;
        bool ok = float.TryParse(bits[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out x) &&
                  float.TryParse(bits[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out y);
        if (bits.Length > 2 && !string.IsNullOrEmpty(bits[2].Trim()))
            ok &= float.TryParse(bits[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out z);
        if (!ok) set.warnings.Add("row " + (row + 1) + ": bad vector '" + raw + "' (want x:y:z)");
        return ok ? new Vector3(x, y, z) : Vector3.zero;
    }

    /// <summary>Column lookup by header text; tolerates the sheet's "(x:y:z)" suffixes and the
    /// common typo "(x:y:)" in the rotation header.</summary>
    static Dictionary<string, int> ColumnMap(string[] header)
    {
        var map = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < header.Length; i++)
        {
            string h = (header[i] ?? "").Trim().TrimStart('\uFEFF');
            string key = null;
            if (h == "id") key = "id";
            else if (h == "模型") key = "模型";
            else if (h == "模型组" || h == "关卡") key = "模型组";
            else if (h == "安装顺序" || h == "步骤") key = "安装顺序";
            else if (h == "模型路径") key = "模型路径";
            else if (h == "模型放大倍率" || h == "缩放") key = "模型放大倍率";
            // Rotation headers start with the same words as the position headers, so match them
            // first - otherwise "最终位置的模型旋转(x:y:z)" would be claimed by "最终位置".
            else if (h.StartsWith("最终位置的模型旋转", StringComparison.Ordinal) ||
                     h.StartsWith("最终旋转", StringComparison.Ordinal)) key = "最终旋转";
            else if (h.StartsWith("最终位置", StringComparison.Ordinal)) key = "最终位置";
            else if (h == "描述" || h == "步骤描述") key = "描述";
            else if (h.StartsWith("起始位置的模型旋转", StringComparison.Ordinal) ||
                     h.StartsWith("起始旋转", StringComparison.Ordinal)) key = "起始旋转";
            else if (h.StartsWith("起始位置", StringComparison.Ordinal)) key = "起始位置";
            else if (h.StartsWith("起始倍率", StringComparison.Ordinal)) key = "起始倍率";
            else if (h.StartsWith("飞行时长", StringComparison.Ordinal)) key = "飞行时长";
            else if (h.StartsWith("飞行延迟", StringComparison.Ordinal)) key = "飞行延迟";
            else if (h.StartsWith("飞行曲线", StringComparison.Ordinal)) key = "飞行曲线";
            else if (h.StartsWith("飞行弧高", StringComparison.Ordinal)) key = "飞行弧高";
            else if (h.StartsWith("步骤间隔", StringComparison.Ordinal)) key = "步骤间隔";
            if (key != null && !map.ContainsKey(key)) map[key] = i;
        }
        return map;
    }

    static bool IsBlank(string[] row)
    {
        for (int i = 0; i < row.Length; i++)
            if (!string.IsNullOrWhiteSpace(row[i])) return false;
        return true;
    }

    static List<string[]> ParseRows(string csv)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        bool quoted = false;

        for (int i = 0; i < csv.Length; i++)
        {
            char c = csv[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"') { field.Append('"'); i++; }
                    else quoted = false;
                }
                else field.Append(c);
                continue;
            }

            if (c == '"' && field.Length == 0) { quoted = true; continue; }
            if (c == ',') { row.Add(field.ToString()); field.Length = 0; continue; }
            if (c == '\r' || c == '\n')
            {
                if (c == '\r' && i + 1 < csv.Length && csv[i + 1] == '\n') i++;
                row.Add(field.ToString());
                field.Length = 0;
                rows.Add(row.ToArray());
                row.Clear();
                continue;
            }
            field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row.ToArray());
        }
        return rows;
    }

    /// <summary>Resources-friendly load path: strips Assets/, Resources/ and the extension.</summary>
    public static string ToResourcePath(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        string p = raw.Replace('\\', '/').Trim();
        if (p.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) p = p.Substring("Assets/".Length);
        int ri = p.IndexOf("Resources/", StringComparison.OrdinalIgnoreCase);
        if (ri >= 0) p = p.Substring(ri + "Resources/".Length);
        foreach (string ext in new[] { ".prefab", ".fbx", ".FBX", ".obj" })
            if (p.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) { p = p.Substring(0, p.Length - ext.Length); break; }
        return p;
    }
}
