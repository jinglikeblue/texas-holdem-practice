using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Holdem;
using QRCoder;

namespace Holdem.Server;

internal sealed class Peer(WebSocket ws, string address, Func<Task<string>> inviteBase, Func<string> webVersion)
{
    // Use explicitly declared fields only. Helper properties on TableView are local computations.
    internal static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true,
        IgnoreReadOnlyProperties = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 16
    };
    readonly Channel<RoomMessage> output = Channel.CreateBounded<RoomMessage>(48);
    public string Address => address;
    public Room Room, PendingRoom;
    public Player Player;
    public bool SharingWeb { get; private set; }
    public bool CanPauseWeb { get; private set; }

    public void Error(string text) => Send(new RoomMessage { Type = "error", Message = text });
    public void Welcome(string code, string secret, string pin, string inviteKey) =>
        Send(new RoomMessage { Type = "welcome", Token = secret, Code = code, Pin = pin,
            Invite = "/#/room/" + code + "/" + inviteKey });

    public void Abort() => ws.Abort();

    // The desktop link is distinct from a seat. File checks and QR generation
    // run outside the room lock, and no room number is issued for this socket.
    void ShareWeb(RoomHub hub, RoomCommand request)
    {
        if (webVersion == null || Room != null || PendingRoom != null || SharingWeb)
            { Error("仅本机客户端可以开启网页共享"); return; }
        string version = webVersion();
        if (string.IsNullOrEmpty(version)) { Error("服务未包含同版本网页，请检查发布包"); return; }
        // Older desktops would immediately relaunch the server on disconnect.
        CanPauseWeb = request.CanPauseWeb;
        if (!hub.BeginSharing(this, request.Id)) { Error("服务正在维护或关闭，请稍后重试"); return; }
        SharingWeb = true;
        Send(new RoomMessage { Type = "web", Invite = "/", WebVersion = version });
    }

    public void Send(RoomMessage message)
    {
        if (!output.Writer.TryWrite(message)) Abort();
    }

    async Task WriteLoop(CancellationToken stop)
    {
        try
        {
            await foreach (var message in output.Reader.ReadAllAsync(stop))
            {
                // Resolve only when sending a link, outside the room lock. Directory polls and
                // readiness pings do not need to retest every network adapter.
                if (message.Invite != null && message.Type is ("welcome" or "web"))
                {
                    message.Invite = await inviteBase() + message.Invite;
                    using var qr = QRCodeGenerator.GenerateQrCode(message.Invite, QRCodeGenerator.ECCLevel.M);
                    message.Qr = string.Concat(qr.ModuleMatrix.SelectMany(row => row.Cast<bool>()).Select(b => b ? '1' : '0'));
                }
                // Keep an entire report consistent while sending long room histories
                // as consecutive packets below the client's per-message limit.
                const int pageSize = 512;
                var entries = message.BuyIns;
                int count = entries?.Length ?? 0;
                for (int offset = 0; ; offset += pageSize)
                {
                    if (count > pageSize)
                    {
                        message.MoreScores = offset + pageSize < count;
                        message.BuyIns = entries[offset..Math.Min(offset + pageSize, count)];
                    }
                    byte[] payload = JsonSerializer.SerializeToUtf8Bytes(message, Json);
                    await ws.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, true, stop);
                    if (!message.MoreScores) break;
                }
            }
        }
        catch { Abort(); throw; }
    }

    public async Task Run(RoomHub hub, CancellationToken aborted, CancellationToken stopping)
    {
        // Idle directory connections should not delay a tray stop until their timeout.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(aborted, stopping);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        Task writer = WriteLoop(timeout.Token);
        byte[] buffer = new byte[4096];
        long window = Environment.TickCount64;
        int used = 0, count = 0;
        try
        {
            while (ws.State == WebSocketState.Open)
            {
                var piece = await ws.ReceiveAsync(buffer.AsMemory(used), timeout.Token);
                if (piece.MessageType != WebSocketMessageType.Text) break;
                used += piece.Count;
                if (!piece.EndOfMessage)
                {
                    if (used == buffer.Length) break;
                    continue;
                }
                long now = Environment.TickCount64;
                if (now - window >= 1000) { window = now; count = 0; }
                if (++count > 32) break;
                RoomCommand cmd;
                try { cmd = JsonSerializer.Deserialize<RoomCommand>(buffer.AsSpan(0, used), Json); }
                catch (JsonException e) when (e.Path == "$.BuyIn")
                {
                    // Refuse a fractional or overflowing amount without turning
                    // an observer's input mistake into a disconnected seat.
                    used = 0;
                    Send(new RoomMessage { Type = Room == null ? "error" : "seat-error", Message = "请输入整数筹码" });
                    continue;
                }
                used = 0;
                if (cmd?.Op == "web" && cmd.Protocol == RoomProtocol.Version) ShareWeb(hub, cmd);
                else if (SharingWeb && cmd?.Op != "ping") break;
                else hub.Dispatch(this, cmd);
                if (Room != null || SharingWeb) timeout.CancelAfter(Timeout.Infinite);
                else if (PendingRoom != null) timeout.CancelAfter(RoomProtocol.RequestMs + 5000);
                if (cmd?.Op == "leave") break;
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or JsonException) { }
        finally
        {
            hub.Disconnected(this);
            output.Writer.TryComplete();
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            try
            {
                await writer;
                if (ws.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closed", timeout.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
        }
    }
}
