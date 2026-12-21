using Holdem;
using System.Security.Cryptography;

namespace Holdem.Server;

// No socket writes under the state lock. Commands and timer transitions serialize
// through one gate, so a check and its resulting state can never race another request.
internal sealed class RoomHub(bool embedded, IHostApplicationLifetime lifetime) : BackgroundService
{
    const int MaxRooms = 128;
    const int IdleMs = 15000;
    long idleUntil = Environment.TickCount64 + IdleMs;
    bool shuttingDown;
    readonly object gate = new();
    readonly Dictionary<string, Room> rooms = new();
    readonly HashSet<Peer> webHosts = new();
    readonly Dictionary<string, (long Until, int Count)> attempts = new();

    public void Dispatch(Peer peer, RoomCommand cmd)
    {
        lock (gate)
        {
            if (shuttingDown) { peer.Error("本机服务正在关闭，请重新开房"); return; }
            long now = Environment.TickCount64;
            if (cmd == null || cmd.Protocol != RoomProtocol.Version) { peer.Error("版本不一致，请更新客户端"); return; }
            if (cmd.Op == "ping")
            {
                // Leave enough time between the local readiness probe and its create command.
                if (embedded && peer.Address == "127.0.0.1") idleUntil = now + IdleMs;
                peer.Send(new RoomMessage { Type = "pong" });
                return;
            }
            if (cmd.Op == "leave")
            {
                Remove(peer, true, now);
                peer.Send(new RoomMessage { Type = "left" });
                return;
            }
            if (peer.PendingRoom != null) { peer.Error("已有申请，请等待房主处理"); return; }
            if (peer.Room != null)
            {
                string error = peer.Room.Execute(peer.Player, cmd, now);
                // Reject only the matching pending request on a client that has several actions in flight.
                if (error != null && cmd.Op == "away" && cmd.Id?.Length <= 64)
                    peer.Send(new RoomMessage { Type = "error", RequestId = cmd.Id, Message = error });
                else if (error != null) peer.Error(error);
                return;
            }
            if (cmd.Op == "list")
            {
                peer.Send(new RoomMessage { Type = "rooms", Rooms = rooms.Values.Select(r => r.Listing()).ToArray() });
                return;
            }
            if (cmd.Op != "resume")
            {
                if (!attempts.TryGetValue(peer.Address, out var rate) || rate.Until <= now)
                    rate = (now + 60000, 0);
                if (rate.Count >= 60) { peer.Error("尝试过于频繁，请稍后重试"); return; }
                attempts[peer.Address] = (rate.Until, rate.Count + 1);
            }
            if (cmd.Op == "create")
            {
                if (rooms.Count >= MaxRooms) { peer.Error("房间已满，请稍后重试"); return; }
                if (cmd.Capacity < RoomProtocol.MinSeats || cmd.Capacity > RoomProtocol.MaxSeats)
                    { peer.Error("房间人数应为 2～9 人"); return; }
                if (!RoomProtocol.ValidPin(cmd.Pin)) { peer.Error("口令必须是 4 位数字"); return; }
                string code;
                do code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
                while (rooms.ContainsKey(code));
                var room = new Room(code, cmd.Capacity, cmd.Pin);
                string error = room.Add(peer, cmd.Nick, now, cmd.AutoNick);
                if (error != null) peer.Error(error);
                else rooms.Add(code, room);
                return;
            }
            if (cmd.Op != "join" && cmd.Op != "resume") { peer.Error("请先加入房间"); return; }
            if (!RoomProtocol.Digits(cmd.Code, 6, 6) || !rooms.TryGetValue(cmd.Code, out var target))
                { peer.Error("房间不存在或已关闭"); return; }
            // Only a verified room-specific invitation grants public mid-hand access.
            // PIN applicants keep the existing private waiting room.
            string problem;
            if (cmd.Op == "resume") problem = target.Resume(peer, cmd.Token, now);
            else if (!string.IsNullOrEmpty(cmd.InviteKey))
                problem = target.AcceptsInvitation(cmd.InviteKey) ? target.Add(peer, cmd.Nick, now, cmd.AutoNick, invited:true) :
                    "邀请链接已失效，请获取新链接";
            else problem = !RoomProtocol.ValidPin(cmd.Pin) ? "口令必须是 4 位数字" :
                !target.Matches(cmd.Pin) ? "房间口令错误" : target.Add(peer, cmd.Nick, now, cmd.AutoNick);
            if (problem != null) peer.Error(problem);
        }
    }

    // Each running desktop client can hold the same service open without occupying a seat.
    public bool BeginSharing(Peer peer)
    {
        lock (gate) return !shuttingDown && webHosts.Add(peer);
    }

    public void Disconnected(Peer peer)
    {
        lock (gate)
        {
            webHosts.Remove(peer);
            Remove(peer, false, Environment.TickCount64);
        }
    }

    void Remove(Peer peer, bool leave, long now)
    {
        peer.PendingRoom?.Withdraw(peer, now);
        var room = peer.Room;
        if (room == null) return;
        room.Detach(peer, leave, now);
        if (room.Empty) rooms.Remove(room.Code);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            lock (gate)
            {
                long now = Environment.TickCount64;
                foreach (var room in rooms.Values.ToArray())
                {
                    room.Tick(now);
                    if (room.Empty) rooms.Remove(room.Code);
                }
                foreach (var pair in attempts.Where(k => k.Value.Until <= now).ToArray()) attempts.Remove(pair.Key);

                // A departing host transfers the table. Even an offline seat retains its
                // reconnect window, so only a truly empty embedded service may shut down.
                if (embedded && (rooms.Count > 0 || webHosts.Count > 0)) idleUntil = now + IdleMs;
                if (embedded && now >= idleUntil) shuttingDown = true;
            }
            if (shuttingDown) { lifetime.StopApplication(); return; }
        }
    }
}
