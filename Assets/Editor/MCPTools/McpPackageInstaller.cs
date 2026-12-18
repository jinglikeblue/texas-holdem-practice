using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;

namespace SAOEditor
{
    /// <summary>在缺少 MCP 包时确认安装，并在 Unity 加载插件后继续原开窗请求。</summary>
    [InitializeOnLoad]
    internal static class McpPackageInstaller
    {
        /// <summary>用 UPM 包名区分真正的 MCP 插件。</summary>
        private const string PackageName = "com.coplaydev.unity-mcp";

        /// <summary>缺包时安装本项目验证过的 10.3.0 完整修订。</summary>
        private const string PackageSource = "https://github.com/CoplayDev/unity-mcp.git?path=/MCPForUnity#81542a7e86292b5c4c21b1782c5af23b567f45ce";

        /// <summary>在本编辑器进程内跨域保存用户已确认安装和待开窗意图。</summary>
        private const string PendingKey = "SAO.McpToolbar.PackageInstallDeadline";

        /// <summary>区分等待外部导入的点击和已由本入口确认的安装。</summary>
        private const string ImportOnlyKey = "SAO.McpToolbar.PackageImportOnly";

        /// <summary>Unity 正常完成包注册和编译所允许的最长恢复等待。</summary>
        private static readonly TimeSpan LoadTimeout = TimeSpan.FromMinutes(5);

        /// <summary>已注册的包信息，仅在点击入口和包注册变化时更新。</summary>
        private static PackageInfo _package;

        /// <summary>当前包已解析的可选运行时适配。</summary>
        private static McpForUnityApi _api;

        /// <summary>记录当前域是否已尝试绑定，避免不兼容版本在绘制时重复反射。</summary>
        private static bool _apiResolved;

        /// <summary>本域提交的 UPM 请求，域重载后由包注册状态确认结果。</summary>
        private static AddRequest _request;

        /// <summary>当前等待包就绪的期限，默认值表示没有待续操作。</summary>
        private static DateTime _deadline;

        /// <summary>未发起安装，仅等待 Unity 完成当前导入的点击请求。</summary>
        private static bool _waitingForImport;

        /// <summary>Unity 后台任务 ID，负值表示没有安装进度。</summary>
        private static int _progressId = -1;

        /// <summary>上一次发布的进度文案，避免每帧重复更新任务列表。</summary>
        private static string _description;

        /// <summary>当前已注册的 MCP 是否存在。</summary>
        internal static bool IsInstalled => _package != null;

        /// <summary>供工具栏加载图标的 Unity 虚拟包路径。</summary>
        internal static string AssetPath => _package?.assetPath;

        /// <summary>包注册后按需绑定插件 API，缺包时无需加载任何插件类型。</summary>
        internal static McpForUnityApi Api
        {
            get
            {
                if (_package != null && !_apiResolved && !EditorApplication.isCompiling && !EditorApplication.isUpdating)
                {
                    _api = McpForUnityApi.TryCreate();
                    _apiResolved = true;
                }

                return _api;
            }
        }

        static McpPackageInstaller()
        {
            Events.registeredPackages += OnPackagesRegistered;
            EditorApplication.delayCall += RestorePendingInstall;
            AssemblyReloadEvents.beforeAssemblyReload += RemoveProgress;
            EditorApplication.quitting += RemoveProgress;
        }

