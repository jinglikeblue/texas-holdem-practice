using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.Callbacks;
using UnityEngine;

namespace Holdem.Editor
{
    // Use the editor's active platform. Batch mode can select it with -buildTarget Win64 or WebGL.
    public static class PracticeBuild
    {
        public const string Scene = "Assets/Holdem/Scenes/Practice.unity";

        // The WebGL importer supplies a small, readable copy of the same application icon.
        // Put it beside the player data so both static hosting and room bundles include it.
        [PostProcessBuild]
        public static void WriteWebIcon(BuildTarget target, string output)
        {
            if (target != BuildTarget.WebGL || PlayerSettings.WebGL.template != "PROJECT:Practice") return;
            var icons = PlayerSettings.GetIconsForTargetGroup(BuildTargetGroup.Unknown);
            if (icons.Length == 0 || icons[0] == null || !icons[0].isReadable)
                throw new InvalidOperationException("The Practice template requires a readable default application icon.");

            File.WriteAllBytes(Path.Combine(output, "Build", "holdem-icon.png"), icons[0].EncodeToPNG());
        }

        [MenuItem("Holdem/Build current target")]
        public static void Build()
        {
            var platform = EditorUserBuildSettings.activeBuildTarget;
            string destination;
            switch (platform)
            {
                case BuildTarget.StandaloneWindows64:
                    destination = "Windows/HoldemPractice.exe";
                    break;
                case BuildTarget.WebGL:
                    destination = "WebGL";
                    break;
                default:
                    throw new InvalidOperationException("Select Windows x64 or WebGL in Build Settings.");
            }

            string root = Environment.GetEnvironmentVariable("HOLDEM_OUTPUT") ?? "Builds";
            string path = Path.GetFullPath(Path.Combine(root, destination));
            var options = new BuildPlayerOptions {
                scenes = new[] { Scene }, target = platform, locationPathName = path,
                options = BuildOptions.StrictMode
            };
            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Practice build failed: " + report.summary.result);
            Debug.Log("Practice build written to " + path);
        }
    }
}
