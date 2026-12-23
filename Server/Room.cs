using Holdem;
using System.Security.Cryptography;

namespace Holdem.Server;

// All room operations run under the hub's gate. No blocking network calls occur here.
internal sealed class Player
{
    public int Id, Visit, Owner, Stack = Hand.BuyIn;
    public string GuestId;
    public BuyInStatus ExitReason = BuyInStatus.Left;
    public string Name, Secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public Peer Link;
    public long Deadline;
    public bool Away, Left, Out, KickPending, Watching;
    // An approved invitee reserves a seat in people, but keeps receiving
    // public frames until their first deal. An observer never reserves a seat.
    public bool Reserved, ScoreAccess;
    public bool Public => Watching || Reserved;
    public int AwayStartedHand;
    public long AwaySince;
    public int AwaySequence;
    public bool AwayExpired;
    public readonly Queue<string> Requests = new();
    public readonly List<TableView> Frames = new();
    public readonly HashSet<string> Actions = new();
}

internal sealed partial class Room
{
    public readonly string Code;
    int capacity;
    readonly string pin;
    // A new room gets an independent bearer key, even if an old room number is reused.
    readonly byte[] invitation = RandomNumberGenerator.GetBytes(RoomProtocol.InviteBytes);
    readonly List<Player> people = new();
    readonly RoomLedger ledger = new();
    readonly RoomProfitStore profits;
    readonly Action presenceChanged;
    // PIN applicants have no Player. In-room applicants stay on the public channel.
    sealed record Admission(string Id, string Nick, Peer Peer, long Until);
    readonly List<Admission> waitingForHost = new();
    Player host;
    Player[] order = Array.Empty<Player>();
    Hand hand;
    int number, revision, lastVisit;
    string handKey;
    long boardEpoch;
    long changed, canAct, nextStep, reactionSequence;
    // The cooldown belongs to the sender in this room. A persistent-table
    // owner keeps it across a rebuy, but a different player in that seat does not.
    readonly Dictionary<int, long> reactionUntil = new();
    string notice = "";
    string entryBlock;
    // A reserved viewer has never been dealt in. They cannot keep an otherwise
    // empty room alive or inherit its host permissions.
    public bool Empty => !Persistent && !people.Any(m => !m.Public);
    public bool Matches(string entered) => pin == (entered ?? "");
    public bool AcceptsInvitation(string key) => RoomProtocol.ValidInviteKey(key) &&
        CryptographicOperations.FixedTimeEquals(invitation, Convert.FromHexString(key));

    // Discovery never serializes a room, a member list or any part of a hand.
    public RoomListing Listing() => new() {
        Code = Code, HostName = host?.Name ?? people[0].Name, Count = people.Count, Capacity = capacity, Playing = hand != null
    };

    public Room(string code, int seats, string password, RoomProfitStore profits, Action presenceChanged)
    {
        this.profits = profits;
        this.presenceChanged = presenceChanged;
        Code = code;
        capacity = seats;
        pin = password ?? "";
    }

    public string Add(Peer peer, string nick, long now, bool invited = false)
    {
        bool spectate = invited && hand != null;
        if (!spectate && people.Count >= capacity) return "房间已满";
        nick = nick?.Trim();
        if (RoomProtocol.NameError(nick) is string reason) return reason;
        if (Taken(nick)) return "昵称已被使用，请换一个名字";
        // The hub already verified the PIN or invitation. An ongoing game needs moderation,
        // including the result hold between two hands.
        if (hand == null) Seat(peer, nick, now);
        else if (spectate)
        {
            var guest = new Player { Name = nick, Visit = ++lastVisit, Watching = true, Stack = 0 };
            observers.Add(guest);
            rosterVersion++;
            // This is the only automatic application. A vacancy notification
            // or reconnect must never put an observer back into the queue.
            if (people.Count < capacity)
                Enqueue(peer, nick, now);
            Attach(guest, peer, now);
        }
        else
        {
            if (waitingForHost.Count >= 16) return "申请过多，请稍后再试";
            Enqueue(peer, nick, now);
            peer.PendingRoom = this;
            peer.Send(new RoomMessage { Type = "pending", Code = Code });
            Broadcast(now, hostOnly:true);
        }
        return null;
    }

