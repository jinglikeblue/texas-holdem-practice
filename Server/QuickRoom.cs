using System.Security.Cryptography;
using Holdem;

namespace Holdem.Server;

// Quick tables use the same deck, action checks, private frames and payout clock
// as friend rooms. Only admission, lifetime and accounting differ.
internal sealed partial class Room
{
    SavedTable quick;
    readonly QuickStore tableStore;
    public bool Persistent => quick != null;
    public long TableStamp { get; private set; } = 1;
    int lastButton, lastBig, oldestEntryRevision;
    int OnlineWatchers => observers.Count(p => p.Link != null);
    long retrySave;
    long retryRanking;
    const string StorageNotice = "房间积分待保存，暂停入座和下一手发牌";

    public Room(SavedTable data, QuickStore store, RoomProfitStore profits, Action changed)
        : this(data.Code, data.Capacity, null, profits, changed)
    {
        tableStore = store;
        quick = data;
        oldestEntryRevision = data.Revision;
        number = data.Hand;
        lastVisit = data.LastVisit;
        ledger.Restore(data.Rows);
    }

    public QuickTable QuickListing(bool seats = false)
    {
        var table = quick.Details();
        table.Count = people.Count;
        table.Watchers = OnlineWatchers;
        table.Playing = hand != null && !betweenHands;
        table.Hand = number;
        table.Stamp = TableStamp;
        if (quick.Next != null) table.Pending = quick.Next.Name + " · " + quick.Next.Capacity + " 人 · " +
            quick.Next.Blinds + " · 带入 " + quick.Next.Bounds + " · " + quick.Next.AwayLabel;
        if (seats)
        {
            table.Seats = new int[capacity];
            foreach (var m in people) table.Seats[m.Id - 1] = (m.Id - 1) * RoomProtocol.MaxSeats / capacity + 1;
        }
        return table;
    }

    public long ReportStamp => ((long)revision << 32) + TableStamp;
    public RoomBuyIn[] QuickRows() => ledger.Snapshot();

    // Only include participants in this page. Pure watchers have no ledger row.
    public RoomMember[] QuickParticipants(RoomBuyIn[] page)
    {
        var ids = page.Select(e => e.Owner).ToHashSet();
        return Everyone.Where(m => ids.Contains(m.Owner)).Select(Describe).ToArray();
    }

    void PersistQuick()
    {
        quick.LastVisit = lastVisit;
        quick.Hand = number;
        quick.Rows = ledger.Snapshot();
        TableStamp++;
        try
        {
            tableStore.Write(quick);
            retrySave = 0;
            if (notice == StorageNotice) notice = "";
        }
        catch (Exception e) when (QuickStore.StorageError(e))
        {
            // Keep the complete in-memory settlement and retry the exact same
            // rows. No new buy-ins until this snapshot has been flushed.
            if (retrySave == 0) Console.Error.WriteLine(StorageNotice + " " + e.Message);
            retrySave = Environment.TickCount64 + 2000;
            notice = StorageNotice;
        }
    }

    public bool QuickSavePending => retrySave != 0;

    void RegisterOwner(Player p)
    {
        if (!quick.Owners.TryGetValue(p.GuestId, out p.Owner))
        {
            // First actual deal is the only point at which a new player exists
            // in the room report. Each subsequent stack has its own Visit.
            p.Owner = quick.Owners.Count + 1;
            quick.Owners.Add(p.GuestId, p.Owner);
        }
    }

    public string QuickJoin(Peer peer, RoomCommand cmd, string guestId, long now)
    {
        CheckQuickClocks(now);
        if (guestId == null) return "访客身份已过期，请刷新牌桌列表";
        string name = cmd.Nick?.Trim();
        if (RoomProtocol.NameError(name) is string error) return error;
        if (Everyone.Any(m => m.GuestId == guestId))
            return "你已在本桌，请返回原窗口或重连";
        var p = new Player { Visit = ++lastVisit, GuestId = guestId, Name = name, Watching = true, Stack = 0 };
        if (quick.Owners.TryGetValue(guestId, out p.Owner)) p.ScoreAccess = true;
        // A direct buy-in publishes one definitive roster. Do not show a
        // temporary spectator or send two welcome tokens for the same socket.
        if (cmd.Op == "quickSit") QuickSit(p, cmd, now, peer);
        else WatchQuick(p, peer, now);
        return null;
    }

