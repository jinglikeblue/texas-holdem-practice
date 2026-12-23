using System.Reflection;
using System.Threading.Channels;
using Holdem;

namespace Holdem.Server;

// Compiled only by Tools/test-away.mjs --clock. Exercise the exact production
// Room methods and immutable snapshots without adding a clock API to the game.
internal sealed partial class Room
{
    static void Check(bool value, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!value) throw new InvalidOperationException("Away timing check failed on line " + line);
    }

    static RoomMessage Latest(Peer client)
    {
        var field = typeof(Peer).GetField("output", BindingFlags.Instance | BindingFlags.NonPublic);
        var queue = (Channel<RoomMessage>)field.GetValue(client);
        RoomMessage latest = null;
        while (queue.Reader.TryRead(out var item)) if (item.Type == "state") latest = item;
        return latest ?? throw new InvalidOperationException("Missing state");
    }

    static Peer Client() => new(null, "127.0.0.1", null, null);
    static string RequestId() => Guid.NewGuid().ToString("N");
    string SetAway(Player p, bool value, long now, int? sequence = null) => Execute(p, new RoomCommand {
        Op="away", Away=value, Hand=number, TargetVisit=p.Visit, Id=RequestId(),
        AwaySequence=sequence ?? p.AwaySequence
    }, now);
    string ActAt(Player p, Move move, long now, int target=0) => Execute(p, new RoomCommand {
        Op="act", Action=(int)move, Hand=number, Revision=revision, Target=target, Id=RequestId()
    }, now);

    void TestDeadline()
    {
        // A valid call immediately before the cutoff is accepted. The big
        // blind could check for free, but a timeout must fold exactly once.
        var first = Current;
        long deadline = canAct + 60000;
        Check(ActAt(first, Move.Call, deadline - 1) == null && !first.Away);
        var big = Current;
        Check(first != big && big.Frames[^1].CallCost == 0);
        int rev = revision;
        deadline = canAct + 60000;
        Tick(deadline - 1);
        Check(revision == rev && !big.Away);
        ActAt(big, Move.Check, deadline);
        Check(big.Away && big.AwaySince == deadline && revision == rev + 1);
        Check(publicFrame.AutoAwayFold && publicFrame.ActionMs == 60000 && publicFrame.Event.Contains("行动超时"));
        Check(order.All(m => m.Frames[^1].AutoAwayFold) && big.Frames[^1].Seats[0].Folded);
        Tick(deadline + 1);
        Check(revision == rev + 1);
        Check(SetAway(big, false, deadline+2) == null && !big.Away && big.Frames[^1].Seats[0].Folded);
        Console.WriteLine("PASS legal before deadline, exact timeout on free check, public/private reason, single fold");
    }

    void TestEpisodes()
    {
        var p = order.Single(m => m != Current);
        var link = p.Link;
        var start = canAct;
        Check(SetAway(p,true,start)==null);
        int first = p.AwaySequence;
        Check(SetAway(p,false,start+60000)==null);
        long second = start+60001;
        Check(SetAway(p,true,second)==null && first!=p.AwaySequence);
        Check(SetAway(p,false,second+1,first)!=null && p.Away);
        Check(SetAway(p,true,second+2)!=null && p.AwaySince==second);
        Tick(second+240000);
        Check(Execute(p,new RoomCommand{Op="sync"},second+240000)==null);
        Check(Latest(link).AwayRemainingMs==60000 && p.Away && !p.Left);
        Tick(second+300000);
        Check(!p.Left && p.Away && SetAway(p,false,second+300000)==null && !p.Away);

        // A late return arrives just before the scheduled 50ms server tick.
        long third = second+300001;
        Check(SetAway(p,true,third)==null);
        var token = p.Secret;
        int id=turnId;
        SetAway(p,false,third+300001);
        var watch=Latest(link);
        Check(watch.Watching && watch.AwayExpired && watch.CanScore && watch.CanApply && !watch.Reserved);
        Check(watch.YouVisit!=p.Visit && !watch.Members.Any(x=>x.Visit==p.Visit) && p.Left && p.Link==null);
        Check(watch.Frame.Spectating && watch.Frame.Seats.All(s=>!s.Visible) && watch.Earlier==null);
        Check(watch.Table.Count==1 && watch.Table.Watchers==1 && token==link.Player.Secret);
        Check(watch.Observers.Single().Owner==p.Owner && watch.You==0 && Current==null && id==turnId);
        Check(Execute(link.Player,new RoomCommand{Op="scores"},third+300002)==null);
        Check(Execute(link.Player,new RoomCommand{Op="quickSit",Id=RequestId(),Code=Code,Nick="New",
            SmallBlind=5,TableRevision=quick.Revision,BuyIn=600},third+300003)==null);
        var next=Latest(link);
        Check(next.Watching && next.Reserved && next.Table.Count==2 && next.Table.Watchers==0 && !next.AwayExpired);
        Check(next.YouVisit!=p.Visit && next.YouVisit!=watch.YouVisit && next.Frame.Seats.All(s=>!s.Visible));
        Tick(nextStep);
        var old=QuickRows().Single(r=>r.Visit==p.Visit);
        Check(old.Status==BuyInStatus.AwayExpired && old.Balance==0 && old.Pending==0);
        Check(QuickRows().Sum(e=>e.Net)==0);
        Console.WriteLine("PASS 1+4 minutes, stale return, exact 300000 vs 300001, public spectator, scores, no inherited hand");
    }

    void TestDrop(bool expiresFirst)
    {
        var p=order.Single(m=>m!=Current);
        long start=canAct;
        Check(SetAway(p,true,start)==null);
        var token=p.Secret;
        Detach(p.Link,false,start+(expiresFirst?290000:200000));
        Tick(start+300001);
        Check(QuickListing().Count==1 && QuickListing().Watchers==0);
        var replacement=Client();
        string error=Resume(replacement,token,start+301000);
        if(expiresFirst){
            Check(error==null && replacement.Player.Watching && replacement.Player.Owner==p.Owner);
            var state=Latest(replacement);
            Check(state.AwayExpired && state.Watching && state.CanScore && state.Table.Watchers==1);
        }
        else Check(error!=null && replacement.Player==null && observers.Count==0);
        Console.WriteLine("PASS disconnect timer vs away timer, away wins = "+expiresFirst);
    }

    void TestAcrossHands()
    {
        var actor=Current;
        var other=order.Single(p=>p!=actor);
        long start=canAct;
        Check(SetAway(other,true,start)==null);
        Check(SetAway(actor,true,start+1)==null);
        Check(!publicFrame.AutoAwayFold && publicFrame.Event.Contains("暂离弃牌"));
        Tick(nextStep);
        Check(hand.Settled);
        Tick(nextStep);
        Check(hand==null && allAway && people.Count==2);
        Tick(start+60000);
        Check(hand==null && SetAway(actor,false,start+60000)==null && number==2);
        Check(other.AwaySince==start && other.Away);
        if(Current!=other) Check(ActAt(actor,Move.Call,canAct)==null);
        Check(Current==other);
        Tick(canAct);
        Check(other.Frames[^1].Seats[0].Folded && !other.Frames[^1].AutoAwayFold);
        Tick(nextStep);
        Tick(nextStep);
        Check(number==3 && other.AwaySince==start);
        var link=other.Link;
        Tick(start+300001);
        Check(link.Player.Watching && people.Count==1 && !people[0].Away);
        Console.WriteLine("PASS all-away idle, first return, continuous cross-hand away, immediate fold until release");
    }

    void TestAllIn()
    {
        var p=Current;
        var link=p.Link;
        Check(ActAt(p,Move.Raise,canAct,600)==null);
        long start=canAct;
        var caller=Current;
        Check(SetAway(p,true,start)==null);
        Tick(start+300001);
        Check(link.Player.Watching && p.Left && Current==caller);
        Check(!p.Frames[^1].Seats[0].Folded && p.Frames[^1].Seats[0].Chips==0);
        Check(ActAt(caller,Move.Call,start+300002)==null);
        for(int step=0; step<10 && !hand.Settled; step++) Tick(nextStep);
        Check(hand.Settled && publicFrame.Showdown);
        var row=QuickRows().Single(e=>e.Visit==p.Visit);
        Check(row.Status==BuyInStatus.AwayExpired && row.CashOut==p.Frames[^1].Seats[0].Chips);
        Check(QuickRows().Sum(e=>e.Net)==0);
        Console.WriteLine("PASS expiry releases seat immediately, retains all-in showdown and original ledger owner");
    }

    public static void Main()
    {
        string folder=Path.Combine(Environment.CurrentDirectory,"clock-"+RequestId());
        var data=Path.Combine(folder,"data");
        Directory.CreateDirectory(data);
        using var profits=new RoomProfitStore(19731,data,Path.Combine(folder,"board"));
        using var tables=new QuickStore(data);
        int sequence=123450;
        Room Start(bool enabled=false)
        {
            var saved=new SavedTable{Code=(++sequence).ToString(),Name="Clock",Capacity=2,SmallBlind=5,AutoAway=enabled};
            var room=new Room(saved,tables,profits,()=>{});
            foreach(var name in new[]{"Alex","Max"})
                Check(room.QuickJoin(Client(),new RoomCommand{Op="quickSit",Id=RequestId(),Nick=name,
                    Code=saved.Code,TableRevision=saved.Revision,SmallBlind=5,BuyIn=600},RequestId(),1000)==null);
            Check(room.Current!=null);
            return room;
        }
        Start(true).TestDeadline();
        Start().TestEpisodes();
        Start().TestDrop(true);
        Start().TestDrop(false);
        Start().TestAcrossHands();
        Start().TestAllIn();
    }
}
