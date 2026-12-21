using Holdem;
using Holdem.Server;
using System.Net;
using Microsoft.AspNetCore.StaticFiles;

// Default to loopback. The host explicitly selects --lan or uses a loopback reverse proxy.
Console.OutputEncoding = System.Text.Encoding.UTF8;
var lan = args.Contains("--lan");
var embedded = args.Contains("--embedded");
// Retain the old --require-pin argument for existing deployments. All rooms now require a PIN.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
    Args = args.Where(a => a != "--lan" && a != "--require-pin" && a != "--embedded").ToArray(),
    ContentRootPath = AppContext.BaseDirectory
});
int port = builder.Configuration.GetValue("port", RoomProtocol.DefaultPort);
// Compare complete browser origins, including the port. A proxy can specify
// a public HTTPS origin even though the local service itself uses HTTP.
static string Site(string raw)
{
    if (raw == null) return null;
    if (raw.Length > 200 || !Uri.TryCreate(raw, UriKind.Absolute, out var site) ||
        (site.Scheme != "https" && site.Scheme != "http") || site.UserInfo.Length > 0 ||
        site.PathAndQuery != "/" || site.Fragment.Length > 0)
        throw new ArgumentException("服务器地址格式示例 https://example.com");
    return site.GetLeftPart(UriPartial.Authority);
}
string published = Site(builder.Configuration["public-url"]), extraOrigin = Site(builder.Configuration["origin"]);
if (port is < 1 or > 65535) throw new ArgumentException($"请使用 --port {RoomProtocol.DefaultPort} 指定有效端口");

builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.UseUrls($"http://{(lan ? "0.0.0.0" : "127.0.0.1")}:{port}");
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxConcurrentUpgradedConnections = 900);
builder.Services.AddSingleton(sp => new RoomHub(embedded, sp.GetRequiredService<IHostApplicationLifetime>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<RoomHub>());
if (embedded) builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(2));
await using var app = builder.Build();

app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(8), KeepAliveTimeout = TimeSpan.FromSeconds(12) });
string version = typeof(RoomHub).Assembly.GetName().Version?.ToString(3);
var health = new ServiceHealth("Holdem", RoomProtocol.Version, version);
using var http = new HttpClient(new SocketsHttpHandler {
    UseProxy = false, AllowAutoRedirect = false, UseCookies = false
}) { MaxResponseContentBufferSize = 128 * 1024 };
var probe = new LanProbe(http, port, health);
// A server-only build can still host PC games. Advertise a URL only if the bundled
// website is complete and carries this server's version.
bool HasWebGame()
{
    string root = app.Environment.WebRootPath;
    if (string.IsNullOrEmpty(root)) return false;
    try
    {
        string page = Path.Combine(root, "index.html"), build = Path.Combine(root, "Build");
        return File.Exists(page) && File.ReadAllText(page).Contains("productVersion: \"" + version + "\"") &&
            Directory.Exists(build) && new[] { "*.loader.js", "*.data.unityweb", "*.wasm.unityweb", "*.framework.js.unityweb" }
                .All(pattern => Directory.EnumerateFiles(build, pattern).Any(file => new FileInfo(file).Length > 0));
    }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
}
app.MapGet("/health", () => Results.Json(health));
app.MapGet("/ws", async (HttpContext context, RoomHub hub) =>
{
    if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = 400; return; }
    var host = context.Request.Host;
    string origin = context.Request.Headers.Origin.ToString();
    // Allow a local IIS website on HTTP port 80 to use this PC's socket. Keep
    // different machines or other web ports behind the explicit --origin option.
    bool loopback = host.Host is "127.0.0.1" or "localhost";
    bool localSite = published == null && host.Port == port &&
        string.Equals(origin, "http://" + host.Host, StringComparison.OrdinalIgnoreCase) &&
        (loopback || (lan && LanAddresses.Current().Contains(host.Host)));
    // Native clients do not send Origin.
    if (!string.IsNullOrEmpty(origin) &&
        !localSite &&
        !string.Equals(origin, published, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(origin, extraOrigin, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(origin, "http://" + host.Value, StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = 403;
        return;
    }

    bool localConnection = loopback && host.Port == port &&
        context.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote);
    bool localPlayer = origin.Length == 0 && localConnection;
    string link = published ?? "http://" + host.Value;
    if (link.Length > 220 || host.Host.Length == 0) { context.Response.StatusCode = 400; return; }
    async Task<string> InviteBase()
    {
        if (published != null || !lan || !localConnection) return link;
        var address = await probe.RefreshAsync(HasWebGame, app.Lifetime.ApplicationStopping);
        return $"http://{address}:{port}";
    }
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var peer = new Peer(socket, context.Connection.RemoteIpAddress?.ToString() ?? "local", InviteBase,
        localPlayer ? () => HasWebGame() ? version : "" : null);
    await peer.Run(hub, context.RequestAborted);
});

// Restrict static hosting to the bundled client. Server settings, executable and logs stay outside wwwroot.
if (Directory.Exists(app.Environment.WebRootPath))
{
    var types = new FileExtensionContentTypeProvider();
    types.Mappings[".unityweb"] = "application/octet-stream";
    app.UseDefaultFiles();
    app.UseStaticFiles(new StaticFileOptions {
        ContentTypeProvider = types,
        OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache"
    });
}
else app.MapGet("/", () => "德州扑克房间服务已启动，请用游戏客户端加入。");
// Start listening before testing our own URLs. A desktop connecting immediately
// also waits for a checked address, never an unverified first adapter.
try
{
    await app.StartAsync();
    Console.WriteLine($"德州扑克房间服务 v{version}  ·  本机 http://127.0.0.1:{port}/");
    if (published != null) Console.WriteLine("邀请地址 " + published);
    else if (lan)
    {
        var address = await probe.RefreshAsync(HasWebGame, app.Lifetime.ApplicationStopping);
        Console.WriteLine(address == "127.0.0.1" ? "没有通过检测的局域网地址，仅本机可访问" :
            $"局域网地址已通过本机检测 http://{address}:{port}/");
    }
    Console.WriteLine("输入 4 位口令后，未开局可直接入座，已开局需房主同意。至少两人在线入座即可由房主发牌。");
    Console.WriteLine("房间和进行中的牌局保存在内存中。按 Ctrl+C 关闭服务。");
    await app.WaitForShutdownAsync();
}
// Another client may have won the race to start the same listener. Never take over
// that port or show a crash dialog for a failed background launch.
catch (IOException ex) when (embedded)
{
    Console.Error.WriteLine(ex.Message);
    Environment.ExitCode = 1;
}
