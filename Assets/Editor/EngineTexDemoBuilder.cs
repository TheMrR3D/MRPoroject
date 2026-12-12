using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// APK builder for the 发动机（贴图减面后） MR demo (PICO 4 Ultra).
///
/// Same interaction as the drag demo - the whole engine is one grabbable object, right trigger
/// only, rotation locked - but built from the newer model at full geometry density
/// (~1.35M triangles) with its 4096px textures.
///
/// Uses its own application id so it installs alongside the other demos instead of replacing
/// them.
///
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit \
///     -projectPath "D:\unityproj" \
///     -buildTarget Android \
///     -executeMethod EngineTexDemoBuilder.Build \
///     -logFile "D:\unityproj\Builds\tex_apk.txt"
/// </summary>
public static class EngineTexDemoBuilder
{
    const string ScenePath   = "Assets/Scenes/EngineDemoTexGrab.unity";
    const string ApkName     = "EngineTexDemo.apk";
    const string ProductName = "Engine MR Demo (Tex)";
    const string PackageId   = "com.defaultcompany.enginedemo.tex";
    const string OutDir      = "D:/UnityBuild/EngineTexDemo";

    public static void BuildAll()
    {
        EngineSceneBuilder.BuildTexGrabScene();
        Build();
    }

    public static void Build()
    {
        try
        {
            Debug.Log("[EngineTexDemoBuilder] ====== BUILD START ======");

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

            Debug.Log("[EngineTexDemoBuilder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[EngineTexDemoBuilder] Result: {summary.result}");
            Debug.Log($"[EngineTexDemoBuilder] Time:   {summary.totalTime.TotalMinutes:F1} min");
            Debug.Log($"[EngineTexDemoBuilder] Size:   {summary.totalSize / 1024.0 / 1024.0:F1} MB");
            Debug.Log($"[EngineTexDemoBuilder] Path:   {summary.outputPath}");
            Debug.Log($"[EngineTexDemoBuilder] Errors:   {summary.totalErrors}");

            if (summary.result != BuildResult.Succeeded)
                throw new Exception("Build failed: " + summary.result);

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log("[EngineTexDemoBuilder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[EngineTexDemoBuilder] BUILD FAILED: " + e);
            throw;
        }
    }
}
