using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Holdem.Server;

internal sealed record ServiceHealth(string Service, int Protocol, string Version);

// Only probe addresses on this machine. Never send an invitation, PIN or room request.
internal sealed class LanProbe(HttpClient http, int port, ServiceHealth expected)
{
    readonly object gate = new();
    Task<string> pending;

    // Startup and the first desktop connection can overlap. Share work in flight,
    // but don't reuse an old result after a new launch or a manual refresh.
    public Task<string> RefreshAsync(Func<bool> hasWebGame, CancellationToken stopping)
    {
        lock (gate)
        {
            if (pending == null || pending.IsCompleted)
                pending = SelectAsync(LanAddresses.Current(), hasWebGame(), stopping);
            return pending;
        }
    }

    internal async Task<string> SelectAsync(string[] addresses, bool checkWeb, CancellationToken stopping)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        // Keep network preference order even if a lower-priority adapter responds first.
        var checks = addresses.Select(ip => CheckAsync(ip, checkWeb, deadline.Token)).ToArray();
        var results = await Task.WhenAll(checks);
        int first = Array.IndexOf(results, true);
        return first < 0 ? IPAddress.Loopback.ToString() : addresses[first];
    }

    async Task<bool> CheckAsync(string ip, bool checkWeb, CancellationToken token)
    {
        var site = new Uri($"http://{ip}:{port}/");
        try
        {
            using var health = await http.GetAsync(new Uri(site, "health"), token);
            if (health.StatusCode != HttpStatusCode.OK ||
                await health.Content.ReadFromJsonAsync<ServiceHealth>(token) != expected) return false;

            // A native-only release can still host desktop players.
            if (!checkWeb) return true;
            using var page = await http.GetAsync(site, token);
            if (page.StatusCode != HttpStatusCode.OK) return false;
            var html = await page.Content.ReadAsStringAsync(token);
            return html.Contains($"productVersion: \"{expected.Version}\"") && html.Contains("createUnityInstance(");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }
}
