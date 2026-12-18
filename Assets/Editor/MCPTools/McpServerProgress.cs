using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SAOEditor
{
    /// <summary>以面板醒目标记和 Unity 后台任务显示本地 MCP 服务进度。</summary>
    [InitializeOnLoad]
    internal static class McpServerProgress
    {
        /// <summary>以实际服务、连接和会话状态推进的阶段。</summary>
        internal enum Stage { Checking, Launching, Waiting, Connecting, Registering }

        /// <summary>维护一次启动或连接的阶段、计时与进度记录。</summary>
        internal sealed class Operation
        {
            /// <summary>本次观察的 HTTP Local 配置。</summary>
            internal readonly string Url;

            /// <summary>由包的 Start Server 执行，项目只观察。</summary>
            internal readonly bool Native;

            /// <summary>发起原生启动的窗口，重新打开面板时继续观察原任务。</summary>
            internal readonly EditorWindow NativeWindow;

            /// <summary>用来计算实际等待时间的编辑器时钟。</summary>
            internal readonly double Started = EditorApplication.timeSinceStartup;

            /// <summary>本次任务在 Unity 后台任务列表中的 ID。</summary>
            internal readonly int Id;

            /// <summary>当前真实阶段。</summary>
            internal Stage Current { get; private set; }

            /// <summary>进度条标题，结束后替换为结果。</summary>
            internal string Title { get; private set; }

            /// <summary>阶段名称之外可展示的结果说明。</summary>
            internal string Detail { get; private set; }

            /// <summary>终止时间，零表示任务仍在运行。</summary>
            internal double Finished { get; private set; }

            /// <summary>完成后的结果类别，用于区分面板提示颜色。</summary>
            internal bool Succeeded { get; private set; }

            /// <summary>发起不定进度的任务，从配置检查开始计时。</summary>
            internal Operation(string url, bool native)
            {
                Url = url;
                Native = native;
                NativeWindow = native ? _window : null;
                Title = StageTitle(Stage.Checking);
                Id = Progress.Start("MCP 服务启动与连接", Title, Progress.Options.Indefinite);
                Progress.SetPriority(Id, Progress.Priority.High);
                Progress.SetTimeDisplayMode(Id, Progress.TimeDisplayMode.ShowRunningTime);
            }

            /// <summary>仅在阶段转换时更新后台任务文案。</summary>
            internal void Report(Stage stage)
            {
                if (_operation != this || Finished != 0 || Current == stage)
                {
                    return;
                }

                Current = stage;
                Title = StageTitle(stage);
                if (Progress.Exists(Id))
                {
                    Progress.SetDescription(Id, Title);
                }
                RenderBanner();
            }

            /// <summary>保留短时结果，失败时在面板中注明停在哪个阶段。</summary>
            internal void Finish(bool success, string detail = null)
            {
                if (_operation != this || Finished != 0)
                {
                    return;
                }

                Finished = EditorApplication.timeSinceStartup;
                Succeeded = success;
                Title = success ? "MCP 已连接" : $"MCP 未能完成{StageName(Current)}";
                Detail = detail;
                if (Progress.Exists(Id))
                {
                    Progress.SetDescription(Id, detail == null ? Title : $"{Title} · {detail}");
                    Progress.Finish(Id, success ? Progress.Status.Succeeded : Progress.Status.Failed);
                }
                RenderBanner();
            }

            /// <summary>只清除本轮自己的反馈，不更改 MCP 服务或连接。</summary>
            internal void Dismiss()
            {
                if (_operation != this)
                {
                    return;
                }

                if (Progress.Exists(Id))
                {
                    Progress.Remove(Id);
                }
                _operation = null;
                RenderBanner();
            }
        }

        /// <summary>进度卡片挂在原生窗口顶部，方便跨页签查看。</summary>
        private const string BannerName = "sao-mcp-server-progress";

        /// <summary>同一编辑器内的唯一显示任务，包含短时完成提示。</summary>
        private static Operation _operation;

        /// <summary>下一次同步窗口的时刻，避免每帧扫描。</summary>
        private static double _nextUpdate;

        /// <summary>下次检查原生服务端口的时刻。</summary>
        private static double _nextNativeProbe;

        /// <summary>面板未打开时的下次查找时刻。</summary>
        private static double _nextPanelSearch;

        /// <summary>同一次原生 Starting 状态只创建一条进度。</summary>
        private static bool _nativeStartObserved;

        /// <summary>当前插件窗口，关闭后后台进度仍继续。</summary>
        private static EditorWindow _window;

        /// <summary>供观察原生启动的按钮，保留插件绑定的点击处理。</summary>
        private static Button _startButton;

        /// <summary>顶栏中的高对比度进度卡片。</summary>
        private static VisualElement _banner;

        /// <summary>展示当前阶段的标题。</summary>
        private static Label _title;

        /// <summary>展示实际耗时和结果说明的文本。</summary>
        private static Label _detail;

        /// <summary>不定进度条的底轨。</summary>
        private static VisualElement _track;

        /// <summary>不定进度条的移动指示条。</summary>
        private static VisualElement _indicator;

        static McpServerProgress()
        {
            EditorApplication.update += Update;
            AssemblyReloadEvents.beforeAssemblyReload += Shutdown;
            EditorApplication.quitting += Shutdown;
        }

        /// <summary>启动唯一任务。已有任务时由原有入口继续驱动进度。</summary>
        internal static Operation Begin(string url, bool native = false)
        {
            if (_operation != null && _operation.Finished == 0)
            {
                if (_operation.Url == url)
                {
                    return null;
                }
                _operation.Dismiss();
            }

            _operation?.Dismiss();
            _operation = new Operation(url, native);
            _nextNativeProbe = 0;
            _nextPanelSearch = 0;
            RenderBanner();
            return _operation;
        }

        /// <summary>更新原生观察、耗时和不定动画，未安装插件时直接跳过。</summary>
        private static void Update()
        {
            var now = EditorApplication.timeSinceStartup;
            if (now < _nextUpdate)
            {
                return;
            }

            _nextUpdate = now + 0.125;
            var api = McpPackageInstaller.Api;
            if (api == null)
            {
                _operation?.Dismiss();
                UnbindPanel();
                return;
            }

            FindPanel(api);
            if (_operation != null && (api.CurrentTransport != McpForUnityApi.Transport.Http || api.LocalUrl != _operation.Url))
            {
                _operation.Dismiss();
            }

            ObserveNativeStart();
            if (_operation?.Native == true && _operation.Finished == 0)
            {
                UpdateNativeOperation(api, _operation, now);
            }

            if (_operation?.Finished > 0 && now - _operation.Finished >= (_operation.Succeeded ? 4 : 14))
            {
                _operation.Dismiss();
            }
            RenderBanner();
        }

        /// <summary>在插件按钮进入原生启动状态时开始观察，跳过 Stop Server。</summary>
        private static void ObserveNativeStart()
        {
            if (_startButton?.text?.StartsWith("Starting", StringComparison.OrdinalIgnoreCase) != true)
            {
                _nativeStartObserved = false;
                return;
            }

            var api = McpPackageInstaller.Api;
            if (_nativeStartObserved || api?.CurrentTransport != McpForUnityApi.Transport.Http)
            {
                return;
            }

            _nativeStartObserved = true;
            var operation = Begin(api.LocalUrl, native: true);
            operation?.Report(Stage.Waiting);
        }

        /// <summary>跟踪原生启动的端口和注册结果，既不启动服务也不发起连接。</summary>
        private static void UpdateNativeOperation(McpForUnityApi api, Operation operation, double now)
        {
            var state = api.GetHttpSession(live: true);
            if (state == McpForUnityApi.Session.Registered)
            {
                operation.Finish(true);
                return;
            }

            if (state == McpForUnityApi.Session.Registering)
            {
                operation.Report(Stage.Registering);
            }
            else if (now >= _nextNativeProbe)
            {
                _nextNativeProbe = now + 0.5;
                var reachable = Uri.TryCreate(operation.Url, UriKind.Absolute, out var endpoint)
                    && McpToolbarShortcut.HasListener(endpoint.Port) && api.IsServerReachable();
                operation.Report(reachable ? Stage.Connecting : Stage.Waiting);
            }

            var sourceClosed = operation.NativeWindow == null;
            var busy = sourceClosed ? (bool?)null : api.IsNativeServerBusy(operation.NativeWindow);
            var exitedAfterClose = sourceClosed && operation.Current == Stage.Waiting && now - operation.Started > 1
                && api.HasManagedLaunchHandle && !api.IsManagedLaunchAlive();
            if ((busy == false || exitedAfterClose) && state == McpForUnityApi.Session.Disconnected)
            {
                operation.Finish(false, "插件已结束启动，请查看 MCP 面板或 Console 的诊断。");
            }
            else if (now - operation.Started > 315)
            {
                operation.Finish(false, "等待服务或会话超时，请检查 MCP 面板和 Console。");
            }
        }

        /// <summary>在原生窗口创建或重建时挂接进度卡片及只读按钮观察。</summary>
        private static void FindPanel(McpForUnityApi api)
        {
            if (_window != null && _banner?.panel != null)
            {
                return;
            }

            var now = EditorApplication.timeSinceStartup;
            if (now < _nextPanelSearch)
            {
                return;
            }

            _nextPanelSearch = now + 0.5;
            UnbindPanel();
            foreach (var instance in Resources.FindObjectsOfTypeAll(api.WindowType))
            {
                if (!(instance is EditorWindow window))
                {
                    continue;
                }

                var root = window.rootVisualElement.Q("root-container");
                var tabs = root?.Q("tab-toolbar");
                var button = root?.Q<Button>("start-http-server-button");
                if (root == null || tabs == null || button == null)
                {
                    continue;
                }

                _window = window;
                _startButton = button;
                _startButton.clicked += ObserveNativeStart;
                BuildBanner();
                root.Insert(root.IndexOf(tabs) + 1, _banner);
                return;
            }
        }

        /// <summary>创建固定在页签下方的醒目且不占焦点的进度条。</summary>
        private static void BuildBanner()
        {
            _banner = new VisualElement { name = BannerName, pickingMode = PickingMode.Ignore };
            _banner.style.display = DisplayStyle.None;
            _banner.style.flexShrink = 0;
            _banner.style.marginTop = 6;
            _banner.style.marginBottom = 6;
            _banner.style.marginLeft = 8;
            _banner.style.marginRight = 8;
            _banner.style.paddingLeft = 12;
            _banner.style.paddingRight = 12;
            _banner.style.paddingTop = 7;
            _banner.style.paddingBottom = 8;
            _banner.style.borderLeftWidth = 5;

            _title = new Label { name = "sao-mcp-progress-stage", pickingMode = PickingMode.Ignore };
            _title.style.fontSize = 15;
            _title.style.unityFontStyleAndWeight = FontStyle.Bold;
            _title.style.color = OpaqueColor(242, 249, 255);
            _title.style.whiteSpace = WhiteSpace.Normal;
            _detail = new Label { name = "sao-mcp-progress-detail", pickingMode = PickingMode.Ignore };
            _detail.style.fontSize = 12;
            _detail.style.color = OpaqueColor(206, 225, 242);
            _detail.style.whiteSpace = WhiteSpace.Normal;

            _track = new VisualElement { pickingMode = PickingMode.Ignore };
            _track.style.height = 6;
            _track.style.marginTop = 6;
            _track.style.backgroundColor = OpaqueColor(47, 87, 111);
            _indicator = new VisualElement { pickingMode = PickingMode.Ignore };
            _indicator.style.position = Position.Absolute;
            _indicator.style.height = Length.Percent(100);
            _indicator.style.width = Length.Percent(28);
            _indicator.style.backgroundColor = OpaqueColor(98, 205, 255);
            _track.Add(_indicator);
            _banner.Add(_title);
            _banner.Add(_detail);
            _banner.Add(_track);
        }

        /// <summary>同步阶段、耗时及高对比度结果样式。</summary>
        private static void RenderBanner()
        {
            if (_banner == null)
            {
                return;
            }

            var operation = _operation;
            _banner.style.display = operation == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (operation == null)
            {
                return;
            }

            var running = operation.Finished == 0;
            var now = running ? EditorApplication.timeSinceStartup : operation.Finished;
            var elapsed = TimeSpan.FromSeconds(Math.Max(0, now - operation.Started));
            _title.text = operation.Title;
            var elapsedText = "已用时 " + elapsed.ToString(@"mm\:ss");
            var detail = running && operation.Current == Stage.Waiting ? "首次启动可能需要初始化依赖。" : operation.Detail;
            _detail.text = string.IsNullOrEmpty(detail) ? elapsedText : $"{elapsedText}    {detail}";
            _track.style.display = running ? DisplayStyle.Flex : DisplayStyle.None;
            _indicator.style.left = Length.Percent(Mathf.PingPong((float)elapsed.TotalSeconds * 55, 72));
            _banner.style.backgroundColor = running ? OpaqueColor(20, 52, 77)
                : operation.Succeeded ? OpaqueColor(22, 67, 50) : OpaqueColor(82, 35, 48);
            _banner.style.borderLeftColor = running ? OpaqueColor(98, 205, 255)
                : operation.Succeeded ? OpaqueColor(103, 237, 159) : OpaqueColor(255, 153, 165);
        }

        /// <summary>返回 UI Toolkit 样式可直接使用的颜色。</summary>
        private static Color OpaqueColor(byte red, byte green, byte blue) => new Color32(red, green, blue, 255);

        /// <summary>移除当前窗口上的附加观察和卡片。</summary>
        private static void UnbindPanel()
        {
            if (_startButton != null)
            {
                _startButton.clicked -= ObserveNativeStart;
            }
            _banner?.RemoveFromHierarchy();
            _startButton = null;
            _banner = null;
            _window = null;
        }

        /// <summary>域重载或退出时只清理本项目的界面与后台任务。</summary>
        private static void Shutdown()
        {
            EditorApplication.update -= Update;
            _operation?.Dismiss();
            UnbindPanel();
        }

        /// <summary>按阶段给出简短而明确的当前动作。</summary>
        private static string StageTitle(Stage stage) => $"正在{StageName(stage)}…";

        /// <summary>用于进行中标题与失败阶段定位。</summary>
        private static string StageName(Stage stage)
        {
            switch (stage)
            {
                case Stage.Launching: return "启动 MCP 服务";
                case Stage.Waiting: return "等待服务监听端口";
                case Stage.Connecting: return "连接当前 Unity Editor";
                case Stage.Registering: return "注册 Unity Editor 会话";
                default: return "检查本地服务配置和端口";
            }
        }
    }
}