        /// <summary>区分已装、暂未加载和真正缺包，只有确认新安装才提交 UPM 请求。</summary>
        internal static void RequestOpen()
        {
            if (_deadline != default)
            {
                EditorWindow.focusedWindow?.ShowNotification(new GUIContent("MCP for Unity 正在安装或加载，详见 Unity 后台任务"));
                return;
            }

            RefreshPackage();
            if (EditorApplication.isUpdating || EditorApplication.isCompiling)
            {
                _waitingForImport = true;
                SessionState.SetBool(ImportOnlyKey, true);
                TrackUntil(DateTime.UtcNow + LoadTimeout, "等待 Unity 完成包导入和编译…");
                return;
            }

            if (IsInstalled)
            {
                McpToolbarShortcut.OpenInstalledPanel();
                return;
            }

            if (HasDeclaredDependency())
            {
                ShowPackageManager("当前项目已声明 MCP for Unity，但 Unity 尚未加载此包。请在 Package Manager 查看解析结果。");
                return;
            }

            if (EditorUtility.DisplayDialog("安装 MCP for Unity？",
                    "当前 Unity 项目缺少 MCP for Unity。是否从 CoplayDev 官方 Git 仓库安装 10.3.0（81542a7e86）？\n\n安装会向当前项目添加包依赖。",
                    "安装", "取消"))
            {
                BeginInstallation();
            }
        }

        /// <summary>交给 UPM 维护清单和锁文件，成功后等待域重载或包注册。</summary>
        private static void BeginInstallation()
        {
            RefreshPackage();
            if (IsInstalled)
            {
                McpToolbarShortcut.OpenInstalledPanel();
                return;
            }

            if (HasDeclaredDependency())
            {
                ShowPackageManager("MCP 依赖已由其他操作添加。请在 Package Manager 查看当前安装进度。");
                return;
            }

            var deadline = DateTime.UtcNow + LoadTimeout;
            TrackUntil(deadline, "正在通过 Unity Package Manager 安装 MCP for Unity…");
            EditorWindow.focusedWindow?.ShowNotification(new GUIContent("正在安装 MCP for Unity…"));
            try
            {
                _request = Client.Add(PackageSource);
            }
            catch (Exception exception)
            {
                Fail($"无法提交安装请求（{exception.GetType().Name}）。请在 Package Manager 检查其他包操作是否已完成。");
            }
        }

        /// <summary>域重载后恢复用户已确认的安装意图，等待注册而不重复提交 Add。</summary>
        private static void RestorePendingInstall()
        {
            RefreshPackage();
            if (_deadline != default || !long.TryParse(SessionState.GetString(PendingKey, ""), out var ticks)
                || ticks <= 0 || ticks > DateTime.MaxValue.Ticks)
            {
                return;
            }

            _waitingForImport = SessionState.GetBool(ImportOnlyKey, false);
            TrackUntil(new DateTime(ticks, DateTimeKind.Utc), "等待 Unity 编译并加载 MCP for Unity…");
        }

        /// <summary>刷新包信息与运行时绑定，下一帧再检查进度完成条件。</summary>
        private static void OnPackagesRegistered(PackageRegistrationEventArgs args)
        {
            RefreshPackage();
            _api = null;
            _apiResolved = false;
        }

        /// <summary>查询 Unity 已加载的包，并按资源路径变化失效图标和接口绑定。</summary>
        private static void RefreshPackage()
        {
            PackageInfo package = null;
            foreach (var registered in PackageInfo.GetAllRegisteredPackages())
            {
                if (registered.name == PackageName)
                {
                    package = registered;
                    break;
                }
            }

            if (_package?.packageId != package?.packageId || _package?.resolvedPath != package?.resolvedPath)
            {
                _api = null;
                _apiResolved = false;
            }
            _package = package;
        }

        /// <summary>读取项目自己的依赖清单，避免覆盖已声明但解析失败的来源。</summary>
        private static bool HasDeclaredDependency()
        {
            try
            {
                var project = Path.GetDirectoryName(Application.dataPath);
                var manifest = JObject.Parse(File.ReadAllText(Path.Combine(project, "Packages", "manifest.json")));
                return (manifest["dependencies"] as JObject)?.Property(PackageName) != null;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is Newtonsoft.Json.JsonException)
            {
                // 清单不可读时交给 Package Manager 处理，避免覆盖不明的依赖状态。
                return true;
            }
        }

