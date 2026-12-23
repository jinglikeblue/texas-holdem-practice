using Holdem;
using Holdem.Server;
using Holdem.Management;
using System.Net;
using Microsoft.AspNetCore.StaticFiles;

// Default to loopback. The host explicitly selects --lan or uses a loopback reverse proxy.
// Only the GUI apphost owns a tray. Console, service and Linux deployments
// retain normal terminal output and Ctrl+C without depending on Explorer.
bool desktop = OperatingSystem.IsWindows() && Environment.UserInteractive &&
    string.Equals(Path.GetFileName(Environment.ProcessPath), "Holdem.RoomServer.exe", StringComparison.OrdinalIgnoreCase) &&
    !args.Contains("--no-tray") && !args.Contains("--restore-board");
if (!desktop || Console.IsOutputRedirected) Console.OutputEncoding = System.Text.Encoding.UTF8;
var lan = args.Contains("--lan");
var embedded = args.Contains("--embedded");
WindowsTray tray = null;
try
{
    string error;
    do
    {
        error = null;
        try
        {
            if (!await ServeAsync()) break;
            Console.WriteLine("服务器已停止，可从系统托盘重新启动或关闭程序。");
        }
        catch (Exception ex) when ((tray != null || embedded) && (ex is IOException or UnauthorizedAccessException))
        {
            // Never take over an occupied port. A failed manual restart can be retried.
            Console.Error.WriteLine(ex.Message);
            if (tray == null) { Environment.ExitCode = 1; break; }
            error = ex is IOException ? "启动失败，请检查端口占用和文件状态。其他实例未被关闭。" :
                "启动失败，请检查本机目录和服务运行权限。";
        }
    } while (tray != null && await tray.WaitForStartAsync(error));
}
finally { tray?.Dispose(); }

