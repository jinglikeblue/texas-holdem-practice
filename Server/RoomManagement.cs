using Holdem;

namespace Holdem.Server;

// All operations run under the RoomHub lock. A visit, not a seat or nickname,
// identifies a member throughout the grace period and a subsequent observation.
internal sealed partial class Room
{
    readonly List<Player> observers = new();
    IEnumerable<Player> Everyone => people.Concat(observers);

    // Count the people attached to this room, including connected spectators,
    // reserved seats and away players. A PIN request outside the room has no seat.
    public void CountPresence(LocalStatus status)
    {
        foreach (var p in Everyone)
        {
            if (p.Link == null) status.Offline++;
            else status.Online++;
        }
    }

    // End the whole room at once. Calling Detach/Retire for each member could
    // fold a live hand and record an artificial winner during an admin stop.
    public void CloseForShutdown(HashSet<Peer> departing, string tableReason = null)
    {
        string reason = tableReason ?? "服务器已关闭，房间已解散。未结算的牌局不计入排行榜。";
        foreach (var member in Everyone)
        {
            var peer = member.Link;
            if (peer == null) continue;
            departing?.Add(peer);
            peer.Send(new RoomMessage { Type = "removed", Code = Code, Message = reason });
            peer.Room = null;
            peer.Player = null;
            member.Link = null;
        }
        foreach (var request in waitingForHost)
        {
            // An applicant who was already watching received the room notification above.
            var peer = request.Peer;
            if (peer.PendingRoom != this) continue;
            departing?.Add(peer);
            peer.PendingRoom = null;
            peer.Send(new RoomMessage { Type = "denied", Code = Code, Message = reason });
        }
        waitingForHost.Clear();
    }
    int rosterVersion, turnId;
    bool betweenHands, allAway;
    TableView publicFrame;
    long elapsedMs, startedAt, paidAt;

    long ActiveMs(long now) => elapsedMs + (hand == null || betweenHands ? 0 :
        Math.Max(0, (paidAt == 0 ? now : Math.Min(now, paidAt)) - startedAt));

    int RunningMs(long now) => hand == null || betweenHands ? 0 :
        paidAt == 0 ? -1 : (int)Math.Clamp(paidAt - now, 0, int.MaxValue);

    Player Current => hand != null && hand.Actor >= 0 ? order[hand.Actor] : null;
    bool MayStart(Player p) => hand == null && p == host && p.Link != null &&
        people.Count(m => m.Link != null) >= RoomProtocol.MinSeats;

    // Dropped hosts retain their stack but never take authority back on reconnect.
    void ElectHost()
    {
        if (Persistent || (host != null && !host.Left && !host.Public && host.Link != null)) return;
        var replacement = people.Where(m => m.Link != null && !m.Public)
            .OrderBy(m => m.KickPending).ThenBy(m => m.Away).ThenBy(m => m.Visit).FirstOrDefault();
        if (host == replacement) return;
        host = replacement;
        rosterVersion++;
    }

    void Dismiss(Player p, string message, string type = "removed")
    {
        var link = p.Link;
        if (link != null)
        {
            waitingForHost.RemoveAll(r => r.Peer == link);
            link.Send(new RoomMessage { Type = type, Code = Code, Message = message });
            link.Room = null;
            link.Player = null;
            p.Link = null;
        }
        Retire(p);
    }

    // Both unseated and reserved spectators leave with the last real player.
    void CloseObservers()
    {
        FinishPending("房间已关闭");
        foreach (var watcher in Everyone.Where(m => m.Public).ToArray())
            Dismiss(watcher, "所有参赛玩家已离开，观战结束");
    }

