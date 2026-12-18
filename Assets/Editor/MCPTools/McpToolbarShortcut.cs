using System;
using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using Debug = UnityEngine.Debug;
using Session = SAOEditor.McpForUnityApi.Session;
using Stage = SAOEditor.McpServerProgress.Stage;

namespace SAOEditor
{
    /// <summary>
    /// 打开原生 MCP 面板并按需建立当前编辑器的本地 HTTP 会话。
    /// </summary>
    public static class McpToolbarShortcut
    {
        /// <summary>等待本地服务监听时的轮询间隔，与插件一致。</summary>
        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

        /// <summary>本地服务安装依赖和启动所允许的最长等待时间。</summary>
        private static readonly TimeSpan ServerTimeout = TimeSpan.FromMinutes(5);

        /// <summary>连接和注册各阶段的等待上限。</summary>
        private static readonly TimeSpan SessionTimeout = TimeSpan.FromSeconds(15);

        /// <summary>等待提示的最短显示时间，留出编辑器绘制提示的时间。</summary>
        private const double OpeningFeedbackSeconds = 0.4;

        /// <summary>当前编辑器向插件发起的唯一自动请求，贯穿尚未返回的插件调用。</summary>
        private static CancellationTokenSource _request;

        /// <summary>允许打开面板的编辑器时间，开窗完成后才清零以合并重复点击。</summary>
        private static double _openPanelAt;

        static McpToolbarShortcut()
        {
            AssemblyReloadEvents.beforeAssemblyReload += CancelRequest;
            EditorApplication.quitting += CancelRequest;
        }

        /// <summary>从工具栏进入安装检查，包可用后继续开窗。</summary>
        public static void Open() => McpPackageInstaller.RequestOpen();

        /// <summary>先显示打开提示，再由编辑器更新回调打开或聚焦插件面板。</summary>
        internal static void OpenInstalledPanel()
        {
            if (_openPanelAt > 0)
            {
                return;
            }

            EditorUtility.DisplayProgressBar("MCP for Unity", "正在打开 MCP 面板…", 0f);
            _openPanelAt = EditorApplication.timeSinceStartup + OpeningFeedbackSeconds;
            EditorApplication.update += OpenPanelWhenReady;
        }

        /// <summary>读取当前传输的实时会话状态，供工具栏显示连接标记。</summary>
        internal static bool HasActiveSession()
        {
            var api = McpPackageInstaller.Api;
            switch (api?.CurrentTransport)
            {
                case McpForUnityApi.Transport.Stdio:
                    // stdio 沿用原生面板的会话定义，桥接监听就绪即为会话活动。
                    return api.IsStdioRunning;
                case McpForUnityApi.Transport.Http:
                case McpForUnityApi.Transport.HttpRemote:
                    return api.GetHttpSession(live: true) == Session.Registered;
                default:
                    return false;
            }
        }

        /// <summary>提示显示后先解除模态等待，再打开原生面板以允许其获取焦点。</summary>
        private static void OpenPanelWhenReady()
        {
            if (EditorApplication.timeSinceStartup < _openPanelAt)
            {
                return;
            }

            EditorApplication.update -= OpenPanelWhenReady;
            McpForUnityApi api = null;
            try
            {
                EditorUtility.ClearProgressBar();
                api = McpPackageInstaller.Api;
                if (api == null)
                {
                    var opened = EditorApplication.ExecuteMenuItem("Window/MCP for Unity/Toggle MCP Window");
                    Debug.LogWarning(opened ? "MCP：此插件版本暂不支持工具栏自动连接，请使用原生面板操作。"
                        : "MCP：插件菜单尚不可用，请在 Package Manager 或 Console 检查插件加载状态。");
                    return;
                }

                api.OpenWindow();
            }
            catch (Exception exception)
            {
                Debug.LogError($"MCP：打开面板失败（{exception.GetType().Name}），请重试。");
                return;
            }
            finally
            {
                _openPanelAt = 0;
            }

            if (_request != null || api.CurrentTransport != McpForUnityApi.Transport.Http)
            {
                return;
            }

            _request = new CancellationTokenSource();
            _ = ConnectLocalAsync(api, _request);
        }

        /// <summary>清除本入口的等待提示并移除尚未执行的开窗回调。</summary>
        private static void ClearOpeningFeedback()
        {
            if (_openPanelAt <= 0)
            {
                return;
            }

            _openPanelAt = 0;
            EditorApplication.update -= OpenPanelWhenReady;
            EditorUtility.ClearProgressBar();
        }