    // A connection owns at most one live application in this room. Retrying must
    // preserve its original id, order and deadline, including across entry paths.
    void Enqueue(Peer peer, string nick, long now)
    {
        if (waitingForHost.Any(r => r.Peer == peer)) return;
        waitingForHost.Add(new Admission(Guid.NewGuid().ToString("N"), nick, peer, now + RoomProtocol.RequestMs));
    }

    bool Applying(Player p) => p.Watching && p.Link != null && waitingForHost.Any(r => r.Peer == p.Link);

    string Apply(Player p, RoomCommand cmd, long now)
    {
        if (!p.Watching || p.Left || p.Link == null || Applying(p)) return "当前不能申请入座";
        if (string.IsNullOrEmpty(cmd.Id) || cmd.Id.Length > 64 || p.Requests.Contains(cmd.Id))
            return "入座申请无效或重复";
        RememberRequest(p, cmd.Id);
        if (people.Count >= capacity || cmd.RosterVersion != rosterVersion) return "座位已变化，请重新查看";
        if (hand == null) Seat(p.Link, p.Name, now);
        else
        {
            Enqueue(p.Link, p.Name, now);
            Broadcast(now);
        }
        return null;
    }

    void Seat(Peer peer, string nick, long now)
    {
        int occupied = 0;
        foreach (var member in people) occupied |= 1 << (member.Id - 1);
        int id = RoomProtocol.AvailableSeat(occupied);
        var former = peer.Player;
        if (former != null)
        {
            observers.Remove(former);
            former.Link = null;
            former.Secret = null;
            former.Left = true;
        }
        // A seat number and a nickname can both be reused. A visit lasts until
        // the player leaves or the reconnect window expires, across table restarts.
        var p = new Player { Id = id, Visit = ++lastVisit, Name = nick,
            Reserved = former != null && hand != null, ScoreAccess = former?.ScoreAccess == true };
        if (former != null && reactionUntil.Remove(former.Visit, out long until) && until > now)
            reactionUntil[p.Visit] = until;
        people.Add(p);
        rosterVersion++;
        if (people.Count == capacity) FinishPending("房间已满");
        Attach(p, peer, now);
    }

    bool Taken(string name) => Everyone.Any(m => m.Name == name) ||
        waitingForHost.Any(r => r.Nick == name);

    // Closing admission also prevents a left-over application from being
    // accepted automatically at a later friend-room hand boundary.
    public void RestrictEntry(string reason)
    {
        if (entryBlock==reason) return;
        entryBlock=reason;
        if (reason!=null) FinishPending(reason);
        if (people.Count>0 || observers.Count>0) Broadcast(Environment.TickCount64);
    }

