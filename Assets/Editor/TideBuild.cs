using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class TideBuild
{
    [MenuItem("StarTide/Build Windows")]
    public static void QueueBuild() => EditorApplication.delayCall += Windows;

    [MenuItem("StarTide/Build Android APK")]
    public static void QueueAndroid() => EditorApplication.delayCall += Android;

    [MenuItem("StarTide/Close QA", true)]
    public static bool IsBatch() => Application.isBatchMode;

    [MenuItem("StarTide/Close QA")]
    public static void EndQA()
    {
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(0);
    }

    public static void Windows() => Build(BuildTarget.StandaloneWindows64, "Builds/StarTide/StarTide.exe");

    // Keep the installed desktop build intact while testing phone UI on a PC.
    public static void MobilePreview() => Build(BuildTarget.StandaloneWindows64, "Builds/AndroidQA/StarTide.exe");

    public static void Android() => Build(BuildTarget.Android, "Builds/Android/StarTide.apk");

    private static void Build(BuildTarget target, string outputPath)
    {
        bool android = target == BuildTarget.Android;
        BuildTargetGroup group = android ? BuildTargetGroup.Android : BuildTargetGroup.Standalone;
        var named = android ? NamedBuildTarget.Android : NamedBuildTarget.Standalone;
        var backend = android ? ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x;
        string label = android ? "Android IL2CPP" : "Windows x64 Mono";
        if (!BuildPipeline.IsBuildTargetSupported(group, target))
            throw new InvalidOperationException($"Install {target} build support for Unity {Application.unityVersion}.");

        string[] scenes = EditorBuildSettings.scenes
            .Where(scene => scene.enabled && !string.IsNullOrWhiteSpace(scene.path))
            .Select(scene => scene.path)
            .ToArray();

        if (scenes.Length == 0)
        {
            throw new InvalidOperationException("No enabled scenes found in EditorBuildSettings.scenes.");
        }

        foreach (string scenePath in scenes)
        {
            if (!File.Exists(scenePath))
            {
                throw new FileNotFoundException(
                    $"Enabled build scene does not exist: '{scenePath}'.",
                    scenePath);
            }
        }

        if (EditorUserBuildSettings.activeBuildTarget != target)
        {
            if (Application.isBatchMode)
                throw new InvalidOperationException($"Launch Unity with -buildTarget {(android ? "Android" : "Win64")}.");
            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(group, target))
                throw new InvalidOperationException($"Failed to switch active build target to {target}.");
        }

        if (PlayerSettings.GetScriptingBackend(named) != backend)
            PlayerSettings.SetScriptingBackend(named, backend);
        if (android)
        {
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            PlayerSettings.Android.buildApkPerCpuArchitecture = false;
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64 | AndroidArchitecture.ARMv7;
            if (!File.Exists("Assets/Resources/StarTideSC.ttf"))
                throw new FileNotFoundException("Missing bundled Chinese UI font.");
        }

        string outputDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outputDir))
        {
            Directory.CreateDirectory(outputDir);
        }

        BuildPlayerOptions buildOptions = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = outputPath,
            targetGroup = group,
            target = target,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(buildOptions);
        if (report == null)
        {
            throw new InvalidOperationException("BuildPipeline.BuildPlayer returned a null BuildReport.");
        }

        BuildSummary summary = report.summary;
        if (summary.result != BuildResult.Succeeded)
        {
            throw new InvalidOperationException(
                $"{label} build failed: result={summary.result}, " +
                $"totalErrors={summary.totalErrors}, totalWarnings={summary.totalWarnings}, " +
                $"outputPath='{summary.outputPath}'.");
        }

        if (!File.Exists(outputPath))
        {
            throw new FileNotFoundException(
                $"Build reported Succeeded, but output is missing at '{outputPath}'.",
                outputPath);
        }

        Debug.Log(
            $"{label} build succeeded: outputPath='{summary.outputPath}', " +
            $"totalSize={summary.totalSize} bytes, totalTime={summary.totalTime}, " +
            $"totalWarnings={summary.totalWarnings}.");
    }
}
