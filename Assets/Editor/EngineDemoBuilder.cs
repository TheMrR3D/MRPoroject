using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Command-line APK builder for the Engine MR demo (PICO 4 Ultra).
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit \
///     -projectPath "D:\unity项目\My project (2)" \
///     -buildTarget Android \
///     -executeMethod EngineDemoBuilder.Build \
///     -logFile "D:\unity项目\My project (2)\Builds\build_log.txt"
/// </summary>
public static class EngineDemoBuilder
{
    const string ScenePath  = "Assets/Scenes/EngineDemo.unity";
    const string ApkName    = "EngineDemo.apk";
    const string ProductName = "Engine MR Demo";
    const string PackageId  = "com.defaultcompany.enginedemo";
    const string OutDir     = "D:/UnityBuild/EngineDemo";

    /// <summary>Rebuilds the scene (EngineSceneBuilder) then builds the APK in one run.</summary>
    public static void BuildAll()
    {
        EngineSceneBuilder.BuildScene();
        Build();
    }

    public static void Build()
    {
        try
        {
            Debug.Log("[EngineDemoBuilder] ====== BUILD START ======");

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

            Debug.Log("[EngineDemoBuilder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[EngineDemoBuilder] Result: {summary.result}");
            Debug.Log($"[EngineDemoBuilder] Time:   {summary.totalTime.TotalMinutes:F1} min");
            Debug.Log($"[EngineDemoBuilder] Size:   {summary.totalSize / 1024.0 / 1024.0:F1} MB");
            Debug.Log($"[EngineDemoBuilder] Path:   {summary.outputPath}");
            Debug.Log($"[EngineDemoBuilder] Errors:   {summary.totalErrors}");
            Debug.Log($"[EngineDemoBuilder] Warnings: {summary.totalWarnings}");

            if (summary.result != BuildResult.Succeeded)
                throw new Exception("Build failed: " + summary.result);

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log("[EngineDemoBuilder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[EngineDemoBuilder] BUILD FAILED: " + e);
            throw;
        }
    }
}