using System.Net;

namespace Holdem.Server;

// One immutable, versioned resource. Never forward a caller-supplied path,
// authority, cookies, credentials, query or redirect to the distribution site.
internal sealed class PcDownload
{
    readonly string name, local;
    readonly Uri source;
    const long Max = 1024L * 1024 * 1024;
    static readonly HttpClient client = new(new SocketsHttpHandler {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(6)
    }) { Timeout = TimeSpan.FromSeconds(20) };

    public PcDownload(string version, string webRoot, string directory, string site)
    {
        name = $"HoldemPractice-{version}-Windows-x64.zip";
        if (!string.IsNullOrWhiteSpace(site))
        {
            if (!Uri.TryCreate(site.TrimEnd('/') + "/", UriKind.Absolute, out var url) || url.UserInfo.Length != 0 ||
                url.Query.Length != 0 || url.Fragment.Length != 0 ||
                !(url.Scheme == "https" || (url.Scheme == "http" && url.IsLoopback)))
                throw new ArgumentException("下载站点须为 HTTPS 或本机 HTTP 根目录");
            source = new Uri(url, "downloads/" + name);
        }
        // A versioned local installation shares the already published WebGL
        // directory. There is never a copy inside the Windows package itself.
        var app = new DirectoryInfo(AppContext.BaseDirectory);
        var release = app.Name == "RoomServer" ? app.Parent?.Parent?.Parent : app.Parent;
        if (string.IsNullOrEmpty(directory))
        {
            directory = Path.Combine(webRoot, "downloads");
            if (release?.Name == version && release.Parent?.Name == "Builds")
                directory = Path.Combine(release.Parent.FullName, "WebGL", "downloads");
        }
        local = Path.GetFullPath(Path.Combine(directory, name));
    }

    public async Task Serve(HttpContext context, RequestDelegate next)
    {
        var request = context.Request;
        if (!request.Path.StartsWithSegments("/downloads")) { await next(context); return; }
        var response = context.Response;
        bool head = HttpMethods.IsHead(request.Method);
        if (!head && !HttpMethods.IsGet(request.Method)) { response.StatusCode = 405; return; }
        if (request.Path.Value != "/downloads/" + name) { response.StatusCode = 404; return; }

        void Headers(long size)
        {
            response.ContentType = "application/zip";
            response.ContentLength = size;
            response.Headers.ContentDisposition = "attachment; filename=\"" + name + "\"";
            response.Headers.XContentTypeOptions = "nosniff";
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        limit.CancelAfter(TimeSpan.FromMinutes(15));
        try
        {
            if (source == null)
            {
                var package = new FileInfo(local);
                if (!package.Exists || package.Length is <= 0 or > Max ||
                    package.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    package.Directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                { response.StatusCode = 404; return; }
                Headers(package.Length);
                if (!head) await response.SendFileAsync(local, limit.Token);
                return;
            }

            using var outbound = new HttpRequestMessage(head ? HttpMethod.Head : HttpMethod.Get, source);
            using var reply = await client.SendAsync(outbound, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (reply.StatusCode != HttpStatusCode.OK || reply.Content.Headers.ContentType?.MediaType != "application/zip" ||
                reply.Content.Headers.ContentLength is not long size || size is <= 0 or > Max)
            { response.StatusCode = reply.StatusCode == HttpStatusCode.NotFound ? 404 : 502; return; }
            Headers(size);
            if (!head) await reply.Content.CopyToAsync(response.Body, limit.Token);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            if (response.HasStarted) context.Abort();
            else { response.Clear(); response.StatusCode = 502; }
        }
    }
}
