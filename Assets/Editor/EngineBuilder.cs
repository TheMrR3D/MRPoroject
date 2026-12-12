using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// APK builder for "发动机" (PICO 4 Ultra).
///
/// Identical to test2 in every way that shows up in the headset - same model, same whole-engine
/// drag interaction, same 1.0 m placement, rotation locked - so that the only difference between
/// the two apps is how good the model looks.
///
/// That difference lives in the textures, not the mesh. The source geometry is already maxed out:
/// engine_tex2.fbx carries 1,351,382 triangles, which is every triangle the Blender source can
/// produce (the original Sketchfab asset is only 340,548). What WAS being thrown away is texture
/// resolution - the Android platform override capped every map at 2048x2048 with compressionQuality
/// 50, discarding 16x of the 8192x8192 base colour before it ever reached the display.
/// TextureQualityUpgrade raises that to 4096 at quality 100.
///
/// Own application id, so it installs alongside test2 for a side-by-side comparison.
///
/// Usage (batch mode):
///   Unity.exe -batchmode -nographics -quit \
///     -projectPath "D:\unityproj" \
///     -buildTarget Android \
///     -executeMethod EngineBuilder.BuildAll \
///     -logFile "D:\unityproj\Builds\engine_apk.txt"
/// </summary>
public static class EngineBuilder
{
    const string ScenePath   = "Assets/Scenes/EngineDemoEngine.unity";
    const string ApkName     = "Engine.apk";
    const string ProductName = "发动机";
    const string PackageId   = "com.defaultcompany.enginedemo.engine";
    const string OutDir      = "D:/UnityBuild/Engine";

    public static void BuildAll()
    {
        EngineSceneBuilder.BuildEngineScene();
        Build();
    }

    public static void Build()
    {
        try
        {
            Debug.Log("[EngineBuilder] ====== BUILD START ======");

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

            Debug.Log("[EngineBuilder] Building APK -> " + outPath);
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            Debug.Log($"[EngineBuilder] Result: {summary.result}");
            Debug.Log($"[EngineBuilder] Time:   {summary.totalTime.TotalMinutes:F1} min");
            Debug.Log($"[EngineBuilder] Size:   {summary.totalSize / 1024.0 / 1024.0:F1} MB");
            Debug.Log($"[EngineBuilder] Path:   {summary.outputPath}");
            Debug.Log($"[EngineBuilder] Errors: {summary.totalErrors}");

            if (summary.result != BuildResult.Succeeded)
                throw new Exception("Build failed: " + summary.result);

            var fi = new FileInfo(outPath);
            if (!fi.Exists || fi.Length < 1024 * 1024)
                throw new Exception("APK missing or too small after build.");

            Debug.Log($"[EngineBuilder] APK size on disk: {fi.Length / 1024.0 / 1024.0:F1} MB");
            Debug.Log("[EngineBuilder] ====== BUILD SUCCESS ======");
        }
        catch (Exception e)
        {
            Debug.LogError("[EngineBuilder] BUILD FAILED: " + e);
            throw;
        }
    }
}
