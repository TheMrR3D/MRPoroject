using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// APK builder for "test1" (PICO 4 Ultra).
///
/// Based on the 贴图减面后 model with the same repaired PBR materials as EngineTexDemoBuilder,
/// but with two deliberate differences:
///   * the engine spawns at 1.0 m instead of 1.8 m - close enough to inspect the surface,
///   * either hand's index-finger trigger can drag it (no right-hand restriction).
///
/// Own application id, so it installs next to the other demos rather than replacing them.
///
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit \
///     -projectPath "D:\unityproj" \
///     -buildTarget Android \
///     -executeMethod EngineTest1Builder.Build \
///     -logFile "D:\unityproj\Builds\test1_apk.txt"
/// </summary>
public static class EngineTest1Builder
{
    const string ScenePath   = "Assets/Scenes/EngineDemoTest1.unity";
    const string ApkName     = "test1.apk";
    const string ProductName = "test1";
    const string PackageId   = "com.defaultcompany.enginedemo.test1";
    const string OutDir      = "D:/UnityBuild/EngineTest1";

    public static void BuildAll()
    {
        EngineSceneBuilder.BuildTest1Scene();
        Build();
    }

    public static void Build()
    {
        try
        {
            Debug.Log("[EngineTest1Builder] ====== BUILD START ======");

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

            Debug.Log("[EngineTest1Builder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[EngineTest1Builder] Result: {summary.result}");
            Debug.Log($"[EngineTest1Builder] Time:   {summary.totalTime.TotalMinutes:F1} min");
            Debug.Log($"[EngineTest1Builder] Size:   {summary.totalSize / 1024.0 / 1024.0:F1} MB");
            Debug.Log($"[EngineTest1Builder] Path:   {summary.outputPath}");
            Debug.Log($"[EngineTest1Builder] Errors:   {summary.totalErrors}");

            if (summary.result != BuildResult.Succeeded)
                throw new Exception("Build failed: " + summary.result);

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log("[EngineTest1Builder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[EngineTest1Builder] BUILD FAILED: " + e);
            throw;
        }
    }
}
