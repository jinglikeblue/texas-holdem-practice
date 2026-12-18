using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Holdem;
using QRCoder;

namespace Holdem.Server;

internal sealed class Peer(WebSocket ws, string address, string inviteBase)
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

    public void Error(string text) => Send(new RoomMessage { Type = "error", Message = text });
    public void Welcome(string code, string secret, string pin) =>
        Send(new RoomMessage { Type = "welcome", Token = secret, Code = code, Pin = pin,
            Invite = inviteBase + "/#/room/" + code });

    public void Abort() => ws.Abort();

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
                // Only the public invitation is encoded. Never encode a PIN or a resume token.
                if (message.Type == "welcome")
                {
                    using var qr = QRCodeGenerator.GenerateQrCode(message.Invite, QRCodeGenerator.ECCLevel.M);
                    message.Qr = string.Concat(qr.ModuleMatrix.SelectMany(row => row.Cast<bool>()).Select(b => b ? '1' : '0'));
                }
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(message, Json);
                await ws.SendAsync(payload.AsMemory(), WebSocketMessageType.Text, true, stop);
            }
        }
        catch { Abort(); throw; }
    }

    public async Task Run(RoomHub hub, CancellationToken aborted)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(aborted);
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
                var cmd = JsonSerializer.Deserialize<RoomCommand>(buffer.AsSpan(0, used), Json);
                used = 0;
                hub.Dispatch(this, cmd);
                if (Room != null) timeout.CancelAfter(Timeout.Infinite);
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
