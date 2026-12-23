using Holdem;
using System.Security.Cryptography;

namespace Holdem.Server;

// No socket writes under the state lock. Commands and timer transitions serialize
// through one gate, so a check and its resulting state can never race another request.
internal sealed partial class RoomHub(bool embedded, IHostApplicationLifetime lifetime, RoomProfitStore profits, QuickStore tables, Operations ops) : BackgroundService
{
    int MaxRooms => ops.Policy.Max;
    const int IdleMs = 15000;
    long idleUntil = Environment.TickCount64 + IdleMs;
    bool shuttingDown;
    readonly object gate = new();
    readonly Dictionary<string, Room> rooms = new();
    readonly Dictionary<Peer, string> webHosts = new();
    readonly Dictionary<string, (long Until, int Count)> attempts = new();

    public string PublicNotice()
    {
        lock(gate) return Announcement ?? "";
    }

    public void Dispatch(Peer peer, RoomCommand cmd)
    {
        lock (gate)
        {
            if (shuttingDown) { peer.Error("本机服务正在关闭，请重新开房"); return; }
            if (maintenance) { peer.Error("服务正在维护，请稍后重试"); return; }
            long now = Environment.TickCount64;
            if (cmd == null || cmd.Protocol != RoomProtocol.Version) { peer.Error("版本不一致，请更新客户端"); return; }
            if (cmd.Op == "ping")
            {
                // Leave enough time between the local readiness probe and its create command.
                if (embedded && peer.Address == "127.0.0.1") idleUntil = now + IdleMs;
                // Echo only the bounded correlation id to this connection. Legacy
                // readiness checks and heartbeats can still omit it entirely.
                string probe = cmd.Id is { Length: > 0 and <= 64 } ? cmd.Id : null;
                peer.Send(new RoomMessage { Type = "pong", RequestId = probe });
                return;
            }
            if (cmd.Op == "leave")
            {
                Remove(peer, true, now);
                peer.Send(new RoomMessage { Type = "left" });
                return;
            }
            if (cmd.Op == "announcement")
            {
                peer.Send(new RoomMessage { Type="announcement", Announcement=Announcement });
                return;
            }
            // The maintenance gate never blocks the original session's resume,
            // decisions, scores or explicit exit. New entry paths share the gate.
            bool blocked = cmd.Op switch
            {
                "create" => !ops.Policy.Create || draining!=null,
                "join" or "apply" or "approve" => !ops.Policy.Join || draining!=null,
                "quickSit" or "quickWatch" => !ops.Policy.Quick || draining!=null,
                _ => false
            };
            if (blocked)
            {
                peer.Send(new RoomMessage {
                    Type = peer.Room!=null && cmd.Op=="quickSit" ? "seat-error" :
                        cmd.Op=="apply"?"apply-error":"error",
                    Message=draining!=null?"正在等待空房维护，暂停新进入":"管理员已暂停此项操作，请稍后重试",
                    RequestId = cmd.Op=="approve" ? cmd.Id : null
                });
                return;
            }
            if (peer.PendingRoom != null)
            {
                // A retransmitted join must not eject a PIN applicant from the waiting screen.
                if (cmd.Op == "join" && cmd.Code == peer.PendingRoom.Code)
                    peer.Send(new RoomMessage { Type = "pending", Code = cmd.Code });
                else peer.Error("已有申请，请等待房主处理");
                return;
            }
            // WebGL has one game socket. Keep public lookups independent of the
            // player's room commands, revision and turn state.
            if (cmd.Op == "leaders")
            {
                var board = profits.Rankings();
                board.QuickRanks = true;
                board.RequestId = cmd.Id?.Length <= 64 ? cmd.Id : null;
                peer.Send(board);
                return;
            }
            if (peer.Room != null)
            {
                string error = peer.Room.Execute(peer.Player, cmd, now);
                // Reject only the matching pending request on a client that has several actions in flight.
                if (error != null && cmd.Op is ("away" or "approve" or "reject") && cmd.Id?.Length <= 64)
                    peer.Send(new RoomMessage { Type = "error", RequestId = cmd.Id, Message = error });
                else if (error != null) peer.Error(error);
                return;
            }
            if (cmd.Op == "list")
            {
                peer.Send(new RoomMessage { Type = "rooms", Announcement=Announcement, Rooms = rooms.Values.Where(r => !r.Persistent).Select(r => r.Listing()).ToArray() });
                return;
            }
            if (cmd.Op == "quickList")
            {
                QuickDirectory(peer, cmd);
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
                // Preserve local maintenance counts. A board outage must not block friends.
                Publish(addRoom:true);
                string code;
                do code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
                while (rooms.ContainsKey(code) || tables.Find(code) != null);
                // Replacing a connection changes the confirmation even if the head count stays the same.
                var room = new Room(code, cmd.Capacity, cmd.Pin, profits, () => generation++);
                room.RestrictEntry(EntryBlock(false));
                string error = room.Add(peer, cmd.Nick, now);
                if (error != null) { Publish(); peer.Error(error); }
                else { rooms.Add(code, room); generation++; LogEvent("房间","好友房 #"+code+" 已创建"); }
                return;
            }
            if (cmd.Op is "quickWatch" or "quickSit")
            {
                if (!rooms.TryGetValue(cmd.Code ?? "", out var quick) || !quick.Persistent)
                    peer.Error("牌桌已关闭，请重新选择");
                else if (quick.QuickJoin(peer, cmd, tables.Verify(cmd.Guest), now) is string issue) peer.Error(issue);
                return;
            }
            if (cmd.Op != "join" && cmd.Op != "resume") { peer.Error("请先加入房间"); return; }
            if (!RoomProtocol.Digits(cmd.Code, 6, 6) || !rooms.TryGetValue(cmd.Code, out var target))
                { peer.Error("房间不存在或已关闭"); return; }
            // Only a verified room-specific invitation grants public mid-hand access.
            // PIN applicants keep the existing private waiting room.
            string problem;
            if (cmd.Op == "resume") problem = target.Resume(peer, cmd.Token, now);
            else if (target.Persistent) problem = "请从入座即玩选择牌桌";
            else if (!string.IsNullOrEmpty(cmd.InviteKey))
                problem = target.AcceptsInvitation(cmd.InviteKey) ? target.Add(peer, cmd.Nick, now, invited:true) :
                    "邀请链接已失效，请获取新链接";
            else problem = !RoomProtocol.ValidPin(cmd.Pin) ? "口令必须是 4 位数字" :
                !target.Matches(cmd.Pin) ? "房间口令错误" : target.Add(peer, cmd.Nick, now);
            if (problem != null) peer.Error(problem);
        }
    }

