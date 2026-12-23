using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using Holdem;

namespace Holdem.Server;

// This pipe is opt-in for a packaged Windows player only. The kernel enforces
// the local SID and rejects remote callers before we inspect the client image.
[SupportedOSPlatform("windows")]
internal sealed class LocalPipe(RoomHub hub, int port, Func<bool> web, WindowsTray tray = null,
    bool lan = false, bool autoStop = false, Func<Action> wake = null)
{
    readonly string standby = Guid.NewGuid().ToString("N");
    bool administrative;
    [StructLayout(LayoutKind.Sequential)]
    struct SecurityAttributes { public int Size; public IntPtr Descriptor; public int Inherit; }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string descriptor, int revision, out IntPtr ptr, IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern SafePipeHandle CreateNamedPipe(string name, uint mode, int flags, int instances, int output, int input,
        int timeout, ref SecurityAttributes security);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr ptr);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int pid);

    NamedPipeServerStream Listen()
    {
        using var identity = WindowsIdentity.GetCurrent();
        string sid = identity.User?.Value ?? throw new UnauthorizedAccessException();
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor("D:P(A;;GA;;;" + sid + ")", 1, out var acl, IntPtr.Zero))
            throw new UnauthorizedAccessException();
        try
        {
            var attributes = new SecurityAttributes { Size = Marshal.SizeOf<SecurityAttributes>(), Descriptor = acl };
            const uint duplexOverlapped = 0x40000003;
            const int rejectRemote = 8;
            var name = wake == null ? LocalRequest.Pipe(port, Environment.ProcessId) : LocalRequest.Parked(port);
            var handle = CreateNamedPipe(@"\\.\pipe\" + name, duplexOverlapped,
                rejectRemote, 32, LocalRequest.MaxBytes, LocalRequest.MaxBytes, 0, ref attributes);
            if (handle.IsInvalid) throw new IOException("无法建立本地控制管道");
            return new NamedPipeServerStream(PipeDirection.InOut, true, false, handle);
        }
        finally { LocalFree(acl); }
    }

    static string Player()
    {
        var service = new DirectoryInfo(AppContext.BaseDirectory);
        var data = service.Parent;
        if (service.Name != "RoomServer" || data?.Parent == null || !data.Name.EndsWith("_Data", StringComparison.Ordinal) ||
            !string.Equals(Environment.ProcessPath, Path.Combine(service.FullName, "Holdem.RoomServer.exe"), StringComparison.OrdinalIgnoreCase))
            return null;
        return Path.Combine(data.Parent.FullName, data.Name[..^5] + ".exe");
    }

    public async Task Run(int owner, CancellationToken cancel)
    {
        string expected = Player();
        if (expected == null || !File.Exists(expected)) return;
        try
        {
            // Independent instances do not grant shared-board maintenance.
            // Maintenance still requires a verified embedding player.
            if (owner > 0 && port != 18763)
            {
                try
                {
                    using var parent = Process.GetProcessById(owner);
                    administrative = string.Equals(parent.MainModule?.FileName, expected, StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception e) when (e is ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
            if (!administrative && tray == null) return;
            while (!cancel.IsCancellationRequested)
            {
                var pipe = Listen();
                try { await pipe.WaitForConnectionAsync(cancel); }
                catch { pipe.Dispose(); throw; }
                _ = Task.Run(() => Serve(pipe, expected, cancel));
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex) { Console.Error.WriteLine("本地管理不可用，服务只读 " + ex.Message); }
    }

    async Task Serve(NamedPipeServerStream pipe, string player, CancellationToken cancel)
    {
        int client = 0;
        string hold = null;
        bool stop = false;
        Action resume = null;
        using (pipe)
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        try
        {
            limit.CancelAfter(3000);
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out client)) return;
            using var process = Process.GetProcessById(client);
            if (!string.Equals(process.MainModule?.FileName, player, StringComparison.OrdinalIgnoreCase)) return;

            byte[] size = new byte[4];
            await pipe.ReadExactlyAsync(size, limit.Token);
            int count = BitConverter.ToInt32(size);
            if (count <= 0 || count > LocalRequest.MaxBytes) return;
            byte[] bytes = new byte[count];
            await pipe.ReadExactlyAsync(bytes, limit.Token);
            var request = JsonSerializer.Deserialize<LocalRequest>(bytes, Peer.Json);
            if (process.HasExited || request == null || request.Schema != LocalRequest.Protocol || request.Port != port ||
                !Guid.TryParseExact(request.Claim, "N", out _) || !Guid.TryParseExact(request.Id, "N", out _)) return;
            limit.CancelAfter(Timeout.Infinite);
            LocalStatus status;
            if (wake != null)
            {
                status = new LocalStatus {
                    Port = port, Pid = Environment.ProcessId, Id = request.Id, Revision = 1,
                    Version = typeof(RoomHub).Assembly.GetName().Version.ToString(3),
                    Instance = standby, Stopped = true, Ok = request.Op == "status"
                };
                if (request.Op == "start" && request.Instance == standby && request.Revision == 1)
                {
                    if (System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties()
                        .GetActiveTcpListeners().Any(endpoint => endpoint.Port == port))
                        status.Message = "端口已被占用，未启动";
                    else
                    {
                        resume = wake();
                        status.Ok = resume != null;
                        status.Message = status.Ok ? "正在启动" : "状态已变化，请刷新后重试";
                    }
                }
            }
            else
            {
                // The paired preview player may administer its loopback-only
                // tables, but never acquire machine leaderboard permissions.
                bool pairedPreview = port == 18763 && !lan && tray != null;
                if (!administrative && request.Op is not ("status" or "stop") &&
                    !(pairedPreview && LocalRequest.IsTableAction(request.Op))) return;
                status = hub.Manage(request, client, web());
                if (!administrative)
                {
                    status.Board = status.Directory = status.Backup = status.Sources = status.Preview = null;
                    status.DataPresent = status.NeedsImport = false;
                    status.ClearBlock = status.ImportBlock = "该实例仅授权启停";
                }
            }
            status.CanManageTables = wake == null && (administrative || port == 18763 && !lan && tray != null);
            status.CanMaintain = administrative;
            status.Lan = lan;
            status.WithTray = tray != null;
            status.AutoStop = autoStop;
            if (status.Ok && request.Op == "hold") hold = request.Id;
            stop = status.Ok && request.Op == "stop";
            var response = JsonSerializer.SerializeToUtf8Bytes(status, Peer.Json);
            if (response.Length > LocalRequest.MaxBytes) return;
            limit.CancelAfter(3000);
            await pipe.WriteAsync(BitConverter.GetBytes(response.Length), limit.Token);
            await pipe.WriteAsync(response, limit.Token);
            // The persistent, one-way lease is released on disconnect, even on a crash.
            if (hold != null) await pipe.ReadExactlyAsync(size.AsMemory(0, 1), cancel);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException or
            ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or JsonException) { }
        finally
        {
            if (hold != null) hub.ReleaseHold(client, hold);
            if (stop) { tray?.Stopping(); hub.StopConfirmed(tray != null); }
            resume?.Invoke();
        }
    }
}