        /// <summary>启动显眼的非模态安装任务，并注册完成检查。</summary>
        private static void TrackUntil(DateTime deadline, string description)
        {
            _deadline = deadline;
            SessionState.SetString(PendingKey, deadline.Ticks.ToString());
            _description = description;
            _progressId = Progress.Start("安装与加载 MCP for Unity", description, Progress.Options.Indefinite);
            Progress.SetPriority(_progressId, Progress.Priority.High);
            Progress.SetTimeDisplayMode(_progressId, Progress.TimeDisplayMode.ShowRunningTime);
            EditorApplication.update += CheckCompletion;
        }

        /// <summary>分别跟踪 UPM 结果、Unity 导入和安装后的唯一开窗请求。</summary>
        private static void CheckCompletion()
        {
            var expired = DateTime.UtcNow >= _deadline;
            if (_request != null && !_request.IsCompleted)
            {
                if (expired)
                {
                    SetDescription("安装仍在进行，可在 Package Manager 查看详情…");
                }
                return;
            }

            if (_request?.Status == StatusCode.Failure)
            {
                FailInstallRequest(_request.Error?.message);
                return;
            }

            SetDescription("等待 Unity 编译并加载 MCP for Unity…");
            if (!EditorApplication.isCompiling && !EditorApplication.isUpdating)
            {
                if (_waitingForImport)
                {
                    Finish(Progress.Status.Succeeded);
                    EditorApplication.delayCall += RequestOpen;
                    return;
                }

                if (IsInstalled && Api != null)
                {
                    Finish(Progress.Status.Succeeded);
                    EditorApplication.delayCall += McpToolbarShortcut.OpenInstalledPanel;
                    return;
                }
            }

            if (expired)
            {
                Fail("等待 Unity 加载 MCP for Unity 超时。请在 Package Manager 或 Console 检查依赖解析和编译结果。");
            }
        }

        /// <summary>仅在安装阶段变化时刷新仍存在的后台任务。</summary>
        private static void SetDescription(string description)
        {
            if (description != _description && _progressId >= 0 && Progress.Exists(_progressId))
            {
                _description = description;
                Progress.SetDescription(_progressId, description);
            }
        }

        /// <summary>将 UPM 原始错误归类，原生详细信息继续由 Package Manager 展示。</summary>
        private static void FailInstallRequest(string error)
        {
            var detail = error ?? "";
            if (detail.IndexOf("git", StringComparison.OrdinalIgnoreCase) >= 0
                && (detail.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0
                    || detail.IndexOf("not installed", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                Fail("找不到 Git。请检查 Unity 启动环境中的 Git，然后重新点击安装。");
                return;
            }

            Fail("Package Manager 未能安装 MCP for Unity。请检查 GitHub 连通性和包解析错误，再重新点击安装。");
        }

        /// <summary>结束失败任务，并将用户引导到原生包管理器。</summary>
        private static void Fail(string message)
        {
            Finish(Progress.Status.Failed);
            Debug.LogWarning($"MCP：{message}");
            ShowPackageManager(message);
        }

        /// <summary>处理安装结果后清除请求、意图和后台观察。</summary>
        private static void Finish(Progress.Status status)
        {
            EditorApplication.update -= CheckCompletion;
            SessionState.EraseString(PendingKey);
            SessionState.EraseBool(ImportOnlyKey);
            _request = null;
            _deadline = default;
            _waitingForImport = false;
            if (_progressId >= 0 && Progress.Exists(_progressId))
            {
                Progress.Finish(_progressId, status);
            }
            _progressId = -1;
        }

        /// <summary>域重载和退出时清除本域的显示，保留可恢复的安装意图。</summary>
        private static void RemoveProgress()
        {
            EditorApplication.update -= CheckCompletion;
            if (_progressId >= 0 && Progress.Exists(_progressId))
            {
                Progress.Remove(_progressId);
            }
            _progressId = -1;
        }

        /// <summary>显示处理指引，用户可直接转到 Unity 包管理器。</summary>
        private static void ShowPackageManager(string message)
        {
            if (EditorUtility.DisplayDialog("MCP for Unity", message, "打开 Package Manager", "关闭"))
            {
                EditorApplication.ExecuteMenuItem("Window/Package Manager");
            }
        }
    }
}