    void FinishPending(string error)
    {
        foreach (var r in waitingForHost)
        {
            // Losing the last seat cancels only the request, not public access.
            if (r.Peer.Room == this) continue;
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
        var r = waitingForHost.Find(entry => entry.Id == cmd.Id);
        if (r == null) return "该申请已失效";
        CompleteAdmission(r, cmd.Op == "approve", now);
        return now >= r.Until ? "该申请已超时" : null;
    }

    void CompleteAdmission(Admission r, bool approve, long now)
    {
        // The host can choose any row. Tick and table teardown still drain in order.
        if (!waitingForHost.Remove(r)) return;
        r.Peer.PendingRoom = null;
        var guest = r.Peer.Player;
        if (approve && r.Until > now && people.Count < capacity)
            Seat(r.Peer, r.Nick, now);
        else
        {
            string reason = r.Until <= now ? "申请超时，请重新申请" :
                !approve ? "房主拒绝了本次申请" : "房间已满";
            if (guest == null) r.Peer.Error(reason);
            else if (!approve || r.Until <= now) Dismiss(guest, reason, "denied");
            Broadcast(now);
        }
    }

    public string Resume(Peer peer, string token, long now)
    {
        if (Persistent) CheckQuickClocks(now);
        var p = Everyone.FirstOrDefault(m => !m.Left && m.Secret == token);
        if (p == null || (p.Link == null && p.Deadline <= now)) return "座位保留时间已过，请重新加入";
        if (p.Link != null)
        {
            // A refreshed browser tab may arrive before the old connection's close frame.
            waitingForHost.RemoveAll(r => r.Peer == p.Link);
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
        if (Persistent) TableStamp++;
        presenceChanged();
        ElectHost();
        if (Persistent || p.Public) peer.Send(new RoomMessage {
            Type = "welcome", Code = Code, Token = p.Secret,
            // This fragment is a public desk locator, never a resume or guest credential.
            Invite = Persistent ? "/" + RoomProtocol.DeskFragment + Code : null
        });
        else peer.Welcome(Code, p.Secret, pin, Convert.ToHexString(invitation));
        if (!Persistent || !StartQuick(now)) Broadcast(now, p);
    }

    public void Detach(Peer peer, bool leave, long now)
    {
        if (Persistent) CheckQuickClocks(now);
        var p = peer.Player;
        if (p == null || p.Link != peer) return;
        waitingForHost.RemoveAll(r => r.Peer == peer);
        p.Link = null;
        p.Deadline = now + RoomProtocol.ReconnectMs;
        if (Persistent) TableStamp++;
        presenceChanged();
        peer.Room = null;
        peer.Player = null;
        ElectHost();
        if (Persistent)
        {
            if (leave) ReleaseQuick(p, now, intentional:true);
            else Broadcast(now);
            return;
        }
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
        p.Secret = null;
        rosterVersion++;
        people.Remove(p);
        observers.Remove(p);
        presenceChanged();
        // Open contributions remain in the hand until settlement.
        if (hand == null || hand.Settled || !order.Contains(p)) ledger.Finish(p, BuyInStatus.Left);
        ElectHost();
        if (Empty && !p.Public) CloseObservers();
    }

    public string Execute(Player p, RoomCommand cmd, long now)
    {
        if (Persistent)
        {
            // Timer ticks and incoming actions share one gate. Resolve deadlines
            // first so a packet just after the cutoff cannot beat the next tick.
            CheckQuickClocks(now);
            if (p.Left) return null; // The connection now belongs to a spectator.
            if (cmd.Op == "quickSit") { QuickSit(p, cmd, now); return null; }
            if (cmd.Op is "start" or "apply" or "join" or "approve" or "reject" or "kick" or "forceAway")
                return "常驻牌桌无需房主操作";
        }
        switch (cmd.Op)
        {
            case "join" when cmd.Code == Code && Applying(p):
                // A duplicate invitation is already on the public channel.
                return null;
            case "apply":
                var problem = Apply(p, cmd, now);
                if (problem != null) p.Link?.Send(new RoomMessage { Type = "apply-error", Message = problem });
                return null;
            case "show":
                ShowPocket(p, cmd, now);
                return null;
            case "preview":
                // A click never broadcasts the card, updates the revision or advances the deck.
                if (hand != null && !p.Public && !p.Left && order.Contains(p) && !betweenHands &&
                    cmd.Hand == number && cmd.Revision == revision && paidAt > 0 &&
                    now >= paidAt && now < paidAt + RoomProtocol.HoldMs &&
                    hand.TryPreview(cmd.BoardSlot, out int card))
                    p.Link.Send(new RoomMessage { Type = "preview", Code = Code, Hand = number, Revision = revision,
                        TargetVisit = p.Visit, Preview = new CardPreview { Slot = cmd.BoardSlot, Card = card } });
                return null;
            case "reaction":
                SendReaction(p, cmd, now);
                return null;
            case "reactionStatus":
                // A missing acknowledgement should not trigger a second send
                // or rotate the player's resume token.
                ReplyReaction(p, cmd.Id, now);
                return null;
            case "scores":
                if (!CanScore(p)) return "请在下一手入座后查看积分";
                p.Link.Send(new RoomMessage { Type = "scores", Code = Code, Hand = number,
                    Revision = revision, RequestId = cmd.Id, BuyIns = ledger.Snapshot() });
                return null;
            case "approve":
            case "reject":
                return Decide(p, cmd, now);
            case "sync":
                // Restore only the requesting seat, without rotating its resume token
                // or broadcasting a spurious turn update to the other players.
                Broadcast(now, p, onlyCatchup:true);
                return null;
            case "away":
            case "forceAway":
            case "kick":
                return Manage(p, cmd, now);
            case "start":
                if (p != host) return "只有房主可以发牌";
                if (hand != null) return "牌局已经开始";
                if (!MayStart(p)) return "至少需要两人在线入座";
                order = people.Where(m => m.Link != null).OrderBy(m => m.Id).ToArray();
                foreach (var member in order)
                {
                    member.Stack = Hand.BuyIn;
                    member.Out = member.Away = false;
                }
                Deal(RandomNumberGenerator.GetInt32(order.Length), now, newTable:true);
                return null;
            case "act":
                if (hand == null || hand.Settled || cmd.Hand != number || cmd.Revision != revision)
                    return "牌局已更新，请按最新牌面行动";
                if (p.Public || p.Away) return "观战或暂离期间无法行动";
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

    int ReactionKey(Player p) => Persistent ? p.Owner : p.Visit;

    int CooldownMs(Player p, long now) =>
        (int)Math.Max(0, reactionUntil.GetValueOrDefault(ReactionKey(p)) - now);

    void ReplyReaction(Player sender, string id, long now, string error = null)
    {
        sender.Link?.Send(new RoomMessage {
            Type = error == null ? "reaction-status" : "reaction-error", Message = error,
            Code = Code, Hand = number, YouVisit = sender.Visit,
            RequestId = id is { Length: > 0 and <= 64 } ? id : null,
            HasReactionCooldown = true, ReactionCooldownMs = CooldownMs(sender, now)
        });
    }

    // Only the remaining time survives a reconnect. Never replay the event or
    // advance the hand revision, turn clock or ledger for an emote.
    void SendReaction(Player sender, RoomCommand cmd, long now)
    {
        var recipient = Array.Find(order, m => m.Visit == cmd.TargetVisit);
        if (hand == null || betweenHands || (hand.Settled && now >= paidAt + RoomProtocol.HoldMs) || cmd.Hand != number ||
            sender.Public || !order.Contains(sender) || sender.Left || sender.Link == null ||
            recipient == null || recipient == sender || recipient.Left || recipient.Link == null ||
            recipient.Public || !Enum.IsDefined(cmd.Reaction) || cmd.Reaction == TableReaction.None ||
            string.IsNullOrEmpty(cmd.Id) || cmd.Id.Length > 64)
        {
            ReplyReaction(sender, cmd.Id, now, "当前无法给该玩家发表情");
            return;
        }
        if (sender.Requests.Contains(cmd.Id)) { ReplyReaction(sender, cmd.Id, now); return; }
        RememberRequest(sender, cmd.Id);
        if (CooldownMs(sender, now) > 0)
        {
            ReplyReaction(sender, cmd.Id, now, "表情播放中，请稍后再发");
            return;
        }

        // Commands and hand transitions are serialized by RoomHub. Only a
        // successful send starts a new timer, including on the last payout frame.
        int travel = RoomProtocol.ReactionFlightMs(cmd.ReactionTravelMs);
        int duration = RoomProtocol.ReactionDurationMs(travel, cmd.ReactionStill);
        foreach (var entry in reactionUntil.Where(e => e.Value <= now).ToArray())
            reactionUntil.Remove(entry.Key);
        reactionUntil[ReactionKey(sender)] = now + duration;
        long eventId = ++reactionSequence;
        RoomMessage Event(string requestId) => new() {
            Type = "reaction", Code = Code, Hand = number, SenderVisit = sender.Visit, RequestId = requestId,
            TargetVisit = recipient.Visit, Reaction = cmd.Reaction, ReactionId = eventId,
            HasReactionCooldown = true, ReactionTravelMs = travel, ReactionCooldownMs = duration
        };
        var packet = Event(null);
        sender.Link.Send(Event(cmd.Id));
        foreach (var member in Everyone)
            if (member != sender && (member.Public || order.Contains(member))) member.Link?.Send(packet);
    }

    void Deal(int button, long now, bool newTable = false)
    {
        var cards = Enumerable.Range(0, 52).ToArray();
        for (int i = cards.Length - 1; i > 0; --i)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
        number++;
        rosterVersion++;
        betweenHands = allAway = false;
        startedAt = now;
        paidAt = 0;
        shown.Clear();
        handKey = Guid.NewGuid().ToString("N");
        notice = "";
        hand = new Hand(order.Select(m => m.Stack).ToArray(), button, cards,
            order.Select(m => m.Name).ToArray(), order.Select(m => Persistent ?
                (m.Id - 1) * RoomProtocol.MaxSeats / capacity : m.Id - 1).ToArray(),
            quick?.SmallBlind ?? Hand.SmallBlind, Persistent);
        foreach (var p in order)
        {
            if (p.Reserved)
            {
                p.Reserved = false;
                if (!Persistent) p.Link.Welcome(Code, p.Secret, pin, Convert.ToHexString(invitation));
            }
            if (Persistent) RegisterOwner(p);
            p.ScoreAccess = true;
            ledger.Begin(p, number, !newTable);
            p.Frames.Clear();
            p.Actions.Clear();
        }
        Record(now, 0);
    }

    void Record(long now, int ms, bool autoAwayFold = false)
    {
        revision++;
        changed = now;
        publicFrame = hand.PublicView();
        publicFrame.ActionMs = ms;
        publicFrame.AutoAwayFold = autoAwayFold;
        for (int i = 0; i < order.Length; i++)
        {
            var view = hand.RelativeViewFor(i);
            view.ActionMs = ms;
            view.AutoAwayFold = autoAwayFold;
            order[i].Frames.Add(view);
            order[i].Stack = view.Seats[0].Chips;
            ledger.Update(order[i], number, view.Seats[0], hand.Settled);
        }
        var history = order[0].Frames;
        var state = history[^1];
        var cue = HandCue.From(history.Count == 1 ? null : history[^2], state);
        // All clients share the point at which the next decision becomes legal.
        int duration = cue.MotionMs(state);
        // A fold out of turn must not reset the current player's elapsed time.
        if (history.Count == 1 || state.Actor < 0 || history[^2].Actor != state.Actor)
        {
            canAct = now + duration;
            if (state.Actor >= 0) turnId++;
        }
        if (hand.Settled)
        {
            // Only a dealt quick hand contributes, including visits that left mid-hand.
            // The original roster and payouts never come from the current seat occupants.
            if (Persistent)
            {
                profits.Record(handKey, publicFrame, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), boardEpoch);
                if (profits.Error != null) notice = profits.Error;
            }
            paidAt = now + PayoutTiming.PaidMs(state);
            nextStep = now + PayoutTiming.TotalMs(state);
            foreach (var p in order) p.Out = p.Stack <= 0;
        }
        else nextStep = now + cue.AdvanceMs(state);
        if (Persistent && (history.Count == 1 || hand.Settled)) PersistQuick();
        Broadcast(now);
    }

    public void Tick(long now)
    {
        if (Persistent && !QuickTick(now)) return;
        while (waitingForHost.Count > 0 && waitingForHost[0].Until <= now)
            CompleteAdmission(waitingForHost[0], false, now);
        bool expired = false;
        foreach (var m in Everyone.ToArray())
            if (!m.Left && m.Link == null && now >= m.Deadline) { Retire(m); expired = true; }
        if (Empty) return;
        if (expired) Broadcast(now);
        if (hand == null) return;
        if (hand.Actor >= 0)
        {
            var p = order[hand.Actor];
            if (AutoFold(now)) return;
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
        if (Persistent) { FinishQuick(now); return; }
        bool first = !betweenHands;
        if (first) FinishHand(now);
        if (Empty) return;
        // A reserved seat may sit out entire hands. Its original stack and open
        // ledger row remain untouched until it returns or its deadline expires.
        bool Online(Player m) => !m.Left && !m.Out && m.Link != null;
        var survivors = order.Where(Online).ToList();
        var waiting = people.Where(m => !order.Contains(m) && Online(m)).ToArray();
        bool enough = survivors.Count > 0 && survivors.Count + waiting.Length >= 2;
        bool blocked = enough && survivors.Concat(waiting).All(m => m.Away);
        if (blocked || (!enough && people.Any(m => m.Link == null)))
        {
            if (first || allAway != blocked)
            {
                allAway = blocked;
                Broadcast(now);
            }
            return;
        }
        if (enough)
        {
            int anchor = survivors.Count + waiting.Length == 2 ? publicFrame.Big : publicFrame.Button;
            int previousSeat = order[anchor].Id;
            survivors.AddRange(waiting);
            order = survivors.OrderBy(m => m.Id).ToArray();
            int next = order.TakeWhile(m => m.Id <= previousSeat).Count();
            Deal((next + (order.Length == 2 ? 1 : 0)) % order.Length, now);
            return;
        }

        notice = survivors.Count == 1 ? survivors[0].Name + " 留在桌上，本桌结束" : "本桌结束";
        order = Array.Empty<Player>();
        hand = null;
        publicFrame = null;
        betweenHands = allAway = false;
        rosterVersion++;
        foreach (var m in people)
        {
            ledger.Finish(m, BuyInStatus.TableEnded);
            m.Frames.Clear();
            m.Out = m.Away = false;
            m.Stack = Hand.BuyIn;
            if (m.Reserved)
            {
                m.Reserved = false;
                m.Link?.Welcome(Code, m.Secret, pin, Convert.ToHexString(invitation));
            }
        }
        // Return unapproved spectators to the public lobby, not to a free seat.
        waitingForHost.RemoveAll(r => r.Peer.Room == this);
        ElectHost();
        while (waitingForHost.Count > 0) CompleteAdmission(waitingForHost[0], true, now);
        Broadcast(now);
    }

    bool CanScore(Player p) => p.ScoreAccess || (!Persistent && !p.Public && (hand == null || order.Contains(p)));

    void Broadcast(long now, Player catchup = null, bool hostOnly = false, bool onlyCatchup = false)
    {
        var members = people.Select(Describe).ToArray();
        var viewers = observers.Where(p => !Persistent || p.Link != null).Select(Describe).ToArray();
        var exposures = CanShowNow(now) && shown.Count != 0 ? ShownNow() : null;
        foreach (var p in Everyone)
        {
            if (p.Link == null || (hostOnly && p != host) || (onlyCatchup && p != catchup)) continue;
            int seat = Array.IndexOf(order, p);
            bool watching = p.Public || (Persistent && hand != null && seat < 0);
            bool playing = hand != null && (watching || seat >= 0);
            bool applying = Applying(p);
            var state = new RoomMessage {
                Type = "state", Code = Code, Capacity = capacity, Private = pin.Length > 0,
                SupportedReactions = RoomProtocol.ReactionCount,
                HasReactionCooldown = true, ReactionCooldownMs = CooldownMs(p, now),
                You = watching ? 0 : p.Id, YouVisit = p.Visit, Host = host?.Id ?? 0, Members = members,
                Observers = viewers, Watching = watching, Playing = hand != null, Message = notice,
                Table = Persistent ? QuickListing() : null, NextTable = quick?.Next,
                AwaySequence = p.AwaySequence, AwayExpired = p.AwayExpired,
                AwayRemainingMs = Persistent && p.Away ? (int)Math.Clamp(
                    p.AwaySince + QuickTable.AwaySeatMs - now, 0, QuickTable.AwaySeatMs) : 0,
                MyBuyIn = Persistent ? ledger.Original(p) : 0,
                Applying = applying, Reserved = p.Reserved || (watching && !p.Watching), CanScore = CanScore(p),
                EntryBlock = entryBlock,
                CanApply = entryBlock==null && p.Watching && !applying && people.Count < capacity,
                Hand = number, Revision = revision, HasHand = playing, CanStart = MayStart(p),
                TurnId = turnId, ActingVisit = Current?.Visit ?? 0, RosterVersion = rosterVersion,
                GameMs = ActiveMs(now), RunForMs = RunningMs(now), AllAway = allAway, BetweenHands = betweenHands,
                AgeMs = (int)Math.Clamp(now - changed, 0, int.MaxValue),
                TurnDelayMs = (int)Math.Clamp(canAct - now, 0, int.MaxValue),
                TurnMs = Current == null ? 0 : (int)Math.Clamp(now - canAct, 0, int.MaxValue)
            };
            if (hand != null && p == host && waitingForHost.Count > 0)
            {
                // Only the host sees this projection. Older clients read the legacy
                // head fields, never a connection, token or another player's state.
                state.Applications = waitingForHost.Select(r => new JoinRequest { Id = r.Id, Nick = r.Nick }).ToArray();
                state.RequestId = state.Applications[0].Id;
                state.Applicant = state.Applications[0].Nick;
                state.PendingCount = state.Applications.Length;
            }
            if (playing)
            {
                var view = watching ? publicFrame : p.Frames[^1];
                state.HandKey = handKey + (watching ? "-public" : "-" + p.Visit);
                state.SupportsShow = true;
                state.Shown = exposures;
                state.Names = view.Roster;
                state.Slots = view.StartingSeats;
                int offset = watching ? 0 : seat;
                state.Visits = Enumerable.Range(0, order.Length).Select(i => order[(i + offset) % order.Length].Visit).ToArray();
                state.Frame = view;
                state.Pools = view.Layers;
                // Observers never get a player's history, including on sync/resume.
                if (p == catchup) state.Earlier = watching ? Array.Empty<TableView>() :
                    p.Frames.Take(p.Frames.Count - 1).ToArray();
            }
            p.Link.Send(state);
            p.AwayExpired = false;
        }
    }
}
