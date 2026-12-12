using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// APK builder for "test2" (PICO 4 Ultra).
///
/// Same interaction as test1 - whole engine draggable, either hand's index-finger trigger,
/// spawned at 1.0 m, rotation locked - but built from the re-exported model.
///
/// The difference is in the asset: the export script used to clear object rotations with
/// rotation_euler, which does nothing for these quaternion-rotated Meshy parts, so three of
/// the four pieces came out rotated into the wrong place (the nacelle ended up ~4 units off
/// to the side). process_engine_tex.py now resets the transform with matrix_basis and verifies
/// every part's position against the Blender source before it will export.
///
/// Own application id, so it installs alongside the other demos.
///
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit \
///     -projectPath "D:\unityproj" \
///     -buildTarget Android \
///     -executeMethod EngineTest2Builder.Build \
///     -logFile "D:\unityproj\Builds\test2_apk.txt"
/// </summary>
public static class EngineTest2Builder
{
    const string ScenePath   = "Assets/Scenes/EngineDemoTest2.unity";
    const string ApkName     = "test2.apk";
    const string ProductName = "test2";
    const string PackageId   = "com.defaultcompany.enginedemo.test2";
    const string OutDir      = "D:/UnityBuild/EngineTest2";

    public static void BuildAll()
    {
        EngineSceneBuilder.BuildTest2Scene();
        Build();
    }

    public static void Build()
    {
        try
        {
            Debug.Log("[EngineTest2Builder] ====== BUILD START ======");

            PlayerSettings.productName = ProductName;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, PackageId);

            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;

            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.Activity;

            PlayerSettings.SplashScreen.show = false;

            if (!Directory.Exists(OutDir)) Directory.CreateDirectory(OutDir);
            string outPath = Path.GetFullPath(Path.Combine(OutDir, ApkName));

            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = outPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None
            };

            Debug.Log("[EngineTest2Builder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[EngineTest2Builder] Result: {summary.result}");
            Debug.Log($"[EngineTest2Builder] Time:   {summary.totalTime.TotalMinutes:F1} min");
            Debug.Log($"[EngineTest2Builder] Size:   {summary.totalSize / 1024.0 / 1024.0:F1} MB");
            Debug.Log($"[EngineTest2Builder] Path:   {summary.outputPath}");
            Debug.Log($"[EngineTest2Builder] Errors:   {summary.totalErrors}");

            if (summary.result != BuildResult.Succeeded)
                throw new Exception("Build failed: " + summary.result);

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log("[EngineTest2Builder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[EngineTest2Builder] BUILD FAILED: " + e);
            throw;
        }
    }
}
