using System.Runtime.InteropServices;
using Holdem;

namespace Holdem.Server;

// A Windows shell icon belongs to this process only. Keep the portable server
// independent of Windows Desktop assemblies and of the Unity player's UI loop.
internal sealed partial class WindowsTray : IDisposable
{
    // Compare by identity: a popup opened for a previous host cannot stop a restart.
    sealed class View(string status, RoomHub hub = null,
        TaskCompletionSource<bool> next = null, string error = null, string address = null)
    {
        public readonly string Status = status, Error = error, Address = address;
        public readonly RoomHub Hub = hub;
        public readonly TaskCompletionSource<bool> Next = next;
    }

    const uint Refresh = 0x8001, TrayEvent = 0x8002, Close = 0x10;
    const uint Add = 0, Modify = 1, Delete = 2;
    readonly string title, logFolder, scope;
    readonly int port;
    readonly Thread thread;
    readonly TaskCompletionSource<bool> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    volatile View view = new("正在启动");
    volatile bool closed;
    volatile nint window;
    IconData data;
    uint taskbarCreated;
    bool inMenu;
    View lastError;

    WindowsTray(int port, string version, string logFolder, string scope)
    {
        title = $"RoomServer v{version}  ·  端口 {port}";
        this.port = port;
        this.scope = scope;
        this.logFolder = logFolder;
        thread = new Thread(Run) { IsBackground = true, Name = "RoomServer tray" };
    }

    public static WindowsTray TryCreate(int port, string version, string logFolder, string scope)
    {
        if (!OperatingSystem.IsWindows() || !Environment.UserInteractive) return null;
        var tray = new WindowsTray(port, version, logFolder, scope);
        tray.Log("正在启动");
        try
        {
            tray.thread.SetApartmentState(ApartmentState.STA);
            tray.thread.Start();
            if (tray.ready.Task.Wait(3000) && tray.ready.Task.Result) return tray;
        }
        catch (Exception ex) { Console.Error.WriteLine("系统托盘不可用 " + ex.Message); }
        tray.Dispose();
        tray.Log("首次注册托盘失败，已取消启动");
        MessageBoxW(0, "无法注册 Windows 通知区域图标，本次未启动服务。请检查资源管理器和桌面权限。\n日志目录  " +
            logFolder, tray.title, 0x30);
        return null;
    }

    public void Running(RoomHub hub, string address)
    {
        Log("运行中，已开始监听");
        view = new("运行中", hub, address: address);
        if (!closed) PostMessageW(window, Refresh, 0, 0);
    }

    public void Stopping()
    {
        view = new("正在停止");
        if (!closed) PostMessageW(window, Refresh, 0, 0);
    }

    // A tray click and the private PC control pipe race for the same one-shot
    // restart. Reserve once, acknowledge, then resume with the original options.
    Action Reserve(View expected, bool exit)
    {
        lock (ready)
        {
            if (closed || view != expected || expected.Next == null) return null;
            view = new(exit ? "正在退出" : "正在启动");
            PostMessageW(window, Refresh, 0, 0);
            return () => { Log(view.Status); expected.Next.TrySetResult(!exit); };
        }
    }

    // The main loop calls this only after releasing the listener and data lease.
    public async Task<bool> WaitForStartAsync(string error = null)
    {
        var next = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Log(error == null ? "已停止并释放端口" : "启动失败，未接管原有端口");
        var parked = new View(error == null ? "已停止" : "启动失败", next: next, error: error);
        view = parked;
        if (closed || !PostMessageW(window, Refresh, 0, 0)) next.TrySetResult(false);
        using var stop = new CancellationTokenSource();
        Task listener = OperatingSystem.IsWindows() ?
            new LocalPipe(null, port, null, this, scope == "局域网", wake: () => Reserve(parked, false)).Run(0, stop.Token) :
            Task.CompletedTask;
        bool restart = await next.Task;
        stop.Cancel();
        await listener;
        return restart;
    }

    public void Dispose()
    {
        closed = true;
        view.Next?.TrySetResult(false);
        if (window != 0) PostMessageW(window, Close, 0, 0);
        if (Thread.CurrentThread != thread && thread.IsAlive) thread.Join(2000);
    }

    void Run()
    {
        try { Pump(); }
        catch (Exception ex) { Console.Error.WriteLine("系统托盘不可用 " + ex.Message); }
        finally
        {
            closed = true;
            view.Next?.TrySetResult(false);
            ready.TrySetResult(false);
        }
    }

