using System.Net.WebSockets;
using System.Text.Json;
using Holdem;

// Runs only against LocalChecks' disposable apphost, isolated board and
// authenticated pipe. Exercise the real wire, payout delays and reconnect clock.
static class QuickChecks
{
    static readonly JsonSerializerOptions Json = new() { IncludeFields = true, IgnoreReadOnlyProperties = true };
    static string Id() => Guid.NewGuid().ToString("N");
    static void Check(bool value, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!value) throw new Exception("Quick table regression at line " + line);
    }

    sealed class Client(Uri url, CancellationToken cancel) : IDisposable
    {
        readonly ClientWebSocket ws = new();
        public string Guest, Token;
        public RoomMessage State;
        public void Dispose() => ws.Abort();
        public async Task Send(string op, QuickTable t = null, int buy = 0, string name = "Guest",
            string id = null, Move action = Move.None, int target = 0, int reactTo = 0)
        {
            if (ws.State == WebSocketState.None) await ws.ConnectAsync(url, cancel);
            var command = new RoomCommand {
                Protocol = RoomProtocol.Version, Op = op, Code = t?.Code, Guest = Guest, Token = Token,
                SmallBlind = t?.SmallBlind ?? 0, TableRevision = t?.Revision ?? 0, BuyIn = buy, Nick = name,
                Id = id ?? Id(), Action = (int)action, Target = target,
                Hand = State?.Hand ?? 0, Revision = State?.Revision ?? 0,
                Reaction = reactTo == 0 ? TableReaction.None : TableReaction.Flower, TargetVisit = reactTo
            };
            await ws.SendAsync(JsonSerializer.SerializeToUtf8Bytes(command, Json), WebSocketMessageType.Text, true, cancel);
        }

        public async Task<RoomMessage> Read(string type, Func<RoomMessage, bool> matches = null, int seconds = 12)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            cts.CancelAfter(TimeSpan.FromSeconds(seconds));
            var data = new byte[262144];
            while (true)
            {
                int n = 0;
                try
                {
                    while (true)
                    {
                        var part = await ws.ReceiveAsync(data.AsMemory(n), cts.Token);
                        Check(part.MessageType == WebSocketMessageType.Text);
                        n += part.Count;
                        if (part.EndOfMessage) break;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw new TimeoutException($"Waiting for {type}, last hand {State?.Hand} rev {State?.Revision} visit {State?.YouVisit}");
                }
                var msg = JsonSerializer.Deserialize<RoomMessage>(data.AsSpan(0,n), Json);
                if (msg.Type == "welcome")
                {
                    Token = msg.Token;
                    Check(msg.Pin==null && msg.Guest==null && !string.IsNullOrEmpty(msg.Qr) &&
                        new Uri(msg.Invite).Fragment == RoomProtocol.DeskFragment + msg.Code);
                }
                if (msg.Guest != null) { Check(msg.Type == "quickTables"); Guest = msg.Guest; }
                if (msg.Type == "state")
                {
                    State = msg;
                    Check(msg.Host == 0 && !msg.CanStart && !msg.Private && msg.Invite == null && msg.Pin == null);
                    if (msg.Watching && msg.HasHand)
                    {
                        Check(!msg.Frame.CanRaise && msg.Frame.Spectating && !(msg.Earlier?.Length > 0));
                        if (!msg.Frame.AllInRevealed && !msg.Frame.Showdown)
                            Check(msg.Frame.Seats.All(s => s.First == Cards.Hidden && s.Second == Cards.Hidden));
                    }
                }
                if (msg.Type == type && (matches == null || matches(msg))) return msg;
                if (msg.Type is "error" or "seat-error" or "removed") throw new Exception(type + ": " + msg.Message);
            }
        }
        public async Task Decimal(QuickTable t)
        {
            var packet = JsonSerializer.SerializeToUtf8Bytes(new { Op="quickSit", Id=Id(), Protocol=6,
                Code=t.Code, SmallBlind=t.SmallBlind, TableRevision=t.Revision, BuyIn=600.5 });
            await ws.SendAsync(packet, WebSocketMessageType.Text, true, cancel);
            await Read("seat-error");
        }
        public async Task<QuickTable[]> List()
        {
            await Send("quickList");
            return (await Read("quickTables")).Tables;
        }
        public Task<RoomMessage> Until(Func<RoomMessage,bool> ready, int seconds = 12) => Read("state", ready, seconds);
        public async Task Leave() { await Send("leave"); await Read("left"); }
    }

    static async Task Matched(Client a, Client b)
    {
        await a.Until(m => m.HasHand && !m.Watching && m.Frame.Actor >= 0);
        await b.Until(m => m.HasHand && !m.Watching && m.Frame.Actor >= 0);
        Client first = a.State.Frame.Actor == 0 ? a : b, next = first == a ? b : a;
        await Task.Delay(800);
        await first.Send("act", action:Move.Raise, target:20);
        await next.Until(m => m.Frame.Price == 20 && m.Frame.Actor == 0);
        await Task.Delay(350);
        await next.Send("act", action:Move.Call);
        await a.Until(m => m.Frame.Street == Street.Flop);
        await b.Until(m => m.Frame.Street == Street.Flop);
    }

    public static async Task Run(Uri url, Func<LocalRequest,Task<LocalStatus>> manage, Func<Task> restart, CancellationToken cancel)
    {
        Client Connect(string guest = null) => new Client(url, cancel) { Guest = guest };
        Task<LocalStatus> Create(int seats, int sb, string name = "青岚桌") =>
            manage(new LocalRequest { Op = "quickCreate", Capacity = seats, SmallBlind = sb, TableName = name });
        Task<LocalStatus> Edit(QuickTable t, int seats, int blind) =>
            manage(new LocalRequest { Op = "quickEdit", Capacity = seats, SmallBlind = blind, TableName = "松月桌",
                Code = t.Code, TableRevision = t.Revision });
        async Task<LocalStatus> Report(QuickTable t) =>
            await manage(new LocalRequest { Op = "quickReport", Code = t.Code });
        async Task<QuickTable> Current(QuickTable t) => (await Report(t)).Table;
        Task<LocalStatus> Close(QuickTable t, string confirm = "关闭并清退") =>
            manage(new LocalRequest { Op = "quickClose", Code = t.Code, TableStamp = t.Stamp,
                TableRevision = t.Revision, Confirmation = confirm });

        foreach (var pair in new[] { (1,5),(10,5),(2,0),(9,-1),(6,int.MaxValue) })
            Check(!(await Create(pair.Item1,pair.Item2)).Ok);
        Check(!(await Create(6,5,"  ")).Ok);
        var two = (await Create(2,5)).Table;
        var nine = (await Create(9,10)).Table;
        Check(two.Code != nine.Code && nine.Minimum == 800 && nine.Maximum == 2000);
        await restart();
        using var a = Connect();
        using var b = Connect();
        using var c = Connect();
        var listing = await a.List();
        Check(listing.Length == 2 && listing.Any(t => t.Code == two.Code && t.Count == 0));
        Check((await b.List()).Length == 2 && (await c.List()).Length == 2 && a.Guest != b.Guest);
        await a.Send("list"); Check((await a.Read("rooms")).Rooms.Length == 0);
        await a.Send("quickCreate"); await a.Read("error");
        await a.Send("quickWatch",two); await a.Until(m => m.Watching && !m.Playing);
        Check(!a.State.CanScore && a.State.CanApply);
        await a.Send("scores"); await a.Read("error");
        foreach (int amount in new[] { -1,0,399,1001 })
        {
            await a.Send("quickSit", two, amount);
            await a.Read("seat-error");
        }
        await a.Decimal(two);
        await a.Send("quickSit", two, 400); await a.Until(m => m.Reserved && m.Members.Length==1);
        Check((await Report(two)).Entries.Length == 0);
        await a.Leave();
        Check((await Current(two)).Count==0 && (await Report(two)).Entries.Length == 0);
        Console.WriteLine("PASS quick creation, restart, public-only directory, pure observer and zero rows before first deal");

        using var again = Connect(a.Guest);
        await again.Send("quickSit", two, 600, "Same");
        await again.Until(m => m.Reserved);
        await Task.WhenAll(b.Send("quickSit",two,600,"Same"),c.Send("quickSit",two,600,"Same"));
        await again.Until(m=>m.Playing && m.Table.Watchers==1 && m.Table.Count==2);
        await b.Until(m => m.Table.Count==2);
        await c.Until(m => m.Table.Count==2);
        var other = b.State.Reserved || b.State.HasHand && !b.State.Watching ? b : c;
        var loser = other==b ? c : b;
        // The two requests can be serialized either way, including the brief
        // public state before the winner is actually seated.
        if (other.State.Watching) await other.Until(m=>!m.Watching);
        await loser.Read("seat-error");
        Check(!loser.State.CanScore && !loser.State.CanApply && loser.State.HasHand);
        Check((await Report(two)).Entries.Select(x => x.Owner).Distinct().Count()==2);
        await again.Send("sync"); await other.Send("sync");
        await Matched(again,other);
        var old = await Current(two);
        Check(!(await Close(old,"")).Ok);
        await again.Leave();
        await loser.Until(m => m.CanApply);
        var paid = await other.Until(m => m.Frame.Settled);
        Check(paid.Frame.Seats[0].Chips==620);
        var first = await Report(two);
        Check(first.Entries.Single(e=>e.Visit==again.State.YouVisit).CashOut==580 && first.Entries.Sum(e=>e.Net)==0);
        Check(!(await Close(old)).Ok);
        await loser.Leave();
        await other.Leave();
        Check((await Current(two)).Count==0);
        Console.WriteLine("PASS atomic last seat, same nickname distinct owners, matched 20 forfeiture and stale close rejected");

        using var rename = Connect(a.Guest);
        await rename.Send("quickWatch",two,0,"Changed");
        await rename.Until(m => m.CanScore);
        if (rename.State.Playing) await rename.Until(m => !m.Playing);
        await rename.Send("quickSit",two,600);
        await rename.Until(m => m.Reserved);
        using var partner = Connect(other.Guest);
        await partner.Send("quickSit",two,600,"Same");
        await Matched(rename,partner);
        await rename.Send("scores");
        var entries = (await rename.Read("scores")).BuyIns;
        var summary = new RoomScores(two.Code,2,entries);
        Check(entries.Length==4 && summary.Players.Count==2 && summary.Players.Any(x=>x.Nick=="Changed" && x.Entries.Count==2));
        string oldToken = rename.Token;
        Check((await Close(await Current(two))).Ok);
        await rename.Read("removed"); await partner.Read("removed");
        var archived = await Report(two);
        Check(archived.Entries.Skip(2).All(x=>x.CashOut==600 && x.Pending==0 && x.Status==BuyInStatus.AdminClosed));
        Check(archived.Entries.Sum(x=>x.Net)==0);
        await restart();
        using var test = Connect();
        Check((await test.List()).All(t => t.Code != two.Code));
        Check((await Report(two)).Entries.Length==4);
        test.Token=oldToken; await test.Send("resume",two);await test.Read("error");
        Console.WriteLine("PASS guest continuity, grouped visits, 600 refund on close, archive and invalidated session");

        // Old snapshots default to the blind-based range. An explicit bound
        // persists independently across restarts and subsequent blind changes.
        async Task<LocalStatus> Custom(QuickTable item, int minimum, int maximum, int sb=5,
            bool manualMin=true,bool manualMax=true)
        {
            return await manage(new LocalRequest {
                Op=item==null?"quickCreate":"quickEdit",TableName="自定桌", Capacity=6,
                Code=item?.Code,TableRevision=item?.Revision??0,SmallBlind=sb,
                BuyMin=minimum,BuyMax=maximum,MinManual=manualMin,MaxManual=manualMax
            });
        }
        Check(!(await Custom(null,0,1000)).Ok && !(await Custom(null,1001,1000)).Ok &&
            !(await Custom(null,1,QuickTable.MaxBuyIn+1)).Ok);
        var adjusted=(await Custom(null,300,1500)).Table;
        using var firstVisit=Connect(a.Guest);
        await firstVisit.Send("quickSit",adjusted,300);
        await firstVisit.Until(s=>s.Reserved);
        var range=(await Custom(adjusted,300,2000,10,manualMax:false)).Table;
        await firstVisit.Until(s=>s.Watching && !s.Reserved);
        Check(range.Minimum==300 && range.Maximum==2000 && !range.MaxManual && range.MinManual);
        Check((await Report(range)).Entries.Length==0);
        var fixedTable=(await Custom(range,637,637)).Table;
        await firstVisit.Send("quickSit",range,637);
        await firstVisit.Read("seat-error");
        await firstVisit.Send("quickSit",fixedTable,637);
        await firstVisit.Until(s=>s.Reserved);
        await firstVisit.Leave();
        await restart();
        var restoredDesk=await Current(fixedTable);
        Check(restoredDesk.FixedBuy && restoredDesk.Minimum==637 && restoredDesk.Accepts(637) &&
            !restoredDesk.Accepts(636) && restoredDesk.BuyChoices().Length==0);
        var follow=(await Custom(restoredDesk,0,0,10,false,false)).Table;
        Check(follow.Minimum==800 && follow.Maximum==2000);
        Check((await Close(follow)).Ok);
        Console.WriteLine("PASS canonical desk invitations, custom range, independent following, reconfirmation, fixed and restart");

        // Occupancy is public immediately, but the dealt hand is immutable.
        // Exercise the full 9 -> 8 -> 9 transition and a same-name replacement
        // while an existing player is thinking. Do not fast-forward the hand.
        var ring = Enumerable.Range(0, 9).Select(_ => Connect()).ToArray();
        using var observer1 = Connect();
        using var observer2 = Connect();
        using var hall = Connect();
        try
        {
            for (int i = 0; i < ring.Length; i++)
            {
                var peer = ring[i];
                await peer.List();
                await peer.Send("quickSit", nine, 1000, name:"P"+i);
                var initial = await peer.Read("state");
                Check(initial.Table.Count == i+1 && initial.Table.Watchers == 0);
                if (i == 1) Check(initial.HasHand && !initial.Watching);
                else Check(initial.Reserved && initial.Members.Single(m => m.Visit==initial.YouVisit).Waiting);
                if (i > 1) Check(initial.Watching && initial.HasHand && initial.Visits.Length == 2);
            }
            var firstFull = await ring[0].Until(s => s.Members.Length == 9);
            Check(firstFull.Members.Count(m => m.Waiting) == 7 && firstFull.Table.Watchers == 0);
            Check((await Report(nine)).Entries.Length == 2);
            await ring[8].Send("reaction", reactTo:firstFull.YouVisit);
            Check((await ring[8].Read("reaction-error")).ReactionCooldownMs==0);
            await Task.Delay(firstFull.TurnDelayMs+120, cancel);
            await (firstFull.Frame.Actor == 0 ? ring[0] : ring[1]).Send("act", action:Move.Fold);
            foreach (var peer in ring) await peer.Until(s => s.Hand == 2 && s.HasHand && !s.Watching);
            var sender = ring.Single(p => p.State.Frame.Actor == 0);
            var leaving = ring.First(p => p != sender && p.State.Frame.Seats[0].Paid > 0);
            int original = leaving.State.YouVisit, slot = leaving.State.You;
            string nickname = leaving.State.Names[0];
            foreach (var viewer in new[] { observer1, observer2 })
            {
                await viewer.List();
                await viewer.Send("quickWatch", nine, name:nickname);
                await viewer.Until(s => s.Watching && !s.Reserved);
            }
            var before = await sender.Until(s => s.Table.Watchers == 2);
            var oldPositions = before.Members.ToDictionary(m => m.Visit, m => m.Id);
            await sender.Send("reaction", reactTo:original);
            var sent = await sender.Read("reaction");
            Check(sent.TargetVisit == original && sent.ReactionCooldownMs == 3430);
            Check((await observer1.Read("reaction")).RequestId == null);
            await leaving.Leave();
            var empty = await sender.Until(s => s.Table.Count == 8);
            int departed = Array.IndexOf(empty.Visits, original);
            Check(departed > 0 && empty.Frame.Seats[departed].Folded && empty.Members.All(m => m.Id != slot));
            Check(empty.TurnId == before.TurnId && empty.TurnMs >= before.TurnMs && empty.ReactionCooldownMs>0);
            var preview = (await hall.List()).Single(t => t.Code == nine.Code);
            Check(preview.Seats[slot-1] == 0 && preview.Count == 8 && preview.Watchers == 2);
            foreach (var viewer in new[] { observer1, observer2 })
                await viewer.Until(s => s.Table.Count == 8 && s.CanApply);
            await Task.WhenAll(observer1.Send("quickSit", nine, 1200), observer2.Send("quickSit", nine, 1200));
            foreach (var viewer in new[] { observer1, observer2 })
                await viewer.Until(s => s.Table.Count==9 && s.Table.Watchers==1);
            var waiting = observer1.State.Reserved ? observer1 : observer2;
            var spectator = observer1 == waiting ? observer2 : observer1;
            await spectator.Read("seat-error");
            Check(waiting.State.Reserved && waiting.State.Watching && !waiting.State.CanScore &&
                  spectator.State.Watching && !spectator.State.Reserved && !spectator.State.CanScore);
            var filled = await sender.Until(s => s.Table.Count==9 && s.Table.Watchers==1);
            var newcomer = filled.Members.Single(p => p.Id==slot);
            Check(newcomer.Waiting && !newcomer.Seated && newcomer.Visit!=original && newcomer.Nick==nickname &&
                  newcomer.Visit==waiting.State.YouVisit && newcomer.Stack==1200 && !filled.Visits.Contains(newcomer.Visit));
            Check(filled.RosterVersion>empty.RosterVersion && filled.Hand==empty.Hand &&
                  filled.Revision==empty.Revision && filled.TurnId==empty.TurnId &&
                  filled.Visits.SequenceEqual(empty.Visits) && filled.Frame.Pot==empty.Frame.Pot &&
                  filled.Members.Where(m=>m.Id!=slot).All(m=>m.Id==oldPositions[m.Visit]));
            Check((await Report(nine)).Entries.Length==9);
            await waiting.Send("reaction",reactTo:sender.State.YouVisit);
            Check((await waiting.Read("reaction-error")).ReactionCooldownMs==0);
            await sender.Send("reaction",reactTo:newcomer.Visit);
            Check((await sender.Read("reaction-error")).ReactionCooldownMs>0);
            var listed=(await hall.List()).Single(t=>t.Code==nine.Code);
            Check(listed.Count==9 && listed.Watchers==1 && listed.Seats.All(v=>v>0));

            // The new visit gets exactly one live stack and one row on hand 3.
            var handState=filled;
            while (!handState.Frame.Settled)
            {
                if (handState.ActingVisit!=0)
                {
                    var actor=ring.Single(p=>p.State.YouVisit==handState.ActingVisit);
                    if (actor.State.Revision!=handState.Revision)
                        await actor.Until(s=>s.Revision==handState.Revision);
                    await Task.Delay(handState.TurnDelayMs+100,cancel);
                    await actor.Send("act",action:Move.Fold);
                }
                handState=await sender.Until(s=>s.Revision>handState.Revision);
            }
            var firstDeal=await waiting.Until(s=>s.Hand==3 && !s.Watching);
            Check(firstDeal.You==slot && firstDeal.YouVisit==newcomer.Visit && !firstDeal.Reserved &&
                  firstDeal.Frame.Seats[0].Chips+firstDeal.Frame.Seats[0].Paid==1200);
            var history=(await Report(nine)).Entries;
            Check(history.Length==10 && history.Sum(x=>x.Net)==0 &&
                  history.Single(x=>x.Visit==newcomer.Visit).FirstHand==3 &&
                  history.Single(x=>x.Visit==original).Status==BuyInStatus.FoldExit);
            Check((await Close(await Current(nine))).Ok);
            Console.WriteLine("PASS 9 -> 8 -> 9 quick roster, race, same-name reuse, no inherited frames, turn, reactions or ledger");
        }
        finally { foreach (var player in ring) player.Dispose(); }

        var table = (await Create(6,5)).Table;
        using var d = Connect(a.Guest);
        using var e = Connect(other.Guest);
        using var f = Connect(loser.Guest);
        using var g = Connect();
        await g.List();
        await d.Send("quickSit",table,1000,"D");await d.Until(m=>m.Reserved);
        await e.Send("quickSit",table,600,"E");await e.Until(m=>m.HasHand && !m.Watching);
        await d.Until(m=>m.HasHand && !m.Watching);
        await f.Send("quickSit",table,800,"F");await f.Until(m=>m.Reserved && m.HasHand);
        Check(f.State.Watching && !f.State.CanScore && (await Report(table)).Entries.Length==2);
        var resumeToken=f.Token;
        f.Dispose();
        using var reconnect = Connect();
        reconnect.Token=resumeToken;await reconnect.Send("resume",table);await reconnect.Until(m=>m.Reserved);
        Check(reconnect.State.YouVisit==f.State.YouVisit && (await Report(table)).Entries.Length==2);
        Check(!(await Edit(table,2,10)).Ok);
        Check((await Edit(table,4,10)).Ok);
        var pending = await d.Until(m=>m.NextTable!=null);
        Check(pending.Frame.Blind==10 && pending.NextTable.SmallBlind==10);
        await Task.Delay(900);
        await (d.State.Frame.Actor==0 ? d : e).Send("act", action:Move.Fold);
        await reconnect.Until(m=>m.Hand==2 && !m.Reserved && m.Watching);
        await d.Until(m=>m.Hand==2 && !m.Watching);
        Check(d.State.Frame.Blind==20 && d.State.Capacity==4 && d.State.Frame.Pot==30 &&
            d.State.Frame.Seats.Sum(s=>s.Chips+s.Paid)==1600);
        await reconnect.Send("quickSit",table,900);await reconnect.Read("seat-error");
        table=await Current(table);
        await reconnect.Send("quickSit",table,800);await reconnect.Until(m=>m.Reserved);
        await g.Send("quickWatch",table);await g.Until(m=>m.Watching);
        e.Dispose();
        await d.Until(m=>m.Members.Any(x=>!x.Connected));
        Check((await Current(table)).Count==3 && (await Current(table)).Watchers==1);
        Check((await Close(await Current(table))).Ok);
        await d.Read("removed");await reconnect.Read("removed");await g.Read("removed");
        Check((await Report(table)).Entries.Length==2);
        Console.WriteLine("PASS pending seats, resume, limit on shrink, deferred blinds, re-confirmation and mixed room removal");

        // Queue a valid shrink, occupy the last two seats before settlement
        // and verify that applying the change would not eject anybody.
        var wide = (await Create(6,5)).Table;
        using var w1 = Connect(a.Guest); using var w2 = Connect(b.Guest);
        using var w3 = Connect(c.Guest); using var w4 = Connect(g.Guest);
        using var w5 = Connect(); using var look1 = Connect(); using var look2 = Connect();
        await w5.List(); await look1.List(); await look2.List();
        await w1.Send("quickSit",wide,600,"A1");
        await w1.Until(s=>s.Reserved);
        await w2.Send("quickSit",wide,600,"A2");
        await w2.Until(s=>s.Frame!=null && !s.Watching);
        await w1.Until(s=>s.Frame!=null && !s.Watching);
        string duplicate=Id();
        await w3.Send("quickSit",wide,600,"A3",duplicate);
        await w3.Until(s=>s.Reserved && s.HasHand);
        await w3.Send("quickSit",wide,600,"A3",duplicate);
        await w3.Read("seat-error");
        Check((await Edit(wide,3,10)).Ok);
        wide=await Current(wide);
        await w4.Send("quickSit",wide,600,"A4");
        await w4.Until(s=>s.Reserved);
        await w5.Send("quickSit",wide,600,"A5");
        await w5.Until(s=>s.Reserved);
        w5.Dispose();
        await look1.Send("quickWatch",wide);
        await look2.Send("quickWatch",wide);
        await look1.Until(s=>s.Table.Count==5 && s.Table.Watchers==2 && s.Members.Any(m=>!m.Connected));
        using var directory = Connect();
        var shown=(await directory.List()).Single(t=>t.Code==wide.Code);
        Check(shown.Capacity==6 && shown.Count==5 && shown.Watchers==2 && shown.Seats.Count(i=>i==0)==1);
        Check(!(await Edit(wide,3,5)).Ok);
        await Task.Delay(900);
        await (w1.State.Frame.Actor==0?w1:w2).Send("act",action:Move.Fold);
        var nextHand=await w3.Until(s=>s.Hand==2 && !s.Watching);
        Check(nextHand.Table.Capacity==6 && nextHand.Frame.Blind==10 && nextHand.NextTable==null &&
            nextHand.Frame.Seats.Length==4 && nextHand.Members.Length==5);
        Check((await Report(wide)).Entries.Length==4);
        Check((await Close(await Current(wide))).Ok);
        await look1.Read("removed");await w3.Read("removed");
        Console.WriteLine("PASS fractional amount rejected, five of six seats, two observers, waiting/offline count, duplicate and last-moment shrink");

        // A player who shoved may explicitly surrender even out of turn. Only
        // the matched part is lost, and a same-credential re-entry is a new row.
        var cash = (await Create(2,5)).Table;
        using var h1 = Connect(a.Guest);using var h2=Connect(b.Guest);
        await h1.Send("quickSit",cash,600,"Exit1");await h2.Send("quickSit",cash,600,"Exit2");
        foreach(var p in new[]{h1,h2})await p.Until(s=>s.HasHand && !s.Watching);
        var aggressor = h1.State.Frame.Actor==0?h1:h2;
        var winner = h1==aggressor?h2:h1;
        await Task.Delay(900);
        await aggressor.Send("act",action:Move.Raise,target:600);
        await winner.Until(s=>s.Frame.Price==600);
        await aggressor.Leave();
        var after=await winner.Until(s=>s.Frame.Settled);
        Check(after.Frame.Seats[1].Folded && after.Frame.Seats[1].Refund==590 && after.Frame.Seats[0].Chips==610);
        var cashed=(await Report(cash)).Entries;
        Check(cashed.Count(r=>r.Status==BuyInStatus.FoldExit && r.CashOut==590)==1 && cashed.Sum(e=>e.Net)==0);
        Check((await Close(await Current(cash))).Ok);
        Check((await Report(cash)).Entries.Sum(e=>e.CashOut)==1200);
        Console.WriteLine("PASS explicit all-in departure, uncalled 590 refund, settled payout retained on archive");

        // Full buy-in lifecycle: after the result hold only the busted stack
        // is closed. A new stack has the same owner and an independent visit.
        var bustTable = (await Create(2,5)).Table;
        using var east = Connect(a.Guest);
        using var west = Connect(b.Guest);
        await east.Send("quickSit",bustTable,600,"East");await west.Send("quickSit",bustTable,600,"West");
        Client bust=null;
        for (int cycle=1;cycle<=5 && bust==null;cycle++)
        {
            foreach(var member in new[]{east,west})
                await member.Until(s=>s.Hand==cycle && s.HasHand && !s.Watching && s.Frame.Actor>=0);
            var firstActor=east.State.Frame.Actor==0?east:west;
            var secondActor=firstActor==east?west:east;
            await Task.Delay(880);
            await firstActor.Send("act",action:Move.Raise,target:600);
            await secondActor.Until(s=>s.Frame.Price==600);
            await Task.Delay(500);
            await secondActor.Send("act",action:Move.Call);
            foreach(var member in new[]{east,west})await member.Until(s=>s.Frame.Settled);
            if (east.State.Frame.Seats[0].Chips==600) continue; // split pot
            bust=east.State.Frame.Seats[0].Chips==0?east:west;
        }
        Check(bust!=null);
        int visit=bust.State.YouVisit;
        var watching=await bust.Until(s=>s.Watching && !s.Playing);
        Check(watching.CanApply && watching.CanScore && watching.Members.Single().Stack==1200);
        var ended=await Report(bustTable);
        int owner=ended.Entries.Single(r=>r.Visit==visit).Owner;
        Check(ended.Entries.Length==2 && ended.Entries.Single(r=>r.Visit==visit).Status==BuyInStatus.Eliminated);
        await bust.Send("quickSit",bustTable,400,"Replacement");
        var newState=await bust.Until(s=>s.HasHand && !s.Watching && s.YouVisit!=visit);
        Check(newState.Frame.Seats[0].Chips + newState.Frame.Seats[0].Paid == 400);
        Check((await Report(bustTable)).Entries.Count(r=>r.Owner==owner)==2);
        Check(newState.Frame.Seats[1].Chips+newState.Frame.Seats[1].Paid==1200);
        await restart();
        var recovered=await Report(bustTable);
        Check(recovered.Table.Count==0 && !recovered.Table.Closed && recovered.Entries.Length==3 &&
            recovered.Entries.Sum(r=>r.Net)==0 && recovered.Entries.All(r=>r.Pending==0 && r.Balance==0));
        Check(recovered.Entries.Single(r=>r.Visit==newState.YouVisit).CashOut==400);
        Console.WriteLine("PASS automatic bust to spectator, manual rebuy, retained winnings and interrupted-hand service restart");

        var allin = (await Create(2,5)).Table;
        var normal = (await Create(2,5)).Table;
        using var j=Connect(a.Guest);
        using var k=Connect(other.Guest);
        using var l=Connect(a.Guest);
        using var m=Connect(other.Guest);
        await j.Send("quickSit",allin,600);await k.Send("quickSit",allin,600);
        await l.Send("quickSit",normal,600);await m.Send("quickSit",normal,600);
        foreach(var player in new[]{j,k,l,m})await player.Until(s=>s.HasHand && !s.Watching);
        var shove = j.State.Frame.Actor==0?j:k;
        var caller = shove==j?k:j;
        await Task.Delay(900);
        await shove.Send("act",action:Move.Raise,target:600);
        await caller.Until(s=>s.Frame.Price==600);
        shove.Dispose(); l.Dispose();
        await caller.Until(s=>s.Members.Any(p=>!p.Connected));
        Check((await Current(allin)).Count==2);
        // Both peers must keep reading while waiting for the server's 30s
        // lease. ClientWebSocket only responds to transport pings during reads.
        var normalExit = m.Until(s=>s.HasHand && s.Frame.Settled && s.Frame.Seats[1].Folded,40);
        var retained = await caller.Until(s=>s.Members.Length==1,38);
        Check(!retained.Frame.Seats[1].Folded && retained.Frame.Seats[1].Chips==0);
        await caller.Send("act",action:Move.Call);
        var showdown=await caller.Until(s=>s.Frame.Settled);
        Check(showdown.Frame.Showdown && showdown.Frame.Seats.Sum(s=>s.Chips)==1200);
        await normalExit;
        Check((await Report(normal)).Entries.Any(x=>x.Status==BuyInStatus.TimedOut));
        Check((await Report(allin)).Entries.Sum(x=>x.Net)==0);
        Console.WriteLine("PASS real 30s disconnect timeout, release, all-in showdown eligibility and folded non-all-in");
    }
}