    void WatchQuick(Player p, Peer peer, long now)
    {
        observers.Add(p);
        rosterVersion++;
        Attach(p, peer, now);
    }

    void QuickSit(Player p, RoomCommand cmd, long now, Peer entry = null)
    {
        void Fail(string reason)
        {
            // A guest who loses the final vacancy still joins as a spectator.
            // No seat, blind or placeholder buy-in is issued on failure.
            if (entry != null) WatchQuick(p, entry, now);
            p.Link?.Send(new RoomMessage {
                Type = "seat-error", Message = reason, RequestId = cmd.Id, Table = QuickListing()
            });
        }
        if (entry == null && (!p.Watching || !observers.Contains(p) || p.Link == null))
            { Fail("已在座位上"); return; }
        if (string.IsNullOrEmpty(cmd.Id) || cmd.Id.Length > 64 || p.Requests.Contains(cmd.Id))
            { Fail("本次入座已处理"); return; }
        RememberRequest(p, cmd.Id);
        if (QuickSavePending) { Fail(StorageNotice); return; }
        // A timer-only change cannot invalidate a buy-in already confirmed by
        // the visitor. A stale price, room change or unrecognised revision can.
        if (cmd.Code != Code || cmd.SmallBlind != quick.SmallBlind ||
            cmd.TableRevision < oldestEntryRevision || cmd.TableRevision > quick.Revision)
            { Fail("牌桌参数已更新，请按新范围重新确认带入"); return; }
        if (people.Count >= capacity) { Fail("最后一席已被占用，可继续观战"); return; }
        if (!QuickListing().Accepts(cmd.BuyIn)) { Fail("请输入本桌带入范围内的整数筹码"); return; }
        // Long-running tables can accumulate winnings far above the initial
        // buy-in cap. Check the conserved total before using 32-bit hand maths.
        long total = people.Sum(m => (long)m.Stack);
        if (hand != null && !hand.Settled) total += publicFrame.Pot;
        if (total + cmd.BuyIn > int.MaxValue) { Fail("牌桌筹码总量已达上限"); return; }

        int mask = 0;
        foreach (var occupant in people) mask |= 1 << (occupant.Id - 1);
        var seated = new Player {
            Id = RoomProtocol.AvailableSeat(mask, capacity), Visit = ++lastVisit, Name = p.Name,
            GuestId = p.GuestId, Owner = p.Owner, ScoreAccess = p.ScoreAccess,
            Stack = cmd.BuyIn, Reserved = true
        };
        // Preserve the session's request history across bust/rebuy cycles.
        foreach (string id in p.Requests) RememberRequest(seated, id);
        var link = entry ?? p.Link;
        p.Link = null;
        p.Left = true;
        p.Secret = null;
        observers.Remove(p);
        people.Add(seated);
        rosterVersion++;
        Attach(seated, link, now);
    }

    // Eligibility is evaluated again at the instant of dealing. Offline seats
    // are held for 30s but pay no new blinds while disconnected.
    bool StartQuick(long now)
    {
        if (hand != null || QuickSavePending || quick.Closed || quick.Next != null) return false;
        var ready = people.Where(m => m.Link != null && m.Stack > 0).OrderBy(m => m.Id).ToArray();
        if (ready.Length < 2 || ready.All(m => m.Away)) return false;
        // Never start a ranked hand without its durable generation. A failed
        // read retries without spinning in the 50ms game loop.
        if (now < retryRanking) return false;
        boardEpoch = profits.BeginDeal();
        if (boardEpoch == 0)
        {
            retryRanking = now + 2500;
            string problem = profits.Error ?? "入座即玩盈利榜待核查，暂缓发牌";
            if (notice != problem)
            {
                notice = problem;
                Broadcast(now);
            }
            return false;
        }
        retryRanking = 0;
        order = ready;
        int anchor = ready.Length == 2 ? lastBig : lastButton;
        int next = anchor == 0 ? RandomNumberGenerator.GetInt32(ready.Length) :
            Math.Max(0, Array.FindIndex(ready, m => m.Id > anchor));
        Deal((next + (ready.Length == 2 ? 1 : 0)) % ready.Length, now, number == 0);
        return true;
    }

