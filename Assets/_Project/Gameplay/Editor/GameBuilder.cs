using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Menu "punchAR > Build Windows": builds Builds/punchAR/punchAR.exe (folder is git-ignored) from
// Main.unity. The scene is passed here, so it does not depend on the list in Build Settings.
// The game only receives UDP: start Python separately (python -m punchar.main).
public static class GameBuilder
{
    public const string ExePath = "Builds/punchAR/punchAR.exe";
    static readonly string[] Scenes = { "Assets/Scenes/Main.unity" };

    [MenuItem("punchAR/Build Windows")]
    public static void BuildWindows()
    {
        var report = Build();
        if (report.summary.result == BuildResult.Succeeded) EditorUtility.RevealInFinder(ExePath);
    }

    public static BuildReport Build()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ExePath));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = Scenes,
            locationPathName = ExePath,
            target = BuildTarget.StandaloneWindows64,
            targetGroup = BuildTargetGroup.Standalone,
        });
        var s = report.summary;
        string text = $"[GameBuilder] {s.result}: {ExePath}, {s.totalSize / 1048576} MB, " +
                      $"{s.totalTime.TotalSeconds:0} s, {s.totalErrors} errors";
        if (s.result == BuildResult.Succeeded) Debug.Log(text);
        else Debug.LogError(text);
        return report;
    }
}
