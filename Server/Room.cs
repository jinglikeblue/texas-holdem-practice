using Holdem;
using System.Security.Cryptography;

namespace Holdem.Server;

// All room operations run under the hub's gate. No blocking network calls occur here.
internal sealed class Player
{
    public int Id, Stack = Hand.BuyIn;
    public string Name, Secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public Peer Link;
    public long Deadline;
    public bool Ready, Left, Out;
    public readonly List<TableView> Frames = new();
    public readonly HashSet<string> Actions = new();
}

internal sealed class Room
{
    public readonly string Code;
    readonly int capacity;
    readonly string pin;
    readonly List<Player> people = new();
    // Waiting sockets have no seat or private room data until the host approves them.
    sealed record Admission(string Id, string Nick, Peer Peer, long Until);
    readonly List<Admission> waitingForHost = new();
    Player host;
    Player[] order = Array.Empty<Player>();
    Hand hand;
    int number, revision;
    string handKey;
    long changed, canAct, nextStep;
    string notice = "";
    public bool Empty => people.Count == 0;
    public bool Matches(string entered) => pin == (entered ?? "");

    // Discovery never serializes a room, a member list or any part of a hand.
    public RoomListing Listing() => new() {
        Code = Code, HostName = host.Name, Count = people.Count, Capacity = capacity, Playing = hand != null
    };

    public Room(string code, int seats, string password)
    {
        Code = code;
        capacity = seats;
        pin = password ?? "";
    }

    public string Add(Peer peer, string nick, long now, bool autoNick)
    {
        if (people.Count >= capacity) return "房间已满";
        if (string.IsNullOrEmpty(nick) || (autoNick && Taken(nick)))
        {
            var available = TableView.NamePool.Where(n => !Taken(n)).ToArray();
            nick = available[RandomNumberGenerator.GetInt32(available.Length)];
        }
        if (!RoomProtocol.ValidName(nick)) return "昵称请用 1～5 个汉字或英文字母";
        if (Taken(nick)) return "昵称已被使用";
        // The hub already verified the PIN. Only an ongoing game needs moderation,
        // including the result hold between two hands.
        if (hand == null) Seat(peer, nick, now);
        else
        {
            if (waitingForHost.Count >= 16) return "申请过多，请稍后再试";
            waitingForHost.Add(new Admission(Guid.NewGuid().ToString("N"), nick, peer, now + RoomProtocol.RequestMs));
            peer.PendingRoom = this;
            peer.Send(new RoomMessage { Type = "pending", Code = Code });
            Broadcast(now, hostOnly:true);
        }
        return null;
    }

    void Seat(Peer peer, string nick, long now)
    {
        int id = Enumerable.Range(1, capacity).First(i => people.All(m => m.Id != i));
        var p = new Player { Id = id, Name = nick, Ready = true };
        people.Add(p);
        host ??= p;
        if (people.Count == capacity) FinishPending("房间已满");
        Attach(p, peer, now);
    }

    bool Taken(string name) => people.Any(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) ||
        waitingForHost.Any(r => string.Equals(r.Nick, name, StringComparison.OrdinalIgnoreCase));

    void FinishPending(string error)
    {
        foreach (var r in waitingForHost)
        {
            r.Peer.PendingRoom = null;
            r.Peer.Error(error);
        }
        waitingForHost.Clear();
    }

    public void Withdraw(Peer peer, long now)
    {
        peer.PendingRoom = null;
        if (waitingForHost.RemoveAll(r => r.Peer == peer) > 0) Broadcast(now, hostOnly:true);
    }

    string Decide(Player p, RoomCommand cmd, long now)
    {
        if (p != host) return "只有房主可以处理申请";
        var r = waitingForHost.FirstOrDefault();
        if (r == null || r.Id != cmd.Id) return "该申请已失效";
        CompleteAdmission(r, cmd.Op == "approve", now);
        return null;
    }

    void CompleteAdmission(Admission r, bool approve, long now)
    {
        waitingForHost.RemoveAt(0);
        r.Peer.PendingRoom = null;
        if (approve && r.Until > now && people.Count < capacity)
            Seat(r.Peer, r.Nick, now);
        else
        {
            r.Peer.Error(r.Until <= now ? "申请超时，请重新申请" :
                !approve ? "房主拒绝了本次申请" : "房间已满");
            Broadcast(now, hostOnly:true);
        }
    }

    public string Resume(Peer peer, string token, long now)
    {
        var p = people.FirstOrDefault(m => !m.Left && m.Secret == token);
        if (p == null || (p.Link == null && p.Deadline <= now)) return "座位保留时间已过，请重新加入";
        if (p.Link != null)
        {
            // A refreshed browser tab may arrive before the old connection's close frame.
            p.Link.Room = null;
            p.Link.Player = null;
            p.Link.Abort();
        }
        // A replaced tab cannot use its old session key to evict the rejoined player.
        p.Secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Attach(p, peer, now);
        return null;
    }