    void ReleaseQuick(Player p, long now, bool intentional, bool toObserver = false)
    {
        // An explicit exit forfeits even an all-in hand. Losing the connection
        // does not forfeit an all-in player's showdown or delayed refund.
        int i = Array.IndexOf(order, p);
        bool pending = hand != null && !hand.Settled && i >= 0;
        bool fold = pending && !publicFrame.Seats[i].Folded &&
            (intentional || publicFrame.Seats[i].Chips > 0) && hand.FoldForExit(i);
        p.ExitReason = toObserver ? BuyInStatus.AwayExpired : !intentional ? BuyInStatus.TimedOut :
            fold ? BuyInStatus.FoldExit : BuyInStatus.Left;
        if (toObserver)
        {
            // Preserve the connection and existing resume deadline, but leave
            // private frames and unsettled contributions on the old visit.
            var viewer = new Player {
                Visit = ++lastVisit, Name = p.Name, GuestId = p.GuestId, Owner = p.Owner,
                ScoreAccess = p.ScoreAccess, Stack = 0, Watching = true, AwayExpired = true,
                Secret = p.Secret, Deadline = p.Deadline, Link = p.Link
            };
            foreach (string id in p.Requests) RememberRequest(viewer, id);
            if (viewer.Link != null) viewer.Link.Player = viewer;
            p.Link = null;
            observers.Add(viewer);
        }
        p.Left = true;
        p.Secret = null;
        people.Remove(p);
        observers.Remove(p);
        if (hand == null) allAway = people.Count > 0 && people.All(m => m.Away || m.Link == null);
        rosterVersion++;
        TableStamp++;
        presenceChanged();
        if (pending) ledger.Depart(p);
        else ledger.Finish(p, p.ExitReason);
        if (fold) Record(now, 0);
        if (p.Owner != 0 && !p.Reserved && !p.Watching) PersistQuick();
        if (!fold) Broadcast(now);
    }

    // Re-evaluate on the server tick AND before accepting a command. Connection
    // loss never extends the turn, and five minutes exactly is still in time.
    void CheckQuickClocks(long now)
    {
        foreach (var member in Everyone.Where(p => p.Link == null && p.Deadline <= now ||
            p.Away && now - p.AwaySince > QuickTable.AwaySeatMs).ToArray())
        {
            bool observe = member.Away && (member.Link != null || member.Deadline > now);
            ReleaseQuick(member, now, intentional:false, toObserver:observe);
        }
        var actor = Current;
        if (!quick.AutoAway || actor == null || actor.Away || actor.Left ||
            now - canAct < quick.AwaySeconds * 1000L) return;
        EnterAway(actor, now);
        AutoFold(now, timedOut:true);
    }

    bool QuickTick(long now)
    {
        CheckQuickClocks(now);
        if (QuickSavePending && now >= retrySave)
        {
            PersistQuick();
            if (!QuickSavePending) Broadcast(now);
        }
        if (hand != null) return true;
        if (!QuickSavePending && quick.Next != null)
        {
            ApplyQuick(quick.Next);
            Broadcast(now);
        }
        if (people.Count >= 2 && people.Any(p => !p.Away && p.Link != null) && people.Count(p => p.Link != null) >= 2) StartQuick(now);
        return false;
    }

    void FinishQuick(long now)
    {
        if (!betweenHands)
        {
            lastButton = order[publicFrame.Button].Id;
            lastBig = order[publicFrame.Big].Id;
            FinishHand(now);
            TableStamp++;
            foreach (var p in order) p.Frames.Clear();
            // Keep the settled frame until all observers have finished the
            // normal result hold. Changes are applied exactly once at the boundary.
            if (quick.Next != null && !QuickSavePending) ApplyQuick(quick.Next);
        }
        hand = null;
        publicFrame = null;
        order = [];
        if (!Occupied) presenceChanged();
        betweenHands = false;
        allAway = people.Count > 0 && people.All(m => m.Away || m.Link == null);
        if (!StartQuick(now)) Broadcast(now);
    }

