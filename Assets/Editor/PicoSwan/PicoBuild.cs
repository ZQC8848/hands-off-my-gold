using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Android builds for PICO, usable from the menu or from batchmode:
//   Unity -batchmode -quit -projectPath <path> -executeMethod PicoBuild.BuildDev
// Set PICO_STRICT_VARIANTS=1 to turn on strict shader variant matching for the build,
// so the player logs every missing shader variant instead of silently picking the closest one.
static class PicoBuild
{
    const string k_DevApk = "Builds/CallMeMerlin-pico-dev.apk";

    [MenuItem("Tools/PicoSwan/Build Dev APK")]
    public static void BuildDev()
    {
        DevKeystoreLoader.Apply();

        bool strict = Environment.GetEnvironmentVariable("PICO_STRICT_VARIANTS") == "1";
        bool previousStrict = PlayerSettings.strictShaderVariantMatching;
        PlayerSettings.strictShaderVariantMatching = strict;
        try
        {
            // PICO_SCENES=Assets/A.unity;Assets/B.unity builds only those scenes instead of Build Settings.
            var sceneOverride = Environment.GetEnvironmentVariable("PICO_SCENES");
            var scenes = string.IsNullOrEmpty(sceneOverride)
                ? EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray()
                : sceneOverride.Split(';', StringSplitOptions.RemoveEmptyEntries);
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = k_DevApk,
                target = BuildTarget.Android,
                options = BuildOptions.Development,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            Debug.Log($"[PicoBuild] {summary.result} scenes={string.Join(",", scenes)} strict={strict} size={summary.totalSize} time={summary.totalTime} errors={summary.totalErrors}");
            if (Application.isBatchMode && summary.result != BuildResult.Succeeded)
                EditorApplication.Exit(1);
        }
        finally
        {
            PlayerSettings.strictShaderVariantMatching = previousStrict;
        }
    }
}
