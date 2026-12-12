using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// APK builder for "test3" (PICO 4 Ultra).
///
/// Interaction model (see EngineSceneBuilder.MakeInteractiveParts):
///   * hovering a part with a controller ray or a hand lights a green silhouette outline,
///   * the body is dragged by a handle sitting on its underside platform - a collider around
///     the whole body would have enclosed the link rods and made them ungrabbable,
///   * the two link rods and the intake leave a pale red ghost at their original position once
///     moved, and snap back to it when released within PartInteraction.snapDistance.
///
/// Own application id, so it installs alongside the other demos.
///
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit \
///     -projectPath "D:\unityproj" \
///     -buildTarget Android \
///     -executeMethod EngineTest3Builder.Build \
///     -logFile "D:\unityproj\Builds\test3_apk.txt"
/// </summary>
public static class EngineTest3Builder
{
    const string ScenePath   = "Assets/Scenes/EngineDemoTest3.unity";
    const string ApkName     = "test3.apk";
    const string ProductName = "test3";
    const string PackageId   = "com.defaultcompany.enginedemo.test3";
    const string OutDir      = "D:/UnityBuild/EngineTest3";

    public static void BuildAll()
    {
        EngineSceneBuilder.BuildTest3Scene();
        Build();
    }

    public static void Build()
    {
        try
        {
            Debug.Log("[EngineTest3Builder] ====== BUILD START ======");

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
                // TEMPORARY: a development build is marked debuggable, and that is the only way
                // adb can read the diagnostic log PartInteraction writes into the app's data
                // directory - those files are owned by the app and unreadable from the shell.
                // Restore BuildOptions.None once the snap-back behaviour is confirmed.
                options = BuildOptions.Development
            };

            Debug.Log("[EngineTest3Builder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[EngineTest3Builder] Result: {summary.result}");
            Debug.Log($"[EngineTest3Builder] Time:   {summary.totalTime.TotalMinutes:F1} min");
            Debug.Log($"[EngineTest3Builder] Size:   {summary.totalSize / 1024.0 / 1024.0:F1} MB");
            Debug.Log($"[EngineTest3Builder] Path:   {summary.outputPath}");
            Debug.Log($"[EngineTest3Builder] Errors:   {summary.totalErrors}");

            if (summary.result != BuildResult.Succeeded)
                throw new Exception("Build failed: " + summary.result);

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log("[EngineTest3Builder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[EngineTest3Builder] BUILD FAILED: " + e);
            throw;
        }
    }
}
