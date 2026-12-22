using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.Json;
using Holdem;
using Microsoft.Win32.SafeHandles;

namespace Holdem.Server;

// This narrow browser bridge has no room or administration operations. A LAN
// client must never read the host player's name, even behind a shared NAT.
[SupportedOSPlatform("windows")]
internal sealed class LocalPlayerProfile
{
    readonly DeviceNickname user;
    readonly bool isolated;
    readonly int port;
    readonly string[] trusted;
    internal const string Route = "/_holdem/nickname";

    public LocalPlayerProfile(int port, string testBoard, string extra)
    {
        this.port = port;
        isolated = !string.IsNullOrWhiteSpace(testBoard);
        user = new DeviceNickname(isolated ? Path.Combine(testBoard, "TestPlayer") : DeviceNickname.UserFolder);
        trusted = (extra ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    // Confirm the browser-side TCP endpoint belongs to this user. Appending a
    // localhost Host header, or running another user's browser, cannot opt in.
    [DllImport("iphlpapi.dll")] static extern uint GetExtendedTcpTable(IntPtr table, ref int bytes, bool order,
        int family, int kind, int reserved);
    [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(int access, bool inherit, int pid);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(SafeProcessHandle process, int access,
        out SafeAccessTokenHandle token);

    static bool SameUser(int pid)
    {
        using var process = OpenProcess(0x1000, false, pid);
        if (process.IsInvalid || !OpenProcessToken(process, 8, out var token)) return false;
        using (token)
        using (var caller = new WindowsIdentity(token.DangerousGetHandle()))
        using (var self = WindowsIdentity.GetCurrent())
            return caller.User != null && caller.User == self.User;
    }

    static bool LocalClient(ConnectionInfo c)
    {
        var client = c.RemoteIpAddress?.MapToIPv4();
        var server = c.LocalIpAddress?.MapToIPv4();
        if (client == null || server == null || !client.Equals(server)) return false;
        int bytes = 0;
        // MIB_TCPTABLE_OWNER_PID, IPv4, established connections only.
        GetExtendedTcpTable(0, ref bytes, false, 2, 4, 0);
        if (bytes < 4 || bytes > 16 * 1024 * 1024) return false;
        var table = Marshal.AllocHGlobal(bytes);
        try
        {
            if (GetExtendedTcpTable(table, ref bytes, false, 2, 4, 0) != 0) return false;
            int count = Marshal.ReadInt32(table);
            if (count < 0 || count > (bytes - 4) / 24) return false;
            int address = BitConverter.ToInt32(client.GetAddressBytes());
            int Port(int offset) => Marshal.ReadByte(table,offset) * 256 + Marshal.ReadByte(table,offset+1);
            for (int n = 0; n < count; n++)
            {
                int row = 4 + 24 * n;
                if (Marshal.ReadInt32(table,row) == 5 && Port(row + 8) == c.RemotePort && Port(row + 16) == c.LocalPort &&
                    Marshal.ReadInt32(table,row + 4) == address && Marshal.ReadInt32(table,row + 12) == address)
                    return SameUser(Marshal.ReadInt32(table, row + 20));
            }
            return false;
        }
        finally { Marshal.FreeHGlobal(table); }
    }

    // Only a packaged site, its local IIS page or an explicitly configured
    // browser origin may use the profile. No wildcard CORS, cookies or redirects.
    bool AllowedOrigin(HttpContext ctx, string origin)
    {
        string host = ctx.Request.Host.Host;
        if (ctx.Request.Host.Port != port || ctx.Request.Headers.ContainsKey("Forwarded") ||
            ctx.Request.Headers.ContainsKey("X-Forwarded-For")) return false;
        bool loopback = host == "127.0.0.1" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
        if (!loopback && host != ctx.Connection.LocalIpAddress?.ToString() &&
            !host.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)) return false;
        return origin.Equals("http://" + ctx.Request.Host.Value, StringComparison.OrdinalIgnoreCase) ||
            origin.Equals("http://" + host, StringComparison.OrdinalIgnoreCase) ||
            (loopback && origin != "null" && trusted.Contains(origin, StringComparer.OrdinalIgnoreCase));
    }

    string Current()
    {
        var saved = user.Read();
        if (saved.Length > 0 || isolated) return saved;
        // Existing native installations already have a confirmed local identity.
        // Seed only the nickname; never copy options, history or credentials.
        string prior = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData", "LocalLow", "DefaultCompany", "Holdem Practice", "PracticeOptions.json");
        if (!File.Exists(prior) || new FileInfo(prior).Length > 65536) return "";
        try
        {
            using var options = JsonDocument.Parse(File.ReadAllBytes(prior));
            if (options.RootElement.TryGetProperty("LastNickname", out var value) &&
                value.ValueKind == JsonValueKind.String && RoomProtocol.ValidName(value.GetString()))
                return user.Save(value.GetString(), true);
        }
        catch (JsonException) { }
        return "";
    }

    public async Task Serve(HttpContext ctx)
    {
        var req = ctx.Request;
        var res = ctx.Response;
        res.Headers.CacheControl = "private, no-store";
        res.Headers.Vary = "Origin";
        string origin = req.Headers.Origin.ToString();
        try
        {
            if (string.IsNullOrEmpty(origin) || !AllowedOrigin(ctx,origin) || !LocalClient(ctx.Connection))
            { res.StatusCode = 404; return; }
            res.Headers.AccessControlAllowOrigin = origin;
            if (HttpMethods.IsOptions(req.Method))
            {
                res.Headers.AccessControlAllowMethods = "POST";
                res.Headers.AccessControlAllowHeaders = "X-Holdem-Profile, Content-Type";
                res.StatusCode = 204;
                return;
            }
            string operation = req.Headers["X-Holdem-Profile"].ToString();
            if (!HttpMethods.IsPost(req.Method) || operation is not ("read" or "seed" or "save") ||
                req.ContentLength is null or > 96) { res.StatusCode = 400; return; }
            string nick;
            if (operation == "read") nick = Current();
            else
            {
                using var reader = new StreamReader(req.Body);
                var name = await reader.ReadToEndAsync(ctx.RequestAborted);
                if (!RoomProtocol.ValidName(name)) { res.StatusCode = 400; return; }
                nick = user.Save(name, operation == "seed");
            }
            await res.WriteAsJsonAsync(new { nickname = nick }, ctx.RequestAborted);
        }
        catch (Exception e) when (BoardFiles.Error(e))
        {
            if (!res.HasStarted) res.StatusCode = 503;
        }
    }
}