    // Empty permanent tables must not prevent maintenance indefinitely. Their
    // first occupied seat is published before StartQuick reads the board epoch.
    bool Publish(bool reserve = false, bool addRoom = false) => profits.Shared?.Publish(
        rooms.Values.Count(r => r.Occupied) + (addRoom ? 1 : 0), webHosts.Count, webHosts.Count == 1 ? webHosts.Values.First() : "",
        manual.Count, manual.Count == 1 ? manual.Values.First().Claim : "", reserve) ?? profits.Ready;

    // Each running desktop client can hold the same service open without occupying a seat.
    public bool BeginSharing(Peer peer, string correlation)
    {
        lock (gate)
        {
            // An opaque ID associates our own share with an authenticated pipe
            // caller. The ID by itself never grants management permission.
            if (maintenance || shuttingDown || !webHosts.TryAdd(peer,
                Guid.TryParseExact(correlation, "N", out _) ? correlation : null)) return false;
            if (!Publish(reserve:true)) { webHosts.Remove(peer); return false; }
            generation++;
            return true;
        }
    }

    public void Disconnected(Peer peer)
    {
        lock (gate)
        {
            departing.Remove(peer);
            if (webHosts.Remove(peer)) { Publish(); generation++; }
            Remove(peer, false, Environment.TickCount64);
        }
    }

    void Remove(Peer peer, bool leave, long now)
    {
        peer.PendingRoom?.Withdraw(peer, now);
        var room = peer.Room;
        if (room == null) return;
        room.Detach(peer, leave, now);
        if (room.Empty && rooms.Remove(room.Code)) { Publish(); generation++; LogEvent("房间","好友房 #"+room.Code+" 已解散"); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(50));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            bool protect = false, stop;
            lock (gate)
            {
                long now = Environment.TickCount64;
                // No hand may settle between reserving a stop and checking the durable outbox.
                if (!maintenance && !shuttingDown)
                {
                    profits.RetryIfDue(now);
                    foreach (var room in rooms.Values.ToArray())
                    {
                        room.Tick(now);
                        if (room.Empty && rooms.Remove(room.Code)) { Publish(); generation++; LogEvent("房间","好友房 #"+room.Code+" 已释放"); }
                    }
                }
                foreach (var pair in attempts.Where(k => k.Value.Until <= now).ToArray()) attempts.Remove(pair.Key);

                // A departing host transfers the table. Even an offline seat retains its
                // reconnect window, so only a truly empty embedded service may shut down.
                if (embedded && (rooms.Count > 0 || webHosts.Count > 0 || manual.Count > 0 || maintenance))
                    idleUntil = now + IdleMs;
                if (embedded && !shuttingDown && !maintenance && now >= idleUntil)
                    maintenance = protect = true;
                stop = shuttingDown && ((webHosts.Count == 0 && departing.Count == 0) || now >= stopDeadline);
            }
            if (protect) FinishIdle();
            if (stop) { lifetime.StopApplication(); return; }
        }
    }
}
