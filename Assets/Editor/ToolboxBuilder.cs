using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// APK builder for the 工具箱 demo. Same build settings as <see cref="EngineBuilder"/> so the two
/// apps can sit side by side on the headset; separate application id so they install alongside.
///
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit -projectPath "D:\unityproj" -buildTarget Android
///     -executeMethod ToolboxBuilder.BuildAll -logFile "D:\unityproj\Builds\toolbox_apk.txt"
/// </summary>
public static class ToolboxBuilder
{
    const string ScenePath   = "Assets/Scenes/ToolboxDemo.unity";
    const string ApkName     = "Toolbox.apk";
    const string ProductName = "工具箱";
    const string PackageId   = "com.defaultcompany.enginedemo.toolbox";
    const string OutDir      = "D:/UnityBuild/Toolbox";

    public static void BuildAll()
    {
        ToolboxSceneBuilder.BuildScene();
        Build();
    }

    public static void Build()
    {
        try
        {
            Debug.Log("[ToolboxBuilder] ====== BUILD START ======");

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

            Debug.Log("[ToolboxBuilder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[ToolboxBuilder] Result: {summary.result}");
            Debug.Log($"[ToolboxBuilder] Size:   {summary.totalSize / 1024.0 / 1024.0:F1} MB");
            Debug.Log($"[ToolboxBuilder] Errors: {summary.totalErrors}");

            if (summary.result != BuildResult.Succeeded)
                throw new Exception("Build failed: " + summary.result);

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log($"[ToolboxBuilder] APK size on disk: {fi.Length / 1024.0 / 1024.0:F1} MB");
            Debug.Log("[ToolboxBuilder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[ToolboxBuilder] BUILD FAILED: " + e);
            throw;
        }
    }
}
