using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// APK builder for the interactive aircraft (test3-style take-apart demo). Own application id so it
/// installs next to the plain showcase builds.
///
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit -projectPath "D:\unityproj" -buildTarget Android
///     -executeMethod AircraftPartsBuilder.BuildAll -logFile "D:\unityproj\Builds\aircraft_parts.txt"
/// </summary>
public static class AircraftPartsBuilder
{
    const string ScenePath   = "Assets/Scenes/AircraftPartsDemo.unity";
    const string ApkName     = "AircraftParts.apk";
    const string ProductName = "飞机拆解";
    const string PackageId   = "com.defaultcompany.enginedemo.aircraftparts";
    const string OutDir      = "D:/UnityBuild/AircraftParts";

    public static void BuildAll()
    {
        AircraftPartsSceneBuilder.BuildScene();
        Build();
    }

    public static void Build()
    {
        try
        {
            Debug.Log("[AircraftPartsBuilder] ====== BUILD START ======");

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

            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = outPath,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = BuildOptions.None
            };

            Debug.Log("[AircraftPartsBuilder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[AircraftPartsBuilder] Result: {summary.result}");
            Debug.Log($"[AircraftPartsBuilder] Errors: {summary.totalErrors}");
            if (summary.result != BuildResult.Succeeded)
                throw new Exception("Build failed: " + summary.result);

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log($"[AircraftPartsBuilder] APK size on disk: {fi.Length / 1024.0 / 1024.0:F1} MB");
            Debug.Log("[AircraftPartsBuilder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[AircraftPartsBuilder] BUILD FAILED: " + e);
            throw;
        }
    }
}
