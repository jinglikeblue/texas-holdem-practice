using Holdem;
using Holdem.Server;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.StaticFiles;

// Default to loopback. The host explicitly selects --lan or uses a loopback reverse proxy.
Console.OutputEncoding = System.Text.Encoding.UTF8;
var lan = args.Contains("--lan");
var requirePin = args.Contains("--require-pin");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
    Args = args.Where(a => a != "--lan" && a != "--require-pin").ToArray(),
    ContentRootPath = AppContext.BaseDirectory
});
int port = builder.Configuration.GetValue("port", 8080);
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
if (port is < 1 or > 65535) throw new ArgumentException("请使用 --port 8080 指定有效端口");

builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.UseUrls($"http://{(lan ? "0.0.0.0" : "127.0.0.1")}:{port}");
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxConcurrentUpgradedConnections = 900);
builder.Services.AddSingleton(new RoomHub(requirePin));
builder.Services.AddHostedService(sp => sp.GetRequiredService<RoomHub>());
var app = builder.Build();
// Prefer the adapter with an IPv4 gateway over virtual and host-only adapters.
var addresses = !lan ? Array.Empty<string>() : NetworkInterface.GetAllNetworkInterfaces()
    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
    .Select(n => n.GetIPProperties())
    .OrderByDescending(p => p.GatewayAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork))
    .SelectMany(p => p.UnicastAddresses)
    .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."))
    .Select(a => a.Address.ToString()).Distinct().ToArray();

app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(8), KeepAliveTimeout = TimeSpan.FromSeconds(12) });
app.MapGet("/health", () => Results.Json(new {
    service = "Holdem", protocol = RoomProtocol.Version,
    version = typeof(RoomHub).Assembly.GetName().Version?.ToString(3)
}));
app.MapGet("/ws", async (HttpContext context, RoomHub hub) =>
{
    if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = 400; return; }
    var host = context.Request.Host;
    string origin = context.Request.Headers.Origin.ToString();
    // Native clients don't send Origin. Browser clients use the served page, or an explicit additional site.
    if (!string.IsNullOrEmpty(origin) &&
        !string.Equals(origin, published, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(origin, extraOrigin, StringComparison.OrdinalIgnoreCase) &&
        !string.Equals(origin, "http://" + host.Value, StringComparison.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = 403;
        return;
    }

    string link = published ?? "http://" + host.Value;
    if (published == null && lan && addresses.Length > 0 && (host.Host is "127.0.0.1" or "localhost"))
        link = $"http://{addresses[0]}:{port}";
    if (link.Length > 220 || host.Host.Length == 0) { context.Response.StatusCode = 400; return; }
    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var peer = new Peer(socket, context.Connection.RemoteIpAddress?.ToString() ?? "local", link);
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
app.Lifetime.ApplicationStarted.Register(() =>
{
    Console.WriteLine($"德州扑克房间服务  ·  本机 http://127.0.0.1:{port}/");
    if (lan) foreach (string ip in addresses) Console.WriteLine($"局域网试玩 http://{ip}:{port}/");
    if (published != null) Console.WriteLine("邀请地址 " + published);
    if (requirePin) Console.WriteLine("创建房间须设置 4～8 位数字口令。");
    Console.WriteLine("房间和进行中的牌局保存在内存中。按 Ctrl+C 关闭服务。");
});
await app.RunAsync();