    string Manage(Player sender, RoomCommand cmd, long now)
    {
        if (sender.Public) return "观战者不能进行此操作";
        if (string.IsNullOrEmpty(cmd.Id) || cmd.Id.Length > 64) return "请求编号无效";
        if (sender.Requests.Contains(cmd.Id)) return "此操作已处理";
        bool self = cmd.Op == "away";
        if (!self && host != sender) return "只有房主可以管理其他玩家";
        var target = self ? sender : Everyone.FirstOrDefault(m => m.Visit == cmd.TargetVisit);
        if (target == null || (!self && target == sender) || (self && cmd.TargetVisit != sender.Visit))
            return "成员已变化，请重新选择";
        // Returning belongs to this visit, including the 5-second hold and hands
        // skipped while disconnected. Never undo a fold or advance a live payout.
        if (self && !cmd.Away)
        {
            if ((!Persistent && hand == null) || !sender.Away || sender.Left) return "暂离状态已更新";
            if (cmd.Hand < sender.AwayStartedHand || cmd.Hand > number ||
                cmd.AwaySequence != 0 && cmd.AwaySequence != sender.AwaySequence)
                return "暂离状态已变化，请重新确认";
            RememberRequest(sender, cmd.Id);
            sender.Away = false;
            sender.AwaySince = 0;
            if (Persistent && hand == null)
            {
                allAway = false;
                if (!StartQuick(now)) Broadcast(now);
                return null;
            }
            int before = number;
            if (betweenHands) Continue(now);
            if (hand != null && before == number) Broadcast(now);
            return null;
        }
        if (cmd.Hand != number) return "手次已变化，请重新确认";
        if (cmd.Op == "kick")
        {
            if (cmd.RosterVersion != rosterVersion || target.KickPending) return "名单已变化，请重新选择";
            RememberRequest(sender, cmd.Id);
            if (hand != null && !betweenHands && !target.Watching && order.Contains(target))
            {
                // A host must not be able to take a player's pot by removing them.
                target.KickPending = true;
                target.Link?.Send(new RoomMessage { Type = "notice", Message = "本手结算后你将被移出房间" });
                sender.Link?.Send(new RoomMessage { Type = "notice", Message = target.Name + " 将在本手结算后离开" });
                rosterVersion++;
            }
            else Dismiss(target, "你已被房主移出房间");
            Broadcast(now);
            return null;
        }
        if (hand == null || !order.Contains(target) || target.Watching || target.Out || (hand.Settled && !betweenHands))
            return "当前不能设置暂离";
        bool force = cmd.Op == "forceAway";
        if (force && (target != Current || cmd.TurnId != turnId || !RoomProtocol.ForceAllowed(now - canAct)))
            return "本次行动未超过 1 分钟，或行动已经变化";
        if (target.Away) return "暂离状态已更新";
        RememberRequest(sender, cmd.Id);
        EnterAway(target, now);
        if (force)
            foreach (var p in Everyone)
                p.Link?.Send(new RoomMessage { Type = "notice", Message = target.Name + " 已由房主设为暂离，本手已弃牌" });
        if (target == Current && AutoFold(now)) return null;
        if (betweenHands) Continue(now);
        if (cmd.Hand == number) Broadcast(now);
        return null;
    }

    static void RememberRequest(Player player, string id)
    {
        if (player.Requests.Count == 64) player.Requests.Dequeue();
        player.Requests.Enqueue(id);
    }

    // One uninterrupted absence spans hands, holds, all-away idle time and
    // reconnects. Only a fresh transition starts a new five-minute clock.
    void EnterAway(Player target, long now)
    {
        target.Away = true;
        target.AwayStartedHand = number;
        target.AwaySince = now;
        target.AwaySequence++;
    }

    bool AutoFold(long now, bool timedOut = false)
    {
        if (now < canAct || Current?.Away != true || !hand.FoldForAway(hand.Actor, timedOut)) return false;
        Record(now, (int)Math.Clamp(now - canAct, 0, int.MaxValue), timedOut);
        return true;
    }

    // Release a busted seat only after every pot and refund has been credited
    // and the original player's result display has completed.
    void FinishHand(long now)
    {
        elapsedMs = ActiveMs(now);
        betweenHands = true;
        rosterVersion++;
        foreach (var member in order)
        {
            if (member.Left) continue;
            if (member.KickPending) Dismiss(member, "你已被房主移出房间");
            else if (member.Out)
            {
                people.Remove(member);
                member.Watching = true;
                member.Away = false;
                member.Frames.Clear();
                member.Actions.Clear();
                observers.Add(member);
            }
        }
        ElectHost();
        if (Empty) CloseObservers();
    }

    RoomMember Describe(Player m) => new() {
        Id = m.Watching ? 0 : m.Id, Visit = m.Visit, Owner = m.Owner, Nick = m.Name, Stack = m.Stack,
        Connected = m.Link != null, Seated = !m.Watching && hand != null && order.Contains(m),
        Waiting = !m.Watching && (m.Reserved || (hand != null && !order.Contains(m))),
        Out = m.Out, Left = m.Left, Spectating = m.Watching, Away = m.Away, KickPending = m.KickPending
    };
}