    void Pump()
    {
        try { SetThreadDpiAwarenessContext(-4); }
        catch (EntryPointNotFoundException) { }
        // A hidden top-level window receives Explorer's TaskbarCreated broadcast.
        var wc = new WindowClass {
            Instance = GetModuleHandleW(null), Name = "Holdem.RoomServer." + Guid.NewGuid().ToString("N"),
            Proc = WindowProc
        };
        if (RegisterClassW(ref wc) == 0) return;
        try
        {
            taskbarCreated = RegisterWindowMessageW("TaskbarCreated");
            window = CreateWindowExW(0x80, wc.Name, title, 0x00ca0000, 120, 120, 383, 125, 0, 0, wc.Instance, 0);
            if (window == 0 || closed) return;
            LoadIcons();
            data = new IconData {
                Size = Marshal.SizeOf<IconData>(), Window = window, Id = 1,
                Flags = 1 | 2 | 4, Callback = TrayEvent
            };
            if (!Notify(Add)) return;
            ready.TrySetResult(true);
            while (!closed && GetMessageW(out var msg, 0, 0, 0) > 0) DispatchMessageW(ref msg);
        }
        finally
        {
            if (data.Window != 0) Notify(Delete);
            if (window != 0) DestroyWindow(window);
            window = 0;
            foreach (var icon in icons.Values) DestroyIcon(icon);
            icons.Clear();
            UnregisterClassW(wc.Name, wc.Instance);
            GC.KeepAlive(wc.Proc);
        }
    }

    bool Notify(uint action)
    {
        var current = view;
        if (action != Delete)
            data.Icon = icons[current.Error != null ? "TrayError" : current.Next != null ? "TrayStopped" :
                current.Hub != null ? "TrayRunning" : "TrayNeutral"];
        data.Tip = title + "  ·  " + current.Status + "  ·  " + scope;
        return Shell_NotifyIconW(action, ref data);
    }

    nint WindowProc(nint hwnd, uint message, nint w, nint l)
    {
        try
        {
            if (message == Close)
            {
                if (closed) PostQuitMessage(0);
                else if (fallback && !inMenu) ShowMenu(view);
            }
            else if (message == 2) PostQuitMessage(0); // WM_DESTROY
            else if (message == taskbarCreated && taskbarCreated != 0 && data.Window != 0)
            {
                RecoverIcon(true);
            }
            else if (message == Timer && w == RetryIcon) RecoverIcon(true);
            else if (message == 0x02e0 && data.Window != 0) { LoadIcons(); RecoverIcon(false); }
            else if (message == Refresh)
            {
                var current = view;
                RecoverIcon(false);
                if (current.Error != null && current != lastError)
                {
                    lastError = current;
                    MessageBoxW(hwnd, current.Error, title, 0x30);
                }
            }
            else if (!inMenu && !closed && (message == TrayEvent && w == 1 && (l == 0x202 || l == 0x205) ||
                fallback && message == 0x111 && l == fallbackButton && w == 121))
            {
                inMenu = true;
                try { ShowMenu(view); }
                finally { inMenu = false; }
            }
            else return DefWindowProcW(hwnd, message, w, l);
        }
        catch (Exception ex) { Console.Error.WriteLine("托盘操作失败 " + ex.Message); }
        return 0;
    }

    void ShowMenu(View current)
    {
        if (!GetCursorPos(out var point)) return;
        nint menu = CreatePopupMenu();
        if (menu == 0) return;
        int choice;
        try
        {
            // This is a display snapshot only. Re-read the instance and roster
            // when the menu command is picked, then validate once more on submit.
            var counts = current.Hub?.TrayStatus(countsOnly:true);
            bool force = counts?.NeedsStopConfirmation == true;
            const uint disabled = 1, separator = 0x800;
            AppendMenuW(menu, disabled, 0, title);
            AppendMenuW(menu, disabled, 0, $"{current.Status}  ·  {scope}  ·  PID {Environment.ProcessId}");
            if (counts?.Rooms > 0)
                AppendMenuW(menu, disabled, 0, $"房间 {counts.Rooms}  ·  在线 {counts.Online} 人  ·  离线 {counts.Offline} 人");
            AppendMenuW(menu, separator, 0, null);
            AppendMenuW(menu, current.Hub != null && !string.IsNullOrEmpty(current.Address) ? 0 : disabled, 3, "复制访问地址");
            AppendMenuW(menu, 0, 4, "打开日志目录");
            AppendMenuW(menu, separator, 0, null);
            bool stopped = current.Next != null;
            uint flags = current.Hub != null || stopped ? 0 : disabled;
            AppendMenuW(menu, flags, 1, current.Error != null ? "重试启动" : stopped ? "启动服务器" :
                force ? "强制停止服务器…" : current.Hub != null ? "停止服务器" : current.Status + "…");
            AppendMenuW(menu, flags, 2, force ? "强制关闭程序（仅 RoomServer）…" : "关闭程序（仅 RoomServer）");
            SetForegroundWindow(window);
            // Only accept a selection returned by this popup, never WM_COMMAND.
            choice = TrackPopupMenu(menu, 0x100 | 0x80 | 2, point.X, point.Y, 0, window, 0);
            PostMessageW(window, 0, 0, 0);
        }
        finally { DestroyMenu(menu); }
        if (closed || current != view) return;
        if (choice == 3) { if (current.Hub != null) CopyAddress(current.Address); return; }
        if (choice == 4) { OpenLogs(); return; }
        if (choice is not (1 or 2)) return;
        bool exit = choice == 2;
        var status = current.Hub?.TrayStatus();
        if (closed || current != view) return;
        if (status?.StopBlock != null)
        {
            MessageBoxW(window, status.StopBlock, title, 0x30);
            return;
        }
        var prompt = StopPrompt(status, exit);
        if (prompt != null)
        {
            prompt = $"端口 {port}  ·  {scope}  ·  PID {Environment.ProcessId}\n\n" + prompt;
            // MB_DEFBUTTON2 makes Cancel the default, including for Enter.
            if (MessageBoxW(window, prompt, title, 0x100 | 0x30 | 1) != 1 || closed || current != view) return;
        }
        if (current.Next != null)
        {
            Reserve(current, exit)?.Invoke();
        }
        else if (current.Hub != null)
        {
            var stopping = new View(exit ? "正在退出" : "正在停止");
            view = stopping;
            Notify(Modify);
            string error;
            try { error = current.Hub.StopFromTray(exit, status, forceConfirmed:prompt != null); }
            catch (Exception) { error = "无法确认服务状态，已取消操作。"; }
            if (error == null) return;
            Log("保护条件未满足，已取消停服");
            // A simultaneous stop from the PC control panel owns the new view.
            if (closed || view != stopping) return;
            view = current;
            RecoverIcon(false);
            MessageBoxW(window, error, title, 0x30);
        }
    }