    void Attach(Player p, Peer peer, long now)
    {
        peer.Player = p;
        peer.Room = this;
        p.Link = peer;
        p.Deadline = 0;
        peer.Welcome(Code, p.Secret, pin);
        Broadcast(now, p);
    }

    public void Detach(Peer peer, bool leave, long now)
    {
        var p = peer.Player;
        if (p == null || p.Link != peer) return;
        p.Link = null;
        p.Deadline = now + RoomProtocol.ReconnectMs;
        peer.Room = null;
        peer.Player = null;
        if (leave)
        {
            Retire(p);
            // The active hand keeps its old seat objects. A replacement can reserve that
            // physical seat immediately, but cannot see or participate in this hand.
            int index = Array.IndexOf(order, p);
            if (!Empty && index >= 0 && hand.FoldForExit(index))
            {
                Record(now, 0);
                return;
            }
        }
        if (!Empty) Broadcast(now);
    }

    // A dropped connection is distinct from explicit leave. Only the latter folds immediately.
    void Retire(Player p)
    {
        p.Left = true;
        p.Ready = false;
        p.Secret = null;
        people.Remove(p);
        if (host == p) host = people.FirstOrDefault(m => !m.Left && m.Link != null)
                             ?? people.FirstOrDefault(m => !m.Left);
        if (Empty) FinishPending("房间已关闭");
    }

    public string Execute(Player p, RoomCommand cmd, long now)
    {
        switch (cmd.Op)
        {
            case "approve":
            case "reject":
                return Decide(p, cmd, now);
            case "ready":
                if (order.Contains(p) || p.Out) return "请等待本桌结束";
                p.Ready = cmd.Ready;
                Broadcast(now);
                return null;
            case "start":
                if (p != host) return "只有房主可以发牌";
                if (hand != null) return "牌局已经开始";
                if (people.Count < 2 || people.Any(m => !m.Ready || m.Link == null))
                    return "至少两人入座，且需要全部准备";
                foreach (var member in people)
                {
                    member.Stack = Hand.BuyIn;
                    member.Out = false;
                }
                order = people.ToArray();
                Deal(RandomNumberGenerator.GetInt32(order.Length), now);
                return null;
            case "act":
                if (hand == null || hand.Settled || cmd.Hand != number || cmd.Revision != revision)
                    return "牌局已更新，请按最新牌面行动";
                if (hand.Actor < 0 || order[hand.Actor] != p) return "请等待轮到你";
                if (string.IsNullOrEmpty(cmd.Id) || cmd.Id.Length > 64 || p.Actions.Contains(cmd.Id))
                    return "操作编号无效或重复";
                if (now < canAct) return "请等待桌面动画结束";
                if (cmd.Action < (int)Move.Fold || cmd.Action > (int)Move.Raise ||
                    !hand.Act(hand.Actor, new Decision((Move)cmd.Action, cmd.Target))) return "该行动或金额无效";
                p.Actions.Add(cmd.Id);
                Record(now, (int)Math.Min(int.MaxValue, now - canAct));
                return null;
            default: return "未识别的房间操作";
        }
    }

    void Deal(int button, long now)
    {
        var cards = Enumerable.Range(0, 52).ToArray();
        for (int i = cards.Length - 1; i > 0; --i)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
        number++;
        handKey = Guid.NewGuid().ToString("N");
        notice = "";
        hand = new Hand(order.Select(m => m.Stack).ToArray(), button, cards,
            order.Select(m => m.Name).ToArray(), order.Select(m => m.Id - 1).ToArray());
        foreach (var p in order)
        {
            p.Ready = false;
            p.Frames.Clear();
            p.Actions.Clear();
        }
        Record(now, 0);
    }

    void Record(long now, int ms)
    {
        revision++;
        changed = now;
        for (int i = 0; i < order.Length; i++)
        {
            var view = hand.RelativeViewFor(i);
            view.ActionMs = ms;
            order[i].Frames.Add(view);
            order[i].Stack = view.Seats[0].Chips;
        }
        var history = order[0].Frames;
        var state = history[^1];
        var cue = HandCue.From(history.Count == 1 ? null : history[^2], state);
        // Use the same presentation beats on all clients. Connected turns have no deadline.
        int duration = history.Count == 1 ? 570 + 45 * order.Length :
            cue.Reveal ? HandCue.RevealMs :
            cue.Deal ? (state.Board.Length == 3 ? 610 : 365) :
            cue.Voice == Announcement.Fold ? 260 :
            cue.Chips == ChipSound.Push ? 310 : cue.Chips == ChipSound.None ? 0 : 235;
        // A fold out of turn must not reset the current player's elapsed time.
        if (history.Count == 1 || state.Actor < 0 || history[^2].Actor != state.Actor)
            canAct = now + duration;
        if (hand.Settled)
        {
            nextStep = now + PayoutTiming.TotalMs(state);
            foreach (var p in order) p.Out = p.Stack <= 0;
        }
        else nextStep = now + Math.Max(duration, cue.Deal ? 0 : 550) + (state.CollectBets ? 450 : 200);
        Broadcast(now);
    }

