using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Holdem.Server;

internal sealed partial class WindowsTray
{
    readonly Dictionary<string, nint> icons = new();
    nint fallbackButton;
    int failures;
    bool fallback;
    const int Timer = 0x113;
    const uint RetryIcon = 126;
    const string K32 = "kernel32.dll";

    // The design supplies distinct marks at 16/20 and at 24/32 pixels. Select
    // the closest embedded PNG instead of scaling the game or reading wwwroot.
    void LoadIcons()
    {
        int target = 16;
        try { target = Math.Clamp((int)GetDpiForWindow(window) / 6, 16, 64); }
        catch (EntryPointNotFoundException) { }
        foreach (var name in new[] { "TrayNeutral", "TrayRunning", "TrayStopped", "TrayError" })
        {
            using var stream = typeof(WindowsTray).Assembly.GetManifestResourceStream(name + ".ico")
                ?? throw new IOException("缺少托盘图标 " + name);
            using var reader = new BinaryReader(stream);
            if (reader.ReadUInt32() != 65536) throw new InvalidDataException();
            int count = reader.ReadUInt16(), best = int.MaxValue, position = 0, bytes = 0;
            for (int i = 0; i < count; i++)
            {
                stream.Position = 6 + 16 * i;
                int size = reader.ReadByte();
                int delta = Math.Abs(target - (size == 0 ? 256 : size));
                if (delta >= best) continue;
                best = delta;
                stream.Position += 7;
                bytes = reader.ReadInt32();
                position = reader.ReadInt32();
            }
            stream.Position = position;
            var png = reader.ReadBytes(bytes);
            var icon = CreateIconFromResourceEx(png, png.Length, true, 0x30000, target, target, 0x40);
            if (icon == 0) throw new IOException("无法读取托盘图标 " + name);
            if (icons.TryGetValue(name, out var previous)) DestroyIcon(previous);
            icons[name] = icon;
        }
    }

    // Explorer can be unavailable for several seconds after a shell restart.
    // Keep the room server running, retry registration and offer a small local
    // window using the same guarded popup. Never terminate active play here.
    void RecoverIcon(bool newTaskbar)
    {
        if (closed || data.Window == 0) return;
        if (Notify(newTaskbar ? Add : Modify) || Notify(newTaskbar ? Modify : Add))
        {
            KillTimer(window, RetryIcon);
            failures = 0;
            if (fallback) { ShowWindow(window, 0); fallback = false; }
            return;
        }
        SetTimer(window, RetryIcon, 1200, 0);
        if (++failures < 3) return;
        if (fallbackButton == 0)
            fallbackButton = CreateWindowExW(0, "BUTTON", "打开服务器菜单", 0x50010000,
                14, 12, 334, 47, window, 121, GetModuleHandleW(null), 0);
        SetWindowTextW(window, $"RoomServer · {port} · {view.Status}");
        if (fallback) return;
        fallback = true;
        ShowWindow(window, 4);
        Log("托盘暂不可用，已显示备用管理窗口");
    }

    void CopyAddress(string address)
    {
        if (string.IsNullOrEmpty(address)) return;
        byte[] bytes = Encoding.Unicode.GetBytes(address + '\0');
        bool copied = false;
        if (OpenClipboard(window))
        {
            nint memory = 0;
            try
            {
                memory = GlobalAlloc(2, (nuint)bytes.Length);
                var dest = memory != 0 ? GlobalLock(memory) : 0;
                if (dest != 0)
                {
                    Marshal.Copy(bytes, 0, dest, bytes.Length);
                    GlobalUnlock(memory);
                    if (EmptyClipboard() && SetClipboardData(13, memory) != 0)
                    {
                        memory = 0; // Clipboard now owns the memory.
                        copied = true;
                    }
                }
            }
            finally { if (memory != 0) GlobalFree(memory); CloseClipboard(); }
        }
        if (!copied) MessageBoxW(window, "无法写入剪贴板，请稍后重试。", title, 0x30);
    }

    void OpenLogs()
    {
        try
        {
            if (!ProfitBook.Exists(logFolder, true)) throw new IOException();
            BoardFiles.CheckParents(logFolder);
            using var process = Process.Start(new ProcessStartInfo { FileName = logFolder, Verb = "open", UseShellExecute = true });
        }
        catch (Exception) { MessageBoxW(window, "无法打开日志目录。\n" + logFolder, title, 0x30); }
    }

    // Write only known status messages, never command-line arguments, room
    // payloads, nicknames, cards, PINs, invitation URLs or connection tokens.
    public void Log(string message)
    {
        try
        {
            BoardFiles.PrivateDirectory(logFolder);
            string path = Path.Combine(logFolder, $"{DateTime.Now:yyyy-MM-dd}.log");
            ProfitBook.Exists(path);
            File.AppendAllText(path, $"{DateTime.Now:O}  {title}  {scope}  PID {Environment.ProcessId}  {message}\n");
        }
        catch (Exception e) when (BoardFiles.Error(e)) { Console.Error.WriteLine("无法写入 RoomServer 日志"); }
    }

    [DllImport(User)] static extern bool ShowWindow(nint window, int command);
    [DllImport(User, CharSet = CharSet.Unicode)] static extern bool SetWindowTextW(nint window, string text);
    [DllImport(User)] static extern nuint SetTimer(nint window, nuint id, uint ms, nint callback);
    [DllImport(User)] static extern bool KillTimer(nint window, nuint id);
    [DllImport(User)] static extern uint GetDpiForWindow(nint window);
    [DllImport(User)] static extern nint SetThreadDpiAwarenessContext(nint awareness);
    [DllImport(User)] static extern bool OpenClipboard(nint window);
    [DllImport(User)] static extern bool EmptyClipboard();
    [DllImport(User)] static extern bool CloseClipboard();
    [DllImport(User)] static extern nint SetClipboardData(uint format, nint handle);
    [DllImport(K32)] static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport(K32)] static extern nint GlobalLock(nint handle);
    [DllImport(K32)] static extern bool GlobalUnlock(nint handle);
    [DllImport(K32)] static extern nint GlobalFree(nint handle);
}
