using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Callbacks;
using UnityEngine;

namespace Holdem.Editor
{
    // The release menu selects a platform explicitly. Batch builds can still use -buildTarget.
    public static class PracticeBuild
    {
        public const string Scene = "Assets/Holdem/Scenes/Practice.unity";
        const string WebSite = @"E:\www\Holdem";

        // Run for both Build Settings and batch mode. Keep the self-contained host in
        // the player's data directory so a normal Windows build is ready to host.
        [PostProcessBuild(100)]
        public static void BundleWindowsHost(BuildTarget target, string output)
        {
            if (target != BuildTarget.StandaloneWindows64) return;
            string project = Path.GetDirectoryName(Application.dataPath);
            string script = Path.Combine(project, "Tools", "Publish-RoomServer.ps1");
            string folder = Path.GetDirectoryName(Path.GetFullPath(output));
            string player = Path.GetFileNameWithoutExtension(output);
            string web = Environment.GetEnvironmentVariable("HOLDEM_WEB_ROOT");
            if (string.IsNullOrWhiteSpace(web))
            {
                web = Path.GetFullPath(Path.Combine(folder, "..", "WebGL"));
                if (!File.Exists(Path.Combine(web, "index.html"))) web = Path.Combine(project, "Builds", "WebGL");
            }
            string shell = Application.platform == RuntimePlatform.WindowsEditor ? "powershell.exe" : "pwsh";
            var start = new System.Diagnostics.ProcessStartInfo {
                FileName = shell, WorkingDirectory = project, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \"{script}\" -WindowsOnly -WindowsRoot \"{folder}\" " +
                    $"-PlayerName \"{player}\" -PlayerVersion \"{PlayerSettings.bundleVersion}\" -WebRoot \"{web}\""
            };
            using (var job = System.Diagnostics.Process.Start(start))
            {
                // Drain both pipes while dotnet is running so a verbose restore cannot block Unity.
                var stdout = job.StandardOutput.ReadToEndAsync();
                var stderr = job.StandardError.ReadToEndAsync();
                if (!job.WaitForExit(600000))
                {
                    job.Kill();
                    throw new BuildFailedException("Timed out publishing the bundled Windows room server.");
                }
                string log = stdout.Result + stderr.Result;
                string host = Path.Combine(folder, player + "_Data", "RoomServer");
                if (job.ExitCode != 0 || !File.Exists(Path.Combine(host, "Holdem.RoomServer.exe")))
                    throw new BuildFailedException("Room server publish failed. Check .NET 10 SDK and PowerShell.\n" + log);
                if (!File.Exists(Path.Combine(host, "wwwroot", "index.html")))
                    Debug.LogWarning("PC hosting is available. Build matching WebGL first to include the browser game.");
                Debug.Log(log);
            }
        }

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
            WriteDownloadSize(output);
        }

        // Match the three URLs watched by downloadMeter. Unity's runtime
        // byte totals can be estimates when the server uses compression.
        static void WriteDownloadSize(string output)
        {
            string index = Path.Combine(output, "index.html");
            string html = File.ReadAllText(index);
            // Allow incremental builds to refresh an already populated label.
            var label = new Regex(@"(?<=<span id=""download-size"">)[^<]*(?=</span>)");
            if (!label.IsMatch(html)) throw new BuildFailedException("加载页缺少下载总大小标记");
            long bytes = 0;
            foreach (string key in new[] { "dataUrl", "frameworkUrl", "codeUrl" })
            {
                var match = Regex.Match(html, $@"\b{key}\s*:\s*['""]Build/([^/'""]+)['""]");
                if (!match.Success) throw new BuildFailedException("加载页缺少资源地址 " + key);
                var file = new FileInfo(Path.Combine(output, "Build", match.Groups[1].Value));
                if (!file.Exists || file.Length == 0) throw new BuildFailedException("加载资源不完整 " + file.Name);
                bytes += file.Length;
            }
            string megabytes = (bytes / 1_000_000d).ToString("F2", CultureInfo.InvariantCulture);
            File.WriteAllText(index, label.Replace(html, megabytes));
        }

        const string PcMenu = "Holdem/发布/PC端";
        const string WebMenu = "Holdem/发布/WebGL端";
        const string PendingKey = "Holdem.Practice.PendingPublish";
        static BuildTarget Pending => (BuildTarget)SessionState.GetInt(PendingKey, (int)BuildTarget.NoTarget);

        [MenuItem(PcMenu, false, 10)]
        public static void PublishPC() => Publish(BuildTarget.StandaloneWindows64);

        [MenuItem(WebMenu, false, 11)]
        public static void PublishWebGL() => Publish(BuildTarget.WebGL);

        [MenuItem(PcMenu, true)]
        [MenuItem(WebMenu, true)]
        static bool CanPublish() => !EditorApplication.isPlayingOrWillChangePlaymode &&
            !EditorApplication.isCompiling && !EditorApplication.isUpdating && !BuildPipeline.isBuildingPlayer &&
            Pending == BuildTarget.NoTarget;

        static void Publish(BuildTarget target)
        {
            if (!CanPublish()) return;
            if (EditorUserBuildSettings.activeBuildTarget == target)
            {
                BuildPlatform(target);
                return;
            }

            // WebGLInput and other platform assemblies become available only after the target switch.
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
                throw new BuildFailedException("请先在 Unity Hub 安装对应的构建模块 " + target);
            Debug.Log("正在切换平台，完成后自动发布 " + target);
            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(group, target))
                throw new BuildFailedException("未能切换构建平台 " + target);