        /// <summary>结束当前请求的后续步骤，服务及会话生命周期由插件管理。</summary>
        private static void CancelRequest()
        {
            ClearOpeningFeedback();
            _request?.Cancel();
        }

        /// <summary>从编辑器线程执行完整流程，统一释放请求并报告未预期的异常。</summary>
        private static async Task ConnectLocalAsync(McpForUnityApi api, CancellationTokenSource request)
        {
            McpServerProgress.Operation operation = null;
            try
            {
                var url = api.LocalUrl;
                var token = request.Token;
                if (api.GetHttpSession(live: true) == Session.Registered)
                {
                    return;
                }

                operation = McpServerProgress.Begin(url);
                if (operation == null)
                {
                    return;
                }

                // 让面板或后台任务先绘制阶段，再进入插件的同步探测。
                await Task.Yield();
                if (!IsCurrent(api, url, token))
                {
                    return;
                }

                if (!Uri.TryCreate(url, UriKind.Absolute, out var endpoint) || endpoint.Port <= 0
                    || !api.CanStartServer())
                {
                    ReportFailure(operation, "HTTP Local 地址不可用，请检查 MCP 面板中的地址和端口。");
                    return;
                }

                if (api.GetHttpSession() != Session.Disconnected)
                {
                    // 插件的 HTTP 状态是快照，验证会将当前 WebSocket 的状态同步到快照。
                    await api.VerifyAsync();
                    if (!IsCurrent(api, url, token))
                    {
                        return;
                    }
                }

                if ((api.GetHttpSession(live: true) != Session.Disconnected
                     || await WaitForServiceAsync(api, endpoint.Port, operation, token))
                    && IsCurrent(api, url, token))
                {
                    await ConnectSessionAsync(api, endpoint.Port, operation, token);
                }
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
                // 编辑器重载或退出时取消等待。
            }
            catch (Exception exception)
            {
                ReportFailure(operation, $"自动启动或连接发生异常（{exception.GetType().Name}），请在 MCP 面板检查状态后重试。");
            }
            finally
            {
                if (operation?.Finished == 0)
                {
                    operation.Dismiss();
                }
                _request = null;
                request.Dispose();
            }
        }

        /// <summary>复用正在监听或启动的服务，只在确认端口空闲后提交一次后台启动。</summary>
        private static async Task<bool> WaitForServiceAsync(McpForUnityApi api, int port, McpServerProgress.Operation operation,
            CancellationToken token)
        {
            var pendingKey = $"SAO.McpToolbar.Starting.{port}";
            if (HasListener(port) || api.GetHttpSession(live: true) != Session.Disconnected)
            {
                SessionState.EraseString(pendingKey);
                return true;
            }

            var processObserved = api.IsManagedLaunchAlive();
            var deadline = ReadPendingDeadline(pendingKey);
            if (!processObserved && deadline <= DateTime.UtcNow)
            {
                if (api.IsServerReachable() || api.IsServerRunning()
                    || HasListener(port) || api.GetHttpSession(live: true) != Session.Disconnected)
                {
                    return true;
                }

                if (!api.HasStartCommand())
                {
                    ReportFailure(operation, "无法生成本地服务启动命令，请在 MCP 面板检查 uvx 和启动配置。");
                    return false;
                }

                operation.Report(Stage.Launching);
                await Task.Yield();
                if (!IsCurrent(api, operation.Url, token))
                {
                    return false;
                }

                processObserved = api.IsManagedLaunchAlive();
                if (!processObserved)
                {
                    if (HasListener(port) || api.GetHttpSession(live: true) != Session.Disconnected)
                    {
                        return true;
                    }

                    // 插件的启动方法会先检查并清理旧服务，因此启动前最后复核监听和会话。
                    if (!api.StartServer())
                    {
                        if (HasListener(port) || api.GetHttpSession(live: true) != Session.Disconnected)
                        {
                            return true;
                        }

                        ReportFailure(operation, "启动本地服务失败，请检查 MCP 面板中的依赖、地址和启动日志。");
                        return false;
                    }

                    processObserved = api.HasManagedLaunchHandle;
                    deadline = DateTime.UtcNow + ServerTimeout;
                    // 启动进程句柄会在域重载时丢失，保留本次启动的等待期限以避免重复启动。
                    SessionState.SetString(pendingKey, deadline.Ticks.ToString(CultureInfo.InvariantCulture));
                }
            }

            operation.Report(Stage.Waiting);
            var remaining = deadline > DateTime.UtcNow ? deadline - DateTime.UtcNow : ServerTimeout;
            var elapsed = Stopwatch.StartNew();
            while (IsCurrent(api, operation.Url, token))
            {
                if (HasListener(port) || api.GetHttpSession(live: true) != Session.Disconnected)
                {
                    SessionState.EraseString(pendingKey);
                    return true;
                }
                if (processObserved && !api.IsManagedLaunchAlive()
                    && elapsed.Elapsed >= TimeSpan.FromSeconds(1))
                {
                    SessionState.EraseString(pendingKey);
                    ReportFailure(operation, "本地服务在开始监听前退出，请在 MCP 面板查看启动配置和日志。");
                    return false;
                }
                if (elapsed.Elapsed >= remaining)
                {
                    SessionState.EraseString(pendingKey);
                    ReportFailure(operation, $"等待本地服务监听端口 {port} 超时，请在 MCP 面板检查启动状态。");
                    return false;
                }

                await Task.Delay(PollInterval, token);
            }

            return false;
        }

