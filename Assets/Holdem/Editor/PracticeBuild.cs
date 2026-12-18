using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Holdem.Editor
{
    // Use the editor's active platform. Batch mode can select it with -buildTarget Win64 or WebGL.
    public static class PracticeBuild
    {
        public const string Scene = "Assets/Holdem/Scenes/Practice.unity";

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
