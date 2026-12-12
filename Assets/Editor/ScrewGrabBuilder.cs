using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Command-line APK builder for the Screw & Nut grab demo (PICO 4 Ultra).
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit \
///     -projectPath "D:\unity项目\My project (2)" \
///     -buildTarget Android \
///     -executeMethod ScrewGrabBuilder.Build \
///     -logFile "D:\unity项目\My project (2)\Builds\build_log.txt"
/// </summary>
public static class ScrewGrabBuilder
{
    const string ScenePath = "Assets/Scenes/ScrewDemo.unity";
    const string ApkName = "ScrewGrabDemo.apk";
    const string ProductName = "Screw Grab Demo";
    const string PackageId = "com.defaultcompany.screwgrabdemo";

    public static void Build()
    {
        try
        {
            Debug.Log("[ScrewGrabBuilder] ====== BUILD START ======");

            // ---- Player settings for Android ----
            PlayerSettings.productName = ProductName;

            // Android identifier via generic setter (Android is the only target here)
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, PackageId);

            // Scripting backend IL2CPP + ARM64 (already set in project, force to be safe)
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;

            // PICO SDK requires Android API level >= 29
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;

            // PICO SDK requires plain Activity (not GameActivity)
            PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.Activity;

            // Disable splash / optimize for a quick clean build
            PlayerSettings.SplashScreen.show = false;

            // ---- Build ----
            if (!Directory.Exists("Builds"))
                Directory.CreateDirectory("Builds");
            string outPath = Path.GetFullPath(Path.Combine("Builds", ApkName));

            // Make sure our scene is the only one in build settings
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

            Debug.Log("[ScrewGrabBuilder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[ScrewGrabBuilder] Result: {summary.result}");
            Debug.Log($"[ScrewGrabBuilder] Time: {summary.totalTime.TotalMinutes:F1} min");
            Debug.Log($"[ScrewGrabBuilder] Size: {summary.totalSize / 1024.0 / 1024.0:F1} MB");
            Debug.Log($"[ScrewGrabBuilder] Output: {summary.outputPath}");
            Debug.Log($"[ScrewGrabBuilder] Errors: {summary.totalErrors}");
            Debug.Log($"[ScrewGrabBuilder] Warnings: {summary.totalWarnings}");

            if (summary.result != BuildResult.Succeeded)
                throw new Exception($"Build failed: {summary.result}");

            // ---- Post-build: also dump file info ----
            var fi = new FileInfo(outPath);
            Debug.Log($"[ScrewGrabBuilder] APK exists: {fi.Exists}, size: {fi.Length / 1024.0 / 1024.0:F1} MB");

            // Exit code: Unity batch returns non-zero when an exception escapes.
            // Throw so callers can detect failure.
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log("[ScrewGrabBuilder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[ScrewGrabBuilder] BUILD FAILED: " + e);
            // Re-throw to set a non-zero exit code in batch mode.
            throw;
        }
    }
}
