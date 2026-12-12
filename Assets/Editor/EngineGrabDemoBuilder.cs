using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Command-line APK builder for the drag-the-whole-engine MR demo (PICO 4 Ultra).
///
/// This is the companion to EngineDemoBuilder. It ships the SAME model and scene setup but
/// with the entire engine as one grabbable object, and - crucially - under a DIFFERENT
/// application id, so both demos can be installed on the headset at the same time instead of
/// one overwriting the other.
///
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit \
///     -projectPath "D:\unityproj" \
///     -buildTarget Android \
///     -executeMethod EngineGrabDemoBuilder.Build \
///     -logFile "D:\unityproj\Builds\grab_apk.txt"
/// </summary>
public static class EngineGrabDemoBuilder
{
    const string ScenePath   = "Assets/Scenes/EngineDemoGrab.unity";
    const string ApkName     = "EngineGrabDemo.apk";
    const string ProductName = "Engine MR Demo (Drag)";
    const string PackageId   = "com.defaultcompany.enginedemo.grab";
    const string OutDir      = "D:/UnityBuild/EngineGrabDemo";

    /// <summary>Rebuilds the grab scene (EngineSceneBuilder) then builds the APK in one run.
    /// Prefer running the scene build and the APK build in SEPARATE Unity sessions - see
    /// EngineSceneBuilder.BuildScene for why mixing a fresh FBX import with a scene build
    /// corrupts level0.</summary>
    public static void BuildAll()
    {
        EngineSceneBuilder.BuildGrabScene();
        Build();
    }

    public static void Build()
    {
        try
        {
            Debug.Log("[EngineGrabDemoBuilder] ====== BUILD START ======");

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

            Debug.Log("[EngineGrabDemoBuilder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[EngineGrabDemoBuilder] Result: {summary.result}");
            Debug.Log($"[EngineGrabDemoBuilder] Time:   {summary.totalTime.TotalMinutes:F1} min");
            Debug.Log($"[EngineGrabDemoBuilder] Size:   {summary.totalSize / 1024.0 / 1024.0:F1} MB");
            Debug.Log($"[EngineGrabDemoBuilder] Path:   {summary.outputPath}");
            Debug.Log($"[EngineGrabDemoBuilder] Errors:   {summary.totalErrors}");

            if (summary.result != BuildResult.Succeeded)
                throw new Exception("Build failed: " + summary.result);

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log("[EngineGrabDemoBuilder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[EngineGrabDemoBuilder] BUILD FAILED: " + e);
            throw;
        }
    }
}
