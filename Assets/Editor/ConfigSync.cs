using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Single source of truth for the level table is Assets/Config/levels.csv.
///
/// Resources.Load can only read assets that live inside a Resources folder, and that is also
/// true in built players (AssetDatabase is editor-only). So this postprocessor mirrors the
/// editable table into Assets/Resources/Config/levels.csv whenever it changes, and once when
/// the editor loads, keeping the runtime copy byte-identical without any manual step.
/// </summary>
public sealed class ConfigSync : AssetPostprocessor
{
    public const string SourcePath = "Assets/Config/levels.csv";
    public const string RuntimePath = "Assets/Resources/Config/levels.csv";

    const string SyncMenu = "Tools/Aircraft/Level Config/Sync Config To Resources";

    static bool pending;

    static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets,
                                       string[] movedAssets, string[] movedFromAssetPaths)
    {
        foreach (string path in importedAssets)
        {
            if (path == SourcePath)
            {
                Schedule();
                return;
            }
        }
    }

    [InitializeOnLoadMethod]
    static void OnEditorLoad() => Schedule();

    [MenuItem(SyncMenu, false, 21)]
    public static void SyncFromMenu() => Sync(true);

    /// <summary>Defer to the next editor update so we never import an asset during an import callback.</summary>
    static void Schedule()
    {
        if (pending) return;
        pending = true;
        EditorApplication.delayCall += () =>
        {
            pending = false;
            Sync(false);
        };
    }

    /// <summary>Copy the source table to the Resources folder when the bytes differ. Returns success.</summary>
    public static bool Sync(bool verbose)
    {
        string root = Path.GetDirectoryName(Application.dataPath);
        string src = Path.Combine(root, SourcePath.Replace('/', Path.DirectorySeparatorChar));
        string dst = Path.Combine(root, RuntimePath.Replace('/', Path.DirectorySeparatorChar));

        if (!File.Exists(src))
        {
            Debug.LogError("[ConfigSync] missing source table: " + SourcePath);
            return false;
        }

        byte[] bytes = File.ReadAllBytes(src);
        if (File.Exists(dst) && File.ReadAllBytes(dst).SequenceEqual(bytes))
        {
            if (verbose) Debug.Log("[ConfigSync] already up to date: " + RuntimePath);
            return true;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(dst));
        File.WriteAllBytes(dst, bytes);
        AssetDatabase.ImportAsset(RuntimePath, ImportAssetOptions.ForceUpdate);
        Debug.Log("[ConfigSync] synced " + SourcePath + " -> " + RuntimePath);
        return true;
    }
}