            SessionState.SetInt(PendingKey, (int)target);
            SchedulePublish();
        }

        // Switching platforms may reload scripts. SessionState survives that reload,
        // and clearing the request before building prevents it from running twice.
        [InitializeOnLoadMethod]
        static void SchedulePublish()
        {
            if (Pending == BuildTarget.NoTarget) return;
            EditorApplication.delayCall -= ContinuePublish;
            EditorApplication.delayCall += ContinuePublish;
        }

        static void ContinuePublish()
        {
            var target = Pending;
            if (target == BuildTarget.NoTarget) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                SchedulePublish();
                return;
            }
            SessionState.EraseInt(PendingKey);
            if (!CanPublish() || EditorUtility.scriptCompilationFailed || EditorUserBuildSettings.activeBuildTarget != target)
                throw new BuildFailedException("平台切换未完成或编译失败，已取消发布 " + target);
            BuildPlatform(target);
        }

        [MenuItem("Holdem/Build current target")]
        public static void Build() => BuildPlatform(EditorUserBuildSettings.activeBuildTarget);

        static void BuildPlatform(BuildTarget platform)
        {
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

            var group = BuildPipeline.GetBuildTargetGroup(platform);
            string root = Environment.GetEnvironmentVariable("HOLDEM_OUTPUT") ?? "Builds";
            string path = Path.GetFullPath(Path.Combine(root, destination));
            // Keep the live WebGL preview intact while Unity is compiling. Custom
            // output directories are used by isolated tests and must never deploy.
            bool publishWeb = platform == BuildTarget.WebGL &&
                string.Equals(path, Path.GetFullPath("Builds/WebGL"), StringComparison.OrdinalIgnoreCase);
            string output = publishWeb ? Path.GetFullPath("Library/HoldemPublish/WebGL") : path;
            var options = new BuildPlayerOptions {
                scenes = new[] { Scene }, target = platform, targetGroup = group, locationPathName = output,
                options = BuildOptions.StrictMode
            };
            var report = BuildPipeline.BuildPlayer(options);
            if (report == null || report.summary.result != BuildResult.Succeeded || report.summary.platform != platform)
                throw new BuildFailedException("Practice build failed: " + platform + " " + report?.summary.result);
            if (publishWeb)
            {
                VerifyWebBuild(output);
                StagePCDownload(output);
                CopyWebFiles(output, path);
                if (Application.platform == RuntimePlatform.WindowsEditor)
                {
                    CopyWebFiles(path, WebSite);
                    Debug.Log("WebGL 已同步到 " + WebSite);
                }
            }
            Debug.Log("Practice build written to " + path);
        }

        // Stage the matching full distribution before touching either live site.
        // The same verifier is used for the isolated two-platform release workflow.
        static void StagePCDownload(string output)
        {
            string version = PlayerSettings.bundleVersion;
            if (!Version.TryParse(version, out var value) || value.Revision >= 0 || value.Build < 0)
                throw new BuildFailedException("无效的发布版本号");
            string file = Path.GetFullPath($"Builds/HoldemPractice-{version}-Windows-x64.zip");
            if (!File.Exists(file) || IsLink(file)) throw new BuildFailedException("请先准备同版 Windows 完整压缩包 " + file);
            string script = Path.GetFullPath("Tools/Publish-PCDownload.ps1");
            var start = new System.Diagnostics.ProcessStartInfo {
                FileName = Application.platform == RuntimePlatform.WindowsEditor ? "powershell.exe" : "pwsh",
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \"{script}\" -WebRoot \"{output}\" " +
                    $"-Package \"{file}\" -Version {version}"
            };
            using (var job = System.Diagnostics.Process.Start(start))
            {
                var stdout = job.StandardOutput.ReadToEndAsync();
                var stderr = job.StandardError.ReadToEndAsync();
                job.WaitForExit();
                if (job.ExitCode != 0 || !File.Exists(Path.Combine(output, "downloads", Path.GetFileName(file))))
                    throw new BuildFailedException("Windows 下载包验证失败，保留现有网页。\n" + stderr.Result);
                Debug.Log(stdout.Result);
            }
        }

        static void VerifyWebBuild(string folder)
        {
            foreach (string name in new[] { "index.html", "web.config", "Build/holdem-icon.png",
                "Build/WebGL.loader.js", "Build/WebGL.framework.js.unityweb", "Build/WebGL.data.unityweb",
                "Build/WebGL.wasm.unityweb" })
            {
                var file = new FileInfo(Path.Combine(folder, name));
                if (!file.Exists || file.Length == 0) throw new BuildFailedException("WebGL 发布文件不完整 " + name);
            }
            if (!File.ReadAllText(Path.Combine(folder, "index.html")).Contains("productVersion: \"" + PlayerSettings.bundleVersion + "\""))
                throw new BuildFailedException("WebGL 网页版本与项目版本不一致");
        }

        // Copy subdirectories before the entry page. Keep unrelated site files and never follow links.
        static void CopyWebFiles(string source, string destination)
        {
            Directory.CreateDirectory(destination);
            if (IsLink(source) || IsLink(destination)) throw new BuildFailedException("发布目录不能是链接 " + destination);
            foreach (string sub in Directory.GetDirectories(source).OrderBy(d => Path.GetFileName(d) != "downloads"))
                CopyWebFiles(sub, Path.Combine(destination, Path.GetFileName(sub)));
            foreach (string file in Directory.GetFiles(source).OrderBy(f => Path.GetFileName(f) == "index.html"))
            {
                string target = Path.Combine(destination, Path.GetFileName(file));
                if (IsLink(file) || (File.Exists(target) && IsLink(target)))
                    throw new BuildFailedException("发布文件不能是链接 " + target);
                if (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(file) == "index.html")
                {
                    string pending = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.Copy(file, pending);
                    if (File.Exists(target)) File.Replace(pending, target, null);
                    else File.Move(pending, target);
                }
                else File.Copy(file, target, true);
            }
        }

        static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
    }
}