    // A parked tray has no server or connected players. Exiting it is immediate too.
    internal static string StopPrompt(LocalStatus status, bool exit)
    {
        if (status?.NeedsStopConfirmation != true) return null;
        string action = exit ? "强制停止服务器并退出 RoomServer" : "强制停止服务器";
        return $"此端口有 {status.Rooms} 个房间，{status.Online} 人在线，{status.Offline} 人离线。\n\n" +
            "关闭将解散这些房间，断开在线玩家并取消断线保座。未结算的牌局不计入排行榜，房间积分明细将丢失。已入账成绩保留。\n\n" +
            $"确定{action}吗？";
    }

    // Win32 declarations use pointer-sized handles for both portable and x64 builds.
    delegate nint Procedure(nint hwnd, uint message, nint w, nint l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowClass
    {
        public uint Style;
        public Procedure Proc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, Menu;
        public string Name;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct IconData
    {
        public int Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, Mask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint Balloon;
    }
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Message
    {
        public nint Window;
        public uint Id;
        public nint W, L;
        public uint Time;
        public Point Position;
        public uint Private;
    }
    const string User = "user32.dll";
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern nint GetModuleHandleW(string module);
    [DllImport("shell32.dll")] static extern bool Shell_NotifyIconW(uint action, ref IconData data);
    [DllImport(User)] static extern ushort RegisterClassW(ref WindowClass wc);
    [DllImport(User, CharSet = CharSet.Unicode)] static extern bool UnregisterClassW(string name, nint module);
    [DllImport(User, CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string name);
    [DllImport(User, CharSet = CharSet.Unicode)] static extern nint CreateWindowExW(uint ext, string name, string title,
        uint style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint arg);
    [DllImport(User)] static extern bool DestroyWindow(nint hwnd);
    [DllImport(User)] static extern nint DefWindowProcW(nint hwnd, uint message, nint w, nint l);
    [DllImport(User)] static extern int GetMessageW(out Message msg, nint hwnd, uint first, uint last);
    [DllImport(User)] static extern nint DispatchMessageW(ref Message msg);
    [DllImport(User)] static extern bool PostMessageW(nint hwnd, uint message, nint w, nint l);
    [DllImport(User)] static extern void PostQuitMessage(int code);
    [DllImport(User)] static extern nint CreateIconFromResourceEx(byte[] data, int size, bool icon, int version, int w, int h, uint flags);
    [DllImport(User)] static extern bool DestroyIcon(nint icon);
    [DllImport(User)] static extern bool GetCursorPos(out Point point);
    [DllImport(User)] static extern nint CreatePopupMenu();
    [DllImport(User, CharSet = CharSet.Unicode)] static extern bool AppendMenuW(nint menu, uint flags, nuint id, string label);
    [DllImport(User)] static extern int TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint hwnd, nint bounds);
    [DllImport(User)] static extern bool DestroyMenu(nint menu);
    [DllImport(User)] static extern bool SetForegroundWindow(nint hwnd);
    [DllImport(User, CharSet = CharSet.Unicode)] static extern int MessageBoxW(nint hwnd, string text, string title, uint flags);
}
