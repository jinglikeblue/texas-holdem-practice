using System.Net;
using System.Net.Http.Json;
using Holdem.Server;
using Adapter = System.Net.NetworkInformation.NetworkInterfaceType;
using Candidate = Holdem.Server.LanAddresses.Candidate;

// The worker uses only a per-run fixture supplied by the test parent.
if (args.Length == 4 && args[0] == "--board-worker") { BoardChecks.Worker(args); return; }
if (args.Length == 2 && args[0] is "--local" or "--quick")
    { await LocalChecks.Run(args[1], args[0] == "--quick"); return; }

static Candidate Ip(string address, Adapter type = Adapter.Ethernet, bool gateway = true)
    => new(IPAddress.Parse(address), type, gateway);

static void Check(string[] expected, params Candidate[] adapters)
{
    var selected = LanAddresses.Select(adapters);
    if (!selected.SequenceEqual(expected))
        throw new Exception($"Expected [{string.Join(", ", expected)}], got [{string.Join(", ", selected)}]");
}

var wired = Ip("192.168.1.20");
var wifi = Ip("10.1.0.4", Adapter.Wireless80211);
var tunnel = Ip("198.18.0.1", (Adapter)53);
Check(["192.168.1.20"], tunnel, wired);
Check(["192.168.1.20"], wired, tunnel, wired);
Check(["10.1.0.4", "192.168.56.1"],
      Ip("10.8.0.1", Adapter.Tunnel), Ip("192.168.56.1", gateway: false), wifi);
Check([], Ip("::1"), Ip("127.0.0.1"), Ip("169.254.1.1"), tunnel, Ip("198.19.255.254"));
Check(["192.168.1.20"], Ip("198.18.0.1"), wired with { Gateway = false });
Check(["172.16.1.1", "198.20.0.1"], Ip("198.20.0.1"), Ip("172.16.1.1"));
Console.WriteLine("PASS LAN invitation address selection");
Console.WriteLine("Local candidates: " + string.Join(", ", LanAddresses.Current()));

ProfitChecks.Run();
if (OperatingSystem.IsWindows()) await BoardChecks.Run();
var expected = new ServiceHealth("Holdem", Holdem.RoomProtocol.Version, "0.9.13");
var handler = new TestServer(expected);
using var http = new HttpClient(handler);
var probe = new LanProbe(http, 18788, expected);
async Task Expect(string address, bool web, params string[] candidates)
{
    var selected = await probe.SelectAsync(candidates, web, CancellationToken.None);
    if (selected != address) throw new Exception($"Expected {address}, got {selected}");
}

const string good = "10.0.0.1", slow = "10.0.0.2", local = "127.0.0.1";
await Expect(local, true);
await Expect(slow, true, slow, good);
await Expect(good, true, "10.0.0.3", "10.0.0.4", "10.0.0.5", "10.0.0.6", "10.0.0.7", good);
await Expect(local, true, "10.0.0.3", "10.0.0.4", "10.0.0.5", "10.0.0.6", "10.0.0.7", "10.0.0.8");
await Expect("10.0.0.6", false, "10.0.0.6");
await Expect(good, true, "10.0.0.9", good);
Console.WriteLine("PASS LAN probes: priority, wrong service/protocol/version, unavailable web, timeout, fallback and PC-only");

sealed class TestServer(ServiceHealth health) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var uri = request.RequestUri;
        if (request.Method != HttpMethod.Get || uri.Port != 18788 || uri.PathAndQuery is not ("/health" or "/"))
            throw new Exception("Unexpected probe request");
        if (uri.Host == "10.0.0.2") await Task.Delay(20, token);
        if (uri.Host == "10.0.0.9") await Task.Delay(Timeout.Infinite, token);
        if (uri.Host == "10.0.0.8") throw new HttpRequestException("Unreachable");
        if (uri.AbsolutePath == "/health")
            return new HttpResponseMessage { Content = JsonContent.Create(uri.Host switch {
                "10.0.0.3" => health with { Service = "Other" },
                "10.0.0.4" => health with { Protocol = 4 },
                "10.0.0.5" => health with { Version = "0.9.10" },
                _ => health
            }) };
        if (uri.Host == "10.0.0.6") return new HttpResponseMessage(HttpStatusCode.NotFound);
        string version = uri.Host == "10.0.0.7" ? "0.9.10" : health.Version;
        return new HttpResponseMessage { Content = new StringContent($"createUnityInstance(canvas, {{ productVersion: \"{version}\" }})") };
    }
}