// A stopped tray owns no listening socket, management pipe or profit file.
// Each restart gets a fresh host with the same launch options and data path.
async Task<bool> ServeAsync()
{
    // Retain the old --require-pin argument for existing deployments. All rooms now require a PIN.
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
        Args = args.Where(a => a != "--lan" && a != "--require-pin" && a != "--embedded" && a != "--no-tray").ToArray(),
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
    string linkFile = builder.Configuration["control-link"] ?? Environment.GetEnvironmentVariable("HOLDEM_CONTROL_LINK");
    ControlLink linkConfig = string.IsNullOrEmpty(linkFile) ? null : ControlLink.Read(linkFile);
    if (linkConfig != null && File.Exists(linkConfig.NetworkFile))
    {
        var boot=Wire.Read<BootSettings>(linkConfig.NetworkFile);
        if (!boot.Valid || boot.Port==linkConfig.Port) throw new InvalidDataException("受管启动配置无效");
        port=boot.Port;
        lan=boot.Lan;
        published=string.IsNullOrEmpty(boot.Url)?null:Site(boot.Url);
        extraOrigin=string.IsNullOrEmpty(boot.Origin)?null:Site(boot.Origin);
    }
    if (port is < 1 or > 65535) throw new ArgumentException($"请使用 --port {RoomProtocol.DefaultPort} 指定有效端口");

    builder.Logging.SetMinimumLevel(LogLevel.Warning);
    string gameUrl=$"http://{(lan ? "0.0.0.0" : "127.0.0.1")}:{port}";
    if (linkConfig!=null) builder.WebHost.UseUrls(gameUrl,"http://127.0.0.1:"+linkConfig.Port);
    else builder.WebHost.UseUrls(gameUrl);
    builder.WebHost.ConfigureKestrel(k => k.Limits.MaxConcurrentUpgradedConnections = 900);
    string testBoard = builder.Configuration["test-board"];
    if (!string.IsNullOrWhiteSpace(testBoard) && string.IsNullOrWhiteSpace(builder.Configuration["data-dir"]))
        throw new ArgumentException("--test-board 必须同时指定专用 --data-dir");
    string dataDirectory = Path.GetFullPath(builder.Configuration["data-dir"] ?? ProfitBook.DefaultDirectory(port));
    string webRoot = builder.Environment.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");
    if (dataDirectory.Equals(webRoot, StringComparison.OrdinalIgnoreCase) ||
        dataDirectory.StartsWith(Path.TrimEndingDirectorySeparator(webRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        throw new ArgumentException("请将 --data-dir 设在网页目录以外");
    string boardRoot = BoardFiles.QuickRoot(testBoard);
    if (builder.Configuration["restore-board"] is string backup)
    {
        if (!OperatingSystem.IsWindows() || embedded || builder.Configuration["confirm-restore"] != "恢复共享榜")
            throw new ArgumentException("仅允许在所有服务离线时由开服账户明确确认恢复共享榜");
        SharedBoard.Restore(boardRoot, backup, testBoard != null);
        Console.WriteLine("已核验并恢复入座即玩共享榜，原库另存于 Backups，请重新启动服务。");
        return false;
    }
    if (OperatingSystem.IsWindows() && (boardRoot.Equals(webRoot, StringComparison.OrdinalIgnoreCase) ||
        boardRoot.StartsWith(Path.TrimEndingDirectorySeparator(webRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
        throw new ArgumentException("共享榜不能位于网页目录");
    if (!string.IsNullOrEmpty(builder.Configuration["legacy-dir"]))
        Console.WriteLine("旧好友房成绩保持独立，不导入入座即玩盈利榜。");
    builder.Services.AddSingleton(_ => new RoomProfitStore(port, dataDirectory, testBoard));
    builder.Services.AddSingleton(_ => new QuickStore(dataDirectory));
    var operations = new Operations(linkConfig, new BootSettings(port,lan,published??"",extraOrigin??""),dataDirectory,webRoot);
    // An explicit tray restart keeps the service running until the user stops it.
    bool autoStop = embedded && tray == null;
    string version = typeof(RoomHub).Assembly.GetName().Version?.ToString(3);
    if (desktop && tray == null)
    {
        string logs = Path.Combine(builder.Configuration["data-dir"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HoldemPractice"),
            "RoomServerLogs", port.ToString());
        tray = WindowsTray.TryCreate(port, version, logs, lan ? "局域网" : "仅本机");
        // A failed first registration must not leave an invisible service running.
        if (tray == null) { Environment.ExitCode = 1; return false; }
    }
    builder.Services.AddSingleton(sp => new RoomHub(autoStop, sp.GetRequiredService<IHostApplicationLifetime>(),
        sp.GetRequiredService<RoomProfitStore>(), sp.GetRequiredService<QuickStore>(), operations));
    builder.Services.AddHostedService(sp => sp.GetRequiredService<RoomHub>());
    if (embedded) builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(2));
    await using var app = builder.Build();

    operations.Map(app);
    app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(8), KeepAliveTimeout = TimeSpan.FromSeconds(12) });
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
    app.MapGet("/health", (RoomProfitStore scores) => Results.Json(new {
        health.Service, health.Protocol, health.Version, BoardScope = scores.Scope, QuickRanks = true
    }));
    // This small read-only feed is also used by a static IIS game page.
    // No session, room list or management connection is involved.
    app.MapGet("/announcement", (HttpContext ctx, RoomHub hub) =>
    {
        ctx.Response.Headers.CacheControl="no-store";
        ctx.Response.Headers.AccessControlAllowOrigin="*";
        return Results.Text(hub.PublicNotice(), "text/plain");
    });
    if (OperatingSystem.IsWindows())
    {
        // A browser on a different computer must use its own local profile.
        var localProfile = new LocalPlayerProfile(port, testBoard, builder.Configuration["nickname-origin"]);
        app.MapMethods(LocalPlayerProfile.Route, new[] { "POST", "OPTIONS" }, localProfile.Serve);
    }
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
        Interlocked.Increment(ref operations.Connections);
        try { await peer.Run(hub, context.RequestAborted, app.Lifetime.ApplicationStopping); }
        finally { Interlocked.Decrement(ref operations.Connections); }
    });

    // Restrict static hosting to the bundled client. Server settings, executable and logs stay outside wwwroot.
    var downloads = new PcDownload(version, webRoot, builder.Configuration["download-dir"],
        builder.Configuration["download-base"] ?? Environment.GetEnvironmentVariable("HOLDEM_DOWNLOAD_BASE"));
    app.Use(downloads.Serve);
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
    try { await app.StartAsync(); }
    catch (IOException)
    {
        // A failed bind may already have started the room timer. Signal normal
        // shutdown before disposing the host so it cannot outlive a retry.
        app.Lifetime.StopApplication();
        throw;
    }
    var hub = app.Services.GetRequiredService<RoomHub>();
    // The tray stays available when the HTTP listener is stopped. Unmanaged
    // console processes and other installations never inherit board privileges.
    int owner = embedded ? builder.Configuration.GetValue<int>("managed-by") : 0;
    if (OperatingSystem.IsWindows() && (tray != null || owner > 0))
        _ = new LocalPipe(hub, port, HasWebGame, tray, lan, autoStop).Run(owner, app.Lifetime.ApplicationStopping);
    Console.WriteLine($"德州扑克房间服务 v{version}  ·  本机 http://127.0.0.1:{port}/");
    string home = published ?? $"http://127.0.0.1:{port}";
    if (published != null) Console.WriteLine("邀请地址 " + published);
    else if (lan)
    {
        var address = await probe.RefreshAsync(HasWebGame, app.Lifetime.ApplicationStopping);
        home = $"http://{address}:{port}";
        Console.WriteLine(address == "127.0.0.1" ? "没有通过检测的局域网地址，仅本机可访问" :
            $"局域网地址已通过本机检测 http://{address}:{port}/");
    }
    Console.WriteLine("输入 4 位口令后，未开局可直接入座，已开局需房主同意。至少两人在线入座即可由房主发牌。");
    Console.WriteLine("好友房和未完成的牌局只保存在内存。常驻牌桌和房间积分在重启后保留。按 Ctrl+C 关闭服务。");
    Console.WriteLine("服务实例数据目录 " + dataDirectory);
    var scores = app.Services.GetRequiredService<RoomProfitStore>();
    Console.WriteLine("入座即玩盈利榜数据目录 " + (scores.Shared?.Folder ??
        (OperatingSystem.IsWindows() ? "共享库不可用" : BoardFiles.QuickRoot(dataDirectory))));
    if (!scores.Ready) tray?.Log("共享榜未就绪，请检查存储和待入账记录");
    tray?.Running(hub, home.TrimEnd('/') + "/");
    await app.WaitForShutdownAsync();
    tray?.Log(hub.WaitForRestart ? "已释放端口" : "已安全退出");
    return hub.WaitForRestart;
}