    public string ChangeQuick(QuickTable settings, long now)
    {
        if (people.Count > settings.Capacity) return "已有 " + people.Count + " 人占座，无法缩桌";
        if (QuickSavePending) return StorageNotice;
        if (hand != null)
        {
            if (!SaveSettings(settings, defer:true)) return StorageNotice;
            notice = "本手后调整为 " + settings.Name + " · 盲注 " + settings.Blinds + " · 带入 " + settings.Bounds + " · " + settings.AwayLabel;
        }
        else ApplyQuick(settings);
        foreach (var p in Everyone) p.Link?.Send(new RoomMessage { Type = "notice", Message = notice });
        Broadcast(now);
        return QuickSavePending ? StorageNotice : null;
    }

    bool SaveSettings(QuickTable settings,bool defer=false)
    {
        var candidate=quick.Copy();
        candidate.Revision++;
        candidate.Next=defer?settings:null;
        if (!defer && settings!=null) candidate.Configure(settings);
        candidate.LastVisit=lastVisit;
        candidate.Hand=number;
        candidate.Rows=ledger.Snapshot();
        try { tableStore.Write(candidate); }
        catch(Exception e) when (QuickStore.StorageError(e))
        {
            retrySave=Environment.TickCount64+2000;
            notice=StorageNotice;
            return false;
        }
        if (settings == null || settings.Name != quick.Name || settings.Capacity != quick.Capacity ||
            quick.Details().EntryChanged(settings)) oldestEntryRevision = candidate.Revision;
        quick=candidate;
        TableStamp++;
        return true;
    }

    void ApplyQuick(QuickTable settings)
    {
        if (people.Count > settings.Capacity)
        {
            if (SaveSettings(null)) notice = "占座人数已变化，已取消本次调整";
            return;
        }
        bool reconfirm = quick.Details().EntryChanged(settings);
        if (!SaveSettings(settings)) return;
        if (reconfirm)
        {
            foreach (var p in people.Where(m => m.Reserved).ToArray())
            {
                people.Remove(p);
                observers.Add(p);
                p.Id = p.Stack = 0;
                p.Reserved = false;
                p.Watching = true;
                p.Link?.Send(new RoomMessage { Type = "notice", Message = "盲注或带入范围已变更，请重新确认带入筹码" });
            }
        }
        if (settings.Capacity < capacity)
        {
            int id = 0;
            foreach (var p in people.OrderBy(m => m.Id).ToArray()) p.Id = ++id;
        }
        capacity = settings.Capacity;
        rosterVersion++;
        presenceChanged();
        notice = "牌桌已调整 · " + capacity + " 人桌 · 盲注 " + settings.Blinds;
    }

    // Persist cancellation as a single snapshot before dismissing anybody.
    // Already settled hands are retained, including a result still on screen.
    public void CloseQuick(bool archive, HashSet<Peer> departing)
    {
        var rows = ledger.Snapshot();
        long refund = rows.Sum(e => (long)e.Pending);
        long cash = rows.Sum(e => (long)e.Balance + e.Pending);
        foreach (ref var row in rows.AsSpan())
        {
            if (row.ClosedAt != 0 && row.Status != BuyInStatus.Departing) continue;
            row.CashOut += row.Balance + row.Pending;
            row.Balance = row.Pending = 0;
            if (row.ClosedAt == 0) row.ClosedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            row.Status = archive ? BuyInStatus.AdminClosed : BuyInStatus.Restarted;
        }
        var prior = quick.Rows;
        var next = quick.Next;
        quick.Rows = rows;
        quick.Closed = archive;
        if (archive)
        {
            quick.Next = null;
            quick.ClosedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            quick.Refund = refund;
            quick.PaidOut = cash;
            quick.Cleared = people.Count + observers.Count;
        }
        try { tableStore.Write(quick); }
        catch
        {
            quick.Closed = false;
            quick.ClosedAt = quick.Refund = quick.PaidOut = 0;
            quick.Cleared = 0;
            quick.Next = next;
            quick.Rows = prior;
            throw;
        }
        CloseForShutdown(departing, archive ? "房间已关闭，未结算投入退回，积分已归档" : null);
    }
}