        /// <summary>只连接尚未建立的会话，并等待服务为当前编辑器分配会话 ID。</summary>
        private static async Task ConnectSessionAsync(McpForUnityApi api, int port, McpServerProgress.Operation operation,
            CancellationToken token)
        {
            if (api.GetHttpSession(live: true) == Session.Disconnected)
            {
                operation.Report(Stage.Connecting);
                var connection = api.ConnectAsync();
                if (await Task.WhenAny(connection, Task.Delay(SessionTimeout, token)) != connection)
                {
                    if (IsCurrent(api, operation.Url, token))
                    {
                        ReportFailure(operation, $"连接本地端口 {port} 超时，请检查 MCP 服务和端口占用情况。");
                    }

                    // 插件未提供取消入口，等待在途连接结束后才允许下一次尝试。
                    await connection;
                    return;
                }

                if (!await connection)
                {
                    if (IsCurrent(api, operation.Url, token))
                    {
                        ReportFailure(operation, $"无法连接本地端口 {port} 上的 MCP 服务，请确认端口占用情况及服务是否兼容。");
                    }
                    return;
                }
            }

            operation.Report(Stage.Registering);
            var timeout = Task.Delay(SessionTimeout, token);
            while (IsCurrent(api, operation.Url, token))
            {
                var verification = api.VerifyAsync();
                var completed = await Task.WhenAny(verification, timeout);
                // 刷新状态可能仍在途，保持本轮请求占用，避免重复连接。
                if (completed == timeout && IsCurrent(api, operation.Url, token))
                {
                    ReportFailure(operation, "等待编辑器会话注册超时，请在 MCP 面板检查连接状态。");
                }
                await verification;
                if (completed == timeout || !IsCurrent(api, operation.Url, token))
                {
                    return;
                }
                var session = api.GetHttpSession(live: true);
                if (session == Session.Registered)
                {
                    operation.Finish(true);
                    return;
                }
                if (session == Session.Disconnected)
                {
                    ReportFailure(operation, "编辑器会话在注册前断开，请检查 MCP 面板中的连接状态。");
                    return;
                }

                if (await Task.WhenAny(Task.Delay(PollInterval, token), timeout) == timeout)
                {
                    if (IsCurrent(api, operation.Url, token))
                    {
                        ReportFailure(operation, "等待编辑器会话注册超时，请在 MCP 面板检查连接状态。");
                    }
                    return;
                }
            }
        }

        /// <summary>读取传输方式、端点及取消状态，防止旧请求继续使用已修改的配置。</summary>
        private static bool IsCurrent(McpForUnityApi api, string url, CancellationToken token)
        {
            return !token.IsCancellationRequested
                && api.CurrentTransport == McpForUnityApi.Transport.Http
                && string.Equals(url, api.LocalUrl, StringComparison.Ordinal);
        }

        /// <summary>在面板进度和 Console 中同时保留可操作的失败原因。</summary>
        private static void ReportFailure(McpServerProgress.Operation operation, string message)
        {
            operation?.Finish(false, message);
            Debug.LogWarning($"MCP：{message}");
        }

        /// <summary>检查端口是否已有 TCP 监听，覆盖与当前地址不同的本机监听接口。</summary>
        internal static bool HasListener(int port)
        {
            foreach (var listener in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
            {
                if (listener.Port == port)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>读取域重载前发起启动的期限，缺失时允许按当前状态决策。</summary>
        private static DateTime ReadPendingDeadline(string key)
        {
            return long.TryParse(SessionState.GetString(key, ""), NumberStyles.None, CultureInfo.InvariantCulture,
                out var ticks) && ticks <= DateTime.MaxValue.Ticks ? new DateTime(ticks, DateTimeKind.Utc) : DateTime.MinValue;
        }
    }
}
