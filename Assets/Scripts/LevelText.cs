using System;
using UnityEngine;

/// <summary>
/// Single source of truth for every step / hint sentence. Text lives in the same levels.csv as the
/// level parts: rows with 模型组 = 0, 模型 = key, 描述 = text. Keys used by the legacy course:
///
///   engine.step1            close-up entry
///   engine.step2..step7     A screws -> A clamps -> module -> B screws -> B clamps -> body
///   engine.done             course complete
///   tutorial.overview       overview hint (with look-around)
///   tutorial.overview.plain overview hint (no look-around)
///   tutorial.driver         pick the flat-blade driver
///   tutorial.pins           undo the rivet sets
///   tutorial.panels         lift the skin panels
///   tutorial.done           {0} = skin/engine word
///   tutorial.no.targets     {0} = skin/engine word
///   level.1, level.2 ...    optional level titles
///
/// Always pass the original sentence as fallback: a build without the config keeps behaving exactly
/// like the old hard-coded one, so this migration cannot break the existing demo APK.
/// </summary>
public static class LevelText
{
    public static string Get(string key, string fallback)
    {
        if (string.IsNullOrEmpty(key)) return fallback;
        string text;
        if (LevelConfig.Current.texts.TryGetValue(key, out text) && !string.IsNullOrEmpty(text))
            return text;
        return fallback;
    }

    /// <summary>string.Format on top of Get; falls back gracefully if a configured line has a bad
    /// placeholder (never throws inside a per-frame UI refresh).</summary>
    public static string Format(string key, string fallback, params object[] args)
    {
        string pattern = Get(key, fallback);
        if (args == null || args.Length == 0) return pattern;
        try { return string.Format(pattern, args); }
        catch (FormatException)
        {
            Debug.LogWarning("[LevelText] bad placeholder in '" + key + "': " + pattern);
            return fallback != null && fallback != pattern ? FormatFallback(fallback, args) : pattern;
        }
    }

    static string FormatFallback(string pattern, object[] args)
    {
        try { return string.Format(pattern, args); }
        catch (FormatException) { return pattern; }
    }

    public static void Reload() { /* config cache is owned by LevelConfig; kept for symmetry */ }
}