    public void Tick(long now)
    {
        while (waitingForHost.Count > 0 && waitingForHost[0].Until <= now)
        {
            var peer = waitingForHost[0].Peer;
            Withdraw(peer, now);
            peer.Error("申请超时，请重新申请");
        }
        bool expired = false;
        foreach (var m in people.ToArray())
            if (!m.Left && m.Link == null && now >= m.Deadline) { Retire(m); expired = true; }
        if (Empty) return;
        if (expired) Broadcast(now);
        if (hand == null) return;
        if (hand.Actor >= 0)
        {
            var p = order[hand.Actor];
            if (!p.Left || now < canAct + 80) return;
            var state = p.Frames[^1];
            if (hand.Act(hand.Actor, new Decision(state.CallCost > 0 ? Move.Fold : Move.Check)))
                Record(now, (int)Math.Clamp(now - canAct, 0, int.MaxValue));
            return;
        }
        if (now < nextStep) return;
        if (!hand.Settled)
        {
            if (hand.Advance()) Record(now, 0);
            return;
        }
        Continue(now);
    }

    void Continue(long now)
    {
        // Disconnected seats are never charged blinds for a new hand while reserved.
        if (order.Any(m => !m.Left && !m.Out && m.Link == null)) return;
        var last = order[0].Frames[^1];
        var survivors = order.Where(m => !m.Out && !m.Left).ToList();
        var waiting = people.Where(m => !order.Contains(m) && !m.Left && m.Ready && m.Link != null).ToArray();
        int anchor = survivors.Count + waiting.Length == 2 ? last.Big : last.Button;
        int next = order.Take(anchor + 1).Count(m => !m.Out && !m.Left);
        survivors.AddRange(waiting);
        foreach (var m in people) m.Frames.Clear();
        if (survivors.Count >= 2 && survivors.Any(m => order.Contains(m)))
        {
            order = survivors.ToArray();
            Deal((next + (order.Length == 2 ? 1 : 0)) % order.Length, now);
        }
        else
        {
            notice = survivors.Count == 1 ? survivors[0].Name + " 留在桌上，本桌结束" : "本桌结束";
            order = Array.Empty<Player>();
            hand = null;
            foreach (var m in people) { m.Out = false; m.Ready = false; }
            // These players already submitted the correct PIN during the last hand.
            // Re-evaluate the queue when the room returns to its idle state.
            while (waitingForHost.Count > 0) CompleteAdmission(waitingForHost[0], true, now);
            Broadcast(now);
        }
    }

    void Broadcast(long now, Player catchup = null, bool hostOnly = false)
    {
        var members = people.Select(m => new RoomMember {
            Id = m.Id, Nick = m.Name, Stack = m.Stack, Connected = m.Link != null,
            Ready = m.Ready, Seated = order.Contains(m), Out = m.Out, Left = m.Left
        }).ToArray();
        foreach (var p in people)
        {
            if (p.Link == null || (hostOnly && p != host)) continue;
            bool playing = hand != null && order.Contains(p);
            var state = new RoomMessage {
                Type = "state", Code = Code, Capacity = capacity, Private = pin.Length > 0,
                You = p.Id, Host = host?.Id ?? 0, Members = members, Playing = hand != null, Message = notice,
                Hand = number, Revision = revision, HasHand = playing,
                AgeMs = (int)Math.Min(now - changed, int.MaxValue),
                TurnMs = (int)Math.Clamp(now - canAct, 0, int.MaxValue)
            };
            if (hand != null && p == host && waitingForHost.Count > 0)
            {
                state.RequestId = waitingForHost[0].Id;
                state.Applicant = waitingForHost[0].Nick;
                state.PendingCount = waitingForHost.Count;
            }
            if (playing)
            {
                var view = p.Frames[^1];
                state.HandKey = handKey + "-" + p.Id;
                state.Names = view.Roster;
                state.Slots = view.StartingSeats;
                state.Frame = view;
                if (p == catchup) state.Earlier = p.Frames.Take(p.Frames.Count - 1).ToArray();
            }
            p.Link.Send(state);
        }
    }
}
