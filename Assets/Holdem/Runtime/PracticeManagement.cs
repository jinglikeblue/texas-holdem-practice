#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Selection is deliberately independent of the room address and web-sharing
    // port. Only an explicit start, room creation or resume can lift a stop pause.
    public sealed partial class PracticeGame
    {
        string ServiceExe => Path.GetFullPath(Path.Combine(ServiceFolder, "Holdem.RoomServer.exe"));
        const int PreviewPort = 18763;
        WindowsService[] services;
        Task<WindowsService[]> checking;
        int chosenPort, checkPort, checkSource, checkEpoch, scanEpoch;
        double nextLocalCheck;
        bool onHome, defaultSelection;
        string lastCheck, serviceNote, serviceSignature;
        WindowsService selected => services?.FirstOrDefault(s => s.Port == chosenPort);
        WindowsService BoardManager => services?.FirstOrDefault(s => s.CanMaintain && s.Info.DataPresent) ??
            services?.FirstOrDefault(s => s.CanMaintain);
        WindowsService BoardReader => services?.FirstOrDefault(s => s.Running && s.Port == LocalLeaderPort && s.BoardScope == "machine") ??
            services?.FirstOrDefault(s => s.Running && s.BoardScope == "machine") ?? BoardManager;
        bool ManualStarting => localOp == "start";
        bool Managing => localOp != null;
        bool Stopping => localOp == "stop";
        bool CheckingStop => localOp == "checkStop";
        WindowsService targetService;
        string localOp, confirmOp, portText, uncertainId;
        string uncertainBoard;
        Task<LocalStatus> command;
        readonly Dictionary<int, WindowsService.Hold> leases = new Dictionary<int, WindowsService.Hold>();
        bool managementClosed;

        void DisposeManagement()
        {
            lock (leases)
            {
                managementClosed = true;
                foreach (var lease in leases.Values) lease.Dispose();
                leases.Clear();
            }
        }

        void ReleaseManual(int port)
        {
            lock (leases)
            {
                if (!leases.TryGetValue(port, out var held)) return;
                leases.Remove(port);
                held.Dispose();
            }
        }

        void KeepManual(int port, WindowsService.Hold lease)
        {
            lock (leases)
            {
                if (managementClosed) { lease.Dispose(); return; }
                ReleaseManual(port);
                leases.Add(port, lease);
            }
        }

        string ServiceCount()
        {
            if (services == null) return "…";
            string count = services.Count(s => s.Running).ToString();
            return services.All(s => s.Known) ? count : count + " 待确认";
        }

        void RefreshLocal()
        {
            if (checking != null || Managing) return;
            int source = LocalLeaderPort;
            var ports = new SortedSet<int> { PreviewPort, localPort };
            for (int p = RoomProtocol.DefaultPort; p <= RoomProtocol.LastLocalPort; p++) ports.Add(p);
            if (source > 0) ports.Add(source);
            if (services != null)
                foreach (var s in services)
                {
                    if (s.Info?.WithTray == true) ports.Add(s.Port);
                    if (s.Info?.Ports != null)
                        foreach (int p in s.Info.Ports) if (p > 0 && p <= 65535) ports.Add(p);
                }
            checkPort = localPort;
            checkSource = source;
            scanEpoch = checkEpoch;
            checking = Task.WhenAll(ports.Select(p => WindowsService.Inspect(p, ServiceExe, Application.version, webClaim)));
            if (modal == Window.LocalServices) UpdateCheckLabel();
        }

        void UpdateCheckLabel()
        {
            var time = panel?.Q<Label>("local-check-time");
            if (time != null)
                time.text = checking != null ? "检查中…" : (lastCheck == null ? "尚未完成检查" : "最近检查 " + lastCheck);
        }

        void FinishCheck()
        {
            var done = checking;
            checking = null;
            if (scanEpoch != checkEpoch || checkPort != localPort || checkSource != LocalLeaderPort || !onHome || Managing)
            { nextLocalCheck = 0; return; }
            nextLocalCheck = Now + 5;
            if (done.IsFaulted || done.IsCanceled) { services = new[] { WindowsService.Unknown(localPort) }; }
            else
            {
                if (done.Result.All(s => s.Known)) lastCheck = DateTime.Now.ToString("HH:mm:ss");
                services = done.Result.Where(s => !s.Free || s.Port == localPort || s.Port == PreviewPort).ToArray();
                // A newly discovered custom port is checked on the next scan.
                foreach (var item in services)
                    if (item.Info?.Ports != null && item.Info.Ports.Any(p => !done.Result.Any(v => v.Port == p)))
                        nextLocalCheck = 0;
            }
            // Prefer the actual source, otherwise the normal launch port. A manual
            // selection persists across refreshes but never changes the user's URL.
            if (defaultSelection || selected == null)
            {
                chosenPort = services.Any(s => s.Port == checkSource) ? checkSource : localPort;
                defaultSelection = false;
            }
            foreach (var s in services)
            {
                if (s.Free || s.Stopped || s.Managed && !s.Info.Holding) ReleaseManual(s.Port);
                // Only follow a deliberate tray restart, never a different
                // process that happened to acquire a recently released port.
                if (s.Port != localPort || pausedPort != s.Port || Managing) continue;
                if (s.Stopped) pausedTray = s;
                if (s.Managed && pausedTray != null && s.Pid == pausedTray.Pid && s.Started == pausedTray.Started &&
                    s.Scope == pausedTray.Scope && s.Info.Instance != pausedTray.Info.Instance)
                    ResetWebShare();
            }
            string signature = string.Join("|", services.Select(s =>
                $"{s.Port}-{s.Pid}-{s.Started}-{s.State}-{s.Scope}-{s.Version}-{s.Reason}-{s.Info?.Revision}-{s.Info?.WebReady}-{s.Info?.Instance}-{s.BoardScope}-{s.Info?.Epoch}-{s.Info?.Content}-{s.Info?.Members}-{s.Info?.ClearBlock}-{s.Info?.FileState}"));
            if (signature != serviceSignature && modal == Window.LocalServices) dirty = true;
            serviceSignature = signature;
            var count = canvas?.Q<Label>("local-count");
            if (count != null)
            {
                count.text = ServiceCount();
                count.style.color = count.text == "0" ? Muted : Gold;
            }
            UpdateCheckLabel();
        }

        void PumpManagement()
        {
            PumpTableManager();
            if (command != null && command.IsCompleted) FinishCommand();
            bool active = Application.isFocused && View == null && menuPage == MenuPage.Home &&
                (modal == Window.None || modal == Window.LocalServices);
            if (active != onHome)
            {
                onHome = active;
                checkEpoch++;
                nextLocalCheck = 0;
            }
            if (checking != null && checking.IsCompleted) FinishCheck();
            if (active && checking == null && !Managing && Now >= nextLocalCheck) RefreshLocal();
        }

        void OpenLocal()
        {
            if (modal != Window.None || menuPage != MenuPage.Home || View != null) return;
            defaultSelection = true;
            chosenPort = services?.Any(s => s.Port == LocalLeaderPort) == true ? LocalLeaderPort : localPort;
            localScroll = 0;
            Open(Window.LocalServices);
            nextLocalCheck = 0;
        }

        void AskLocal(string op, WindowsService item)
        {
            if (Managing || modal != Window.LocalServices || item == null) return;
            targetService = item;
            confirmOp = op;
            portText = "";
            Open(Window.LocalConfirm);
        }

        void SubmitLocal()
        {
            if (modal != Window.LocalConfirm || Managing || targetService == null) return;
            if (confirmOp == "clearShared" && portText != "清空共享榜") return;
            if (confirmOp == "merge" && (targetService.Info.Exclusions && portText != "确认排除并合并" ||
                !string.IsNullOrEmpty(targetService.Info.ImportBlock))) return;
            Open(Window.LocalServices);
            RunLocal(confirmOp, targetService, forceConfirmed:confirmOp == "stop" && targetService.Info.NeedsStopConfirmation);
        }

        void RunLocal(string op, WindowsService item, bool forceConfirmed = false)
        {
            if (Managing || item == null) return;
            localOp = op;
            targetService = item;
            serviceNote = null;
            checkEpoch++;
            dirty = true;
            string exe = ServiceExe, version = Application.version, id = Guid.NewGuid().ToString("N");
            if (op == "start")
            {
                if (item.Stopped && item.Info?.Stopped == true)
                {
                    command = Task.Run(() => WindowsService.Resume(item.Port, exe, version, webClaim, item));
                    return;
                }
                bool preview = item.Port == PreviewPort;
                if (!item.Free || !preview && item.Port != localPort || HasListenerOn(item.Port) != false ||
                    WindowsService.HasParkedTray(item.Port) || !preview && wakingService != null)
                { DoneLocal("端口状态已变化，请刷新后重试"); return; }
                string issue = preview ? null : StartLocalHost();
                if (issue != null) { DoneLocal(issue); return; }
                int launchId = preview ? StartPreviewHost() : startingService?.Id ?? 0;
                if (launchId == 0) { DoneLocal("请检查服务组件及端口"); return; }
                command = Task.Run(async () =>
                {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    while (timer.ElapsedMilliseconds < 15000)
                    {
                        var ready = await WindowsService.Inspect(item.Port, exe, version, webClaim).ConfigureAwait(false);
                        if (ready.Pid != 0 && ready.Pid != launchId) return new LocalStatus { Message = "端口已被其他程序占用" };
                        if (ready.Managed && ready.Pid == launchId)
                        {
                            if (preview) return ready.Info.Lan ? new LocalStatus { Message = "本机访问范围不符" } : ready.Info;
                            var hold = ready.Send("hold", exe, webClaim, id, retain:lease => KeepManual(item.Port, lease));
                            if (hold?.Ok == true) return hold;
                            if (hold?.Message != "服务或状态已变化，请重新核对") return hold;
                        }
                        await Task.Delay(180).ConfigureAwait(false);
                    }
                    return new LocalStatus { Message = "15 秒内未能确认启动，请检查随包服务及端口" };
                });
                return;
            }
            if (!item.Managed) { DoneLocal("此服务仅供查看"); return; }
            if (op == "checkStop")
            {
                // The displayed count can be five seconds old. Ask the original
                // instance again before choosing direct stop or confirmation.
                command = Task.Run(() => item.Send("status", exe, webClaim, id));
                return;
            }
            if (op == "stop" && item.Port == localPort)
            {
                pausedPort = item.Port;
                pausedTray = item;
            }
            if (op == "clearShared" || op == "merge") { uncertainId = id; uncertainBoard = item.Info.Board; }
            string confirmation = op == "stop" ? (forceConfirmed ? LocalRequest.ForceStop : null) :
                op == "merge" && !item.Info.Exclusions ? "确认合并" : portText;
            if (op == "result") id = uncertainId;
            command = Task.Run(() =>
            {
                LocalStatus result;
                try { result = item.Send(op, exe, webClaim, id, confirmation); }
                catch (IOException) { result = null; }
                if (op == "stop" && (result == null || result.Ok))
                {
                    for (int i = 0; i < 80; i++)
                    {
                        if (item.StoppedSafely(exe, webClaim)) return new LocalStatus { Ok = true };
                        Thread.Sleep(110);
                    }
                    return new LocalStatus { Message = "未确认原服务已关闭，请刷新检查" };
                }
                return result;
            });
        }

        void FinishCommand()
        {
            var result = command.Status == TaskStatus.RanToCompletion ? command.Result : null;
            command = null;
            int port = targetService.Port;
            if (CheckingStop)
            {
                if (modal != Window.LocalServices || selected != targetService)
                {
                    localOp = null;
                    nextLocalCheck = 0;
                    dirty = true;
                    return;
                }
                if (result?.Ok != true) { DoneLocal("无法核对原实例，请刷新后再试"); return; }
                targetService.Info = result;
                if (result.Busy || !string.IsNullOrEmpty(result.StopBlock))
                {
                    DoneLocal(result.StopBlock ?? "服务正忙，请稍后重试");
                    return;
                }
                localOp = null;
                if (result.NeedsStopConfirmation) AskLocal("stop", targetService);
                else RunLocal("stop", targetService);
                return;
            }
            if (ManualStarting && !OpeningLocalRoom && !StartingWebShare) ReleaseLaunchHandle();
            bool change = localOp == "clearShared" || localOp == "merge";
            if (change && result == null)
            {
                // Do not retry the mutation. Reconcile the durable receipt instead.
                localOp = null;
                RunLocal("result", targetService);
                serviceNote = "结果待确认，正在核对操作记录";
                return;
            }
            if (change || localOp == "result" && result?.Ok == true) uncertainId = null;
            if (result?.Ok != true)
            {
                if (Stopping && pausedPort == port)
                {
                    pausedPort = 0;
                    pausedTray = null;
                    if (!Options.DisableWebShare && webAddress == null) ResetWebShare();
                }
                DoneLocal(localOp == "result" ? "结果待确认，请查询操作记录" :
                    result?.Message ?? "无法核对原实例，请刷新后再试");
                return;
            }
            if (Stopping)
            {
                ReleaseManual(port);
                if (localPort == port)
                {
                    CloseWebShare();
                    webIssue = "本次已手动停止，刷新链接可恢复共享";
                    RefreshWebMenu();
                }
                DoneLocal("原服务已停止，已保留排行榜");
            }
            else if (ManualStarting)
            {
                if (port == localPort && webAddress == null) ResetWebShare();
                DoneLocal(targetService.Stopped ? "已按原配置启动，托盘保持运行" :
                    port == PreviewPort ? "已启动本机试玩，仅本机可访问" : "已启动，退出游戏前将保持运行");
            }
            else if (localOp == "preview")
            {
                localOp = null;
                if (modal != Window.LocalServices) return;
                targetService.Info = result;
                AskLocal("merge", targetService);
            }
            else if (change || localOp == "result")
            {
                // The generation changed for every connected port. Discard any
                // outstanding local response, even when it used another port.
                if (modal == Window.Leaders && (managerRankPort > 0 || LocalLeaderPort > 0))
                    QueryRanks(managerRankPort);
                DoneLocal(result.Message + "，备份已核验");
            }
            else if (localOp == "directory")
            {
                string path = result.Directory;
                if (!result.DataPresent || string.IsNullOrEmpty(path) || !Path.IsPathRooted(path) || !Directory.Exists(path))
                { DoneLocal("数据目录缺失，未打开其他目录"); return; }
                try
                {
                    using var folder = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                        FileName = path, UseShellExecute = true, Verb = "open"
                    });
                    DoneLocal("已请求打开数据目录");
                }
                catch (Exception) { DoneLocal("无法打开数据目录，请检查目录权限"); }
            }
            else DoneLocal("已重新核对数据");
        }

        void DoneLocal(string text)
        {
            bool boardOp = localOp == "clearShared" || localOp == "merge" || localOp == "result" ||
                localOp == "directory" || localOp == "preview";
            serviceNote = (boardOp ? "共享榜  " : targetService.Port + "  ") + text;
            if (boardOp) localScroll = 0;
            localOp = null;
            nextLocalCheck = 0;
            checkEpoch++;
            if (modal == Window.LocalServices || modal == Window.None) dirty = true;
        }
    }
}
#endif
