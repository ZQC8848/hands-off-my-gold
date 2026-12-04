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
    const string k_ReleaseApk = "Builds/CallMeMerlin-pico-release.apk";

    // Development build: Debug.isDebugBuild is true, so every shop item costs 1, levels are short
    // and the debug diagnostics run.
    [MenuItem("Tools/PicoSwan/Build Dev APK")]
    public static void BuildDev() => Build(k_DevApk, BuildOptions.Development, "dev");

    // Release build: real prices, real level length, no debug diagnostics.
    // Signed with the same machine-local keystore as the dev build, so it installs over it.
    [MenuItem("Tools/PicoSwan/Build Release APK")]
    public static void BuildRelease() => Build(k_ReleaseApk, BuildOptions.None, "release");

    static void Build(string apk, BuildOptions buildOptions, string label)
    {
        DevKeystoreLoader.Apply();

        bool strict = Environment.GetEnvironmentVariable("PICO_STRICT_VARIANTS") == "1";
        bool previousStrict = PlayerSettings.strictShaderVariantMatching;
        PlayerSettings.strictShaderVariantMatching = strict;
        // Device logs: no stack traces for Log/Warning (each one costs a stack walk and floods logcat);
        // errors and exceptions keep theirs. Restored after the build so the project settings stay unchanged.
        var previousLog = PlayerSettings.GetStackTraceLogType(LogType.Log);
        var previousWarning = PlayerSettings.GetStackTraceLogType(LogType.Warning);
        PlayerSettings.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
        PlayerSettings.SetStackTraceLogType(LogType.Warning, StackTraceLogType.None);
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
                locationPathName = apk,
                target = BuildTarget.Android,
                options = buildOptions,
            };
            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            Debug.Log($"[PicoBuild] {label} {summary.result} scenes={string.Join(",", scenes)} strict={strict} size={summary.totalSize} time={summary.totalTime} errors={summary.totalErrors}");
            if (Application.isBatchMode && summary.result != BuildResult.Succeeded)
                EditorApplication.Exit(1);
        }
        finally
        {
            PlayerSettings.SetStackTraceLogType(LogType.Log, previousLog);
            PlayerSettings.SetStackTraceLogType(LogType.Warning, previousWarning);
            PlayerSettings.strictShaderVariantMatching = previousStrict;
        }
    }
}
