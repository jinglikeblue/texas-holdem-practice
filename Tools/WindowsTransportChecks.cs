// Temporary Kestrel host for Test-WindowsTransport.ps1. No real credentials,
// game settings or system certificate stores are used or changed.
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Holdem;

internal static class TestHost
{
    public static bool LocalCA;
    static void Verify(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    public static async Task Main()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        // Schannel needs a key handle backed by its Windows provider. Do not
        // persist the key or install the issuer in an operating-system store.
        using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), null);
        File.WriteAllText("issuer.pem", certificate.ExportCertificatePem());
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(o => o.Listen(IPAddress.Loopback, 0, l => l.UseHttps(certificate)));
        await using var server = builder.Build();
        server.UseWebSockets();
        server.MapGet("/ok", () => "维护公告");
        server.MapGet("/large", () => new string('x', 1025));
        server.MapGet("/redirect", () => Results.Redirect("/ok"));
        var greeting = "筹码" + new string('A', 65000);
        var frame = Encoding.UTF8.GetBytes(new string('海', 42000) + "🌊");
        int requests = 0;
        server.Map("/ws", async (HttpContext ctx) =>
        {
            using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
            Interlocked.Increment(ref requests);
            var buffer = new byte[70000];
            int n = 0;
            while (true)
            {
                var part = await ws.ReceiveAsync(buffer.AsMemory(n), ctx.RequestAborted);
                n += part.Count;
                if (part.EndOfMessage) break;
            }
            Verify(Encoding.UTF8.GetString(buffer, 0, n) == greeting, "outgoing text");
            // Cut across a UTF-8 character and exceed the client's receive buffer.
            await ws.SendAsync(frame.AsMemory(0, 10001), WebSocketMessageType.Text, false, ctx.RequestAborted);
            await ws.SendAsync(frame.AsMemory(10001), WebSocketMessageType.Text, true, ctx.RequestAborted);
            await ws.SendAsync("next"u8.ToArray().AsMemory(), WebSocketMessageType.Text, true, ctx.RequestAborted);
            await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "done", ctx.RequestAborted);
        });
        await server.StartAsync();
        int port = new Uri(server.Urls.Single()).Port;
        string host = "localhost:" + port;
        string wrong = "127.0.0.1:" + port;
        string Get(string address, string path) => WindowsSecureTransport.ReadText(new Uri("https://" + address + path));

        void Exercise(string address, bool valid)
        {
            var session = new WindowsSecureTransport();
            Verify(session.Queue(greeting, "probe"), "outgoing queue");
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var received = new List<string>();
            int sent = 0;
            try
            {
                session.Run("wss://" + address + "/ws", deadline.Token,
                    id => { if (id == "probe") sent++; }, received.Add);
            }
            catch (IOException) when (!valid) { }
            Verify(!session.Connected && !deadline.IsCancellationRequested, "worker closed");
            if (valid)
                Verify(sent == 1 && received.SequenceEqual([Encoding.UTF8.GetString(frame), "next"]), "frame assembly");
            else Verify(sent == 0 && received.Count == 0, "invalid connection sent data");
        }

        try
        {
            Verify(Get(host, "/ok") == null, "untrusted certificate accepted");
            Exercise(host, false);
            LocalCA = true;
            Verify(Get(wrong, "/ok") == null, "incorrect hostname accepted");
            Exercise(wrong, false);
            Verify(requests == 0, "untrusted connection reached handler");
            Console.WriteLine("PASS HTTPS and WSS reject untrusted certificates and wrong hostnames");
            Verify(Get(host, "/ok") == "维护公告", "HTTPS text");
            Verify(Get(host, "/large") == null && Get(host, "/redirect") == null, "size or redirect guard");
            Console.WriteLine("PASS HTTPS text, response size and redirect guards");
            Exercise(host, true);
            Exercise(host, true);
            Verify(requests == 2, "reconnect");
            Console.WriteLine("PASS WSS send, split UTF-8, large fragmented frames, ordering, close and reconnect");
        }
        finally { await server.StopAsync(); }
    }
}
