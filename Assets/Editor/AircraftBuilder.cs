using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// APK builder for the 完成体 demo. Same build settings as the toolbox/engine demos; own
/// application id so all three install side by side on the headset.
///
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit -projectPath "D:\unityproj" -buildTarget Android
///     -executeMethod AircraftBuilder.BuildAll -logFile "D:\unityproj\Builds\aircraft_apk.txt"
/// </summary>
public static class AircraftBuilder
{
    const string ScenePath   = "Assets/Scenes/AircraftDemo.unity";
    const string ApkName     = "Aircraft.apk";
    const string ProductName = "完成体飞机";
    const string PackageId   = "com.defaultcompany.enginedemo.aircraft";
    const string OutDir      = "D:/UnityBuild/Aircraft";

    public static void BuildAll()
    {
        AircraftSceneBuilder.BuildScene();
        Build();
    }

    public static void Build()
    {
        try
        {
            Debug.Log("[AircraftBuilder] ====== BUILD START ======");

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

            Debug.Log("[AircraftBuilder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[AircraftBuilder] Result: {summary.result}");
            Debug.Log($"[AircraftBuilder] Size:   {summary.totalSize / 1024.0 / 1024.0:F1} MB");
            Debug.Log($"[AircraftBuilder] Errors: {summary.totalErrors}");

            if (summary.result != BuildResult.Succeeded)
                throw new Exception("Build failed: " + summary.result);

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log($"[AircraftBuilder] APK size on disk: {fi.Length / 1024.0 / 1024.0:F1} MB");
            Debug.Log("[AircraftBuilder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[AircraftBuilder] BUILD FAILED: " + e);
            throw;
        }
    }
}
