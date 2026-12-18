using System;
using System.Linq;
using Holdem;

// Independent regression runner. The main executable does not ship the fixed decks or test inputs.
static class CoreChecks
{
    static void Require(bool ok, string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    static int[] Parse(string faces)
    {
        return faces.Split(' ').Select(s => "shcd".IndexOf(s[1]) * 13 + "23456789TJQKA".IndexOf(s[0])).ToArray();
    }

    static int[] StartWith(string faces)
    {
        var start = Parse(faces);
        return start.Concat(Enumerable.Range(0, 52).Except(start)).ToArray();
    }

    static int Rank(string faces)
    {
        var cards = Parse(faces);
        return Evaluator.Score(cards, cards.Length);
    }

    static void Rankings()
    {
        Require(Rank("Ah 2d 3c 4s 5h") < Rank("2h 3s 4d 5s 6h"), "wheel");
        Require(Rank("Ah 2h 3h 4h 5h") > Rank("Ad Ah Ac As 3d"), "straight flush");
        Require(Rank("Qh Qc Ad 9h 8c") > Rank("Qs Qd Ks 9h 8c"), "kicker");
        Require(Evaluator.Difference(Rank("Kd Qc Jd Tc 7h"),Rank("Kh Jd Tc 7h 6h")) == "第2张 Q 胜 J", "second high card");
        Require(Evaluator.Difference(Rank("As Ah Ks Kh Qd"),Rank("Ac Ad Kc Kd Js")) == "踢脚牌 Q 胜 J", "two pair kicker");
        Require(Evaluator.Difference(Rank("As 2s 3d 4c 5s"),Rank("Ad 2s 3c 4c 5s")).Contains("平分"), "tie explanation");
        Require(Rank("Ts 9d 8c 7s 6s 5s Ah") == Rank("Tc 9c 8d 7d 6h"), "highest straight");
        Require(Rank("Jh Js Ac Jd Ad Ah 2d") == Rank("As Ad Ah Jh Jc"), "two trips");
        Require(Rank("Ah Ac Kh Kd Qs Qc 2d") == Rank("Ah Ad Kh Ks Qd"), "three pairs");
        Require(Rank("Ad Jd 8d 5d 4d 3c 2d") == Rank("Ad Jd 8d 5d 4d"), "flush kickers");
        Require(Rank("Ad Jd 8d 5d 4d 3d 2d") == Rank("As 2s 3s 4s 5s"), "wheel straight flush");
        Require(Rank("Ts Js Qs Ks As 2d 4c") == Rank("Th Jh Qh Kh Ah 3s 9c"), "shared board");
        // Exhaust all 2,598,960 combinations and compare the known class totals.
        var totals = new int[9];
        var cards = new int[5];
        for (int a = 0; a < 48; a++)
        for (int b = a + 1; b < 49; b++)
        for (int c = b + 1; c < 50; c++)
        for (int d = c + 1; d < 51; d++)
        for (int e = d + 1; e < 52; e++)
        {
            cards[0] = a; cards[1] = b; cards[2] = c; cards[3] = d; cards[4] = e;
            totals[(int)Evaluator.Type(Evaluator.Score(cards, 5))]++;
        }
        Require(totals.SequenceEqual(new[] {1302540,1098240,123552,54912,10200,5108,3744,624,40}), "five-card frequencies");
        // Independently compare seven-card scores against all 21 five-card choices.
        var rng = new Random(901);
        for (int i = 0; i < 25000; i++)
        {
            var sample = Cards.Shuffle(rng);
            int best = 0;
            for (int a = 0; a < 6; a++)
            for (int b = a + 1; b < 7; b++)
            {
                int n = 0;
                for (int j = 0; j < 7; j++) if (j != a && j != b) cards[n++] = sample[j];
                best = Math.Max(best, Evaluator.Score(cards, 5));
            }
            Require(best == Evaluator.Score(sample, 7), "best of 7");
            var display = Evaluator.BestFive(sample[5], sample[6], sample.Take(5).ToArray());
            Require(best == Evaluator.Score(display, 5), "best five display");
        }
        Console.WriteLine("PASS 2,598,960 five-card and 25,000 seven-card checks");
    }

    static void Pots()
    {
        var result = Settlement.Calculate(0, new[] {40,100,150}, new bool[3], new[] {99,88,77});
        Require(result.Won.SequenceEqual(new[] {120,120,0}) && result.Refunded[2] == 50, "side pot");
        result = Settlement.Calculate(1, new[] {1,2,10,10}, new[] {true,true,false,false}, new[] {99,99,1,1});
        Require(result.Pots.Length == 1 && result.Won.SequenceEqual(new[] {0,0,12,11}), "odd chips / folded seats");
        result = Settlement.Calculate(2, new[] {50,20,50,50,50}, new[] {false,false,false,false,true}, new[] {50,99,50,50,100});
        Require(result.Pots.Length == 2 && result.Won.SequenceEqual(new[] {40,100,40,40,0}), "multiple winners");
    }

    static void Play(Hand hand, int who, Move move, int amount = 0)
    {
        Require(hand.Actor == who && hand.Act(who, new Decision(move,amount)), "expected " + who + " " + move + " " + amount);
    }

    static void WinnerHighlights()
    {
        // A shared straight can be made with interchangeable hole cards. Prefer the board
        // for both winners and assign the odd chip to the first winner left of the button.
        var tied = new Hand(new[] {100,100,100}, 0,
            StartWith("3s Ac Tc 7s Ks 2c 4s As Kd Qh 2d Js 5h Th"));
        Play(tied,0,Move.Call); Play(tied,1,Move.Fold); Play(tied,2,Move.Check);
        for (int street = 1; street <= 3; street++)
        {
            Require(tied.Advance(), "split-pot street");
            Play(tied,2,Move.Check); Play(tied,0,Move.Check);
        }
        Require(!tied.ViewFor(0).TryGetWinner(0, out _), "no early winner");
        Require(!tied.ViewFor(0).TryGetShowdownCategory(0, out _), "no early result labels");
        Require(tied.Advance() && tied.Settled, "split-pot settlement");
        var view = tied.ViewFor(0);
        foreach (int i in new[] {0,2})
        {
            Require(view.TryGetWinner(i, out var winner) && winner.Category == "顺子" &&
                winner.BestFive.SequenceEqual(view.Board), "play the board for shared straight");
            Require(winner.Net == (i == 0 ? 2 : 3), "split odd chip reflected in net");
        }
        Require(!view.TryGetWinner(1, out _) && !view.TryGetWinner(-1, out _) &&
            !view.TryGetWinner(3, out _), "no winner for folded or absent seats");
        Require(!tied.ViewFor(1).TryGetShowdownCategory(1, out _) && !view.TryGetShowdownCategory(3, out _),
            "no category for a folded player, even in their own view");
        Require(Evaluator.CategoryName(Rank("As Ks Qs Js Ts")) == "皇家同花顺" &&
            Evaluator.CategoryName(Rank("Ks Qs Js Ts 9s")) == "同花顺", "straight flush captions");

        // Main-pot winner holds a full house. The second-best player wins a side pot
        // with trips. Varying the main contribution takes that player's net through zero.
        foreach (int stack in new[] {40,50,90})
        {
            var hand = new Hand(new[] {stack,100,150}, 0,
                StartWith("2h Qh As 3h Js Ac 4d Ah Kd 3c 5c 3s 6s 9d"));
            Play(hand,0,Move.Raise,stack);
            Play(hand,1,Move.Call);
            Play(hand,2,Move.Raise,150);
            Play(hand,1,Move.Call);
            while (!hand.Settled) Require(hand.Advance(), "run out layered pots");
            view = hand.ViewFor(0);
            Require(view.TryGetWinner(0, out var main) && main.Category == "葫芦" && main.Net == 2 * stack &&
                main.BestFive.OrderBy(c=>c).SequenceEqual(Parse("As Ac Ah 3c 3s").OrderBy(c=>c)), "main winner");
            Require(view.TryGetWinner(1, out var side) && side.Category == "三条" && side.Net == 100 - 2 * stack &&
                side.BestFive.OrderBy(c=>c).SequenceEqual(Parse("3h 3c 3s Ah Kd").OrderBy(c=>c)), "side winner");
            Require(view.Seats[2].Refund == 50 && !view.TryGetWinner(2, out _), "refund alone is not a win");
            Require(view.TryGetShowdownCategory(2, out var other) && other == "一对" && view.Seats[2].Net == -100,
                "a shown hand with only a refund is still a loss");
        }
        Console.WriteLine("PASS per-seat winner cards, shared board, odd chips, refunds and signed side-pot net");
    }

    static void NetworkViews()
    {
        Require(RoomProtocol.WebServerAddress(new Uri("http://192.168.1.20/play/index.html"))=="http://192.168.1.20:18788" &&
            RoomProtocol.WebServerAddress(new Uri("http://127.0.0.1:18763/"))=="http://127.0.0.1:18763" &&
            RoomProtocol.WebServerAddress(new Uri("https://room.example/play/"))=="https://room.example",
            "PC, IIS and bundled WebGL use the expected room endpoint");
        Require(RoomProtocol.ParseAddress("192.168.1.20", out string ws, out _) &&
            ws == "ws://192.168.1.20:18788/ws", "bare LAN address");
        Require(RoomProtocol.ParseAddress("192.168.1.20:8080", out ws, out _) &&
            ws == "ws://192.168.1.20:8080/ws", "explicit server port overrides the default");
        Require(RoomProtocol.ParseAddress("https://table.example:9443/#/room/126583", out ws, out string code) &&
            ws == "wss://table.example:9443/ws" && code == "126583", "secure invite parsing");
        Require(RoomProtocol.ParseAddress("wss://table.example/ws", out ws, out _) &&
            ws == "wss://table.example:443/ws", "native TLS endpoint");
        Require(RoomProtocol.ParseAddress("203.0.113.10:443", out ws, out _) &&
            ws == "wss://203.0.113.10:443/ws", "cloud IP with standard TLS port");
        Require(RoomProtocol.ParseAddress("table.example:80/#/room/126583", out ws, out code) &&
            ws == "ws://table.example:80/ws" && code == "126583", "explicit HTTP port on invite");
        foreach (var bad in new[]{"", "file:///bad", "ws://name:pw@host", "http://x/?pin=1234", "bad host", "https://h/#/room/abc"})
            Require(!RoomProtocol.ParseAddress(bad,out _,out _),"malformed room link");

        Require(RoomProtocol.ValidPin("0023") && !RoomProtocol.ValidPin("12345") &&
            !RoomProtocol.ValidPin("123") && !RoomProtocol.ValidPin("1a23"), "four numeric digits");
        Require(RoomProtocol.ValidName("江南小雨") && RoomProtocol.ValidName("小A") &&
            !RoomProtocol.ValidName("<tag>") && !RoomProtocol.ValidName("六个字的昵称"), "mixed Chinese and English names");
        for (int n = RoomProtocol.MinSeats; n <= RoomProtocol.MaxSeats; n++)
        {
            int[] chips = Enumerable.Range(1,n).Select(i=>i*100).ToArray();
            var h = new Hand(chips, n-1, Cards.Shuffle(new Random(467+n)));
            while (true)
            {
                var reference = h.ViewFor(0);
                for (int i=0; i<n; ++i)
                {
                    var mine = h.RelativeViewFor(i);
                    Require(mine.Seats[0].Visible && mine.PlayerName(0)==reference.PlayerName(i) &&
                        mine.Button==(reference.Button+n-i)%n && mine.Big==(reference.Big+n-i)%n &&
                        mine.Small==(reference.Small+n-i)%n && mine.YourTurn==(reference.Actor==i), "relative seats");
                    if (!h.Settled && !mine.AllInRevealed)
                        Require(mine.Seats.Count(s=>s.Visible)==1,"no remote hole cards during betting");
                    if (mine.AllInRevealed)
                        Require(mine.Actor==-1 && mine.Seats.All(s=>s.Visible), "everyone sees all live all-ins");
                    for (int j=0; j<n; j++)
                        Require(mine.Seats[j].Net==reference.Seats[(i+j)%n].Net && mine.StartingSeat(j)==(i+j)%n,
                            "relative balances and voices");
                    for (int k=0; k<reference.Pots.Length; ++k)
                        Require(mine.Pots[k].Winners.SequenceEqual(reference.Pots[k].Winners.Select(w=>(w+n-i)%n)) &&
                            mine.Pots[k].Shares.SequenceEqual(reference.Pots[k].Shares), "relative side pots");
                }
                if (h.Settled) break;
                if (h.Actor<0) Require(h.Advance(),"room street");
                else
                {
                    var v=h.ViewFor(h.Actor);
                    Require(h.Act(h.Actor, v.CanRaise ? Decision.Aggressive(v,v.MaxTo) : Decision.Passive(v)),"room all-in");
                }
            }
        }
        Console.WriteLine("PASS LAN and cloud links, private seat rotation and side pots for 2-9 players");
    }

    static void VoluntaryExits()
    {
        var rng = new Random(4176);
        var h = new Hand(new[] {100,100,100}, 0, Cards.Shuffle(rng));
        var prior = h.ViewFor(0);
        Require(h.FoldForExit(1) && h.Actor == 0 && !h.FoldForExit(1), "immediate off-turn fold");
        var now = h.ViewFor(0);
        var cue = HandCue.From(prior,now);
        Require(cue.Speaker==1 && cue.Voice==Announcement.Fold && now.Seats[1].Paid==5 &&
                now.Seats[1].Folded && !now.Seats[1].Visible && !prior.Seats[1].Folded, "correct seat, no leaked cards");
        Require(h.FoldForExit(2) && !h.FoldForExit(0) && h.Advance() && h.Settled, "last survivor");
        Require(h.ViewFor(0).Seats[0].Award==15 && !h.FoldForExit(0), "unpaid winner receives abandoned blinds");
        h = new Hand(new[] {40,100,100},0,Cards.Shuffle(rng));
        Play(h,0,Move.Raise,40); Play(h,1,Move.Raise,100); Play(h,2,Move.Call);
        Require(h.Advance() && h.ViewFor(0).AllInRevealed,"all-in before exit");
        Require(h.FoldForExit(2) && h.FoldForExit(1) && h.Advance() && h.Settled,"forfeit after cards opened");
        Require(h.ViewFor(0).Seats[0].Chips==240,"abandoned side pot has a winner");
        for(int n=2;n<=9;n++)
        for(int run=0;run<100;run++)
        {
            var stacks=Enumerable.Range(0,n).Select(i=>rng.Next(1,250)).ToArray();
            h=new Hand(stacks,rng.Next(n),Cards.Shuffle(rng));
            for(int step=0;!h.Settled;step++)
            {
                Require(step<200,"exit sequence stalled");
                if (rng.Next(3)==0 && h.FoldForExit(rng.Next(n))) continue;
                if (h.Actor<0) { Require(h.Advance(),"advance after exit"); continue; }
                var view=h.ViewFor(h.Actor);
                Play(h,h.Actor,view.CallCost>0?Move.Call:Move.Check);
            }
            var result=h.ViewFor(0);
            Require(result.Seats.Sum(s=>s.Chips)==stacks.Sum() &&
                result.Seats.Where(s=>s.Folded).All(s=>s.Award==0),"exits conserve pot and folded shares");
        }
        Console.WriteLine("PASS off-turn departure, folded blinds, abandoned side pots and 800 exit sequences");
    }

    static void RaisePresets()
    {
        var h = new Hand(new[] { 1000, 1000, 1000 }, 0, Cards.Shuffle(new Random(73)));
        var v = h.ViewFor(0);
        Require(v.TryRaiseMultiple(2, out int two) && two == 20 && v.TryRaiseMultiple(3, out int three) &&
            three == 30 && !v.TryRaiseMultiple(4, out _), "multipliers from big blind");
        Play(h, 0, Move.Raise, 30);
        Play(h, 1, Move.Call);
        v = h.ViewFor(2);
        Require(v.TryRaiseMultiple(2, out two) && two == 60 && v.PayTo(two) == 50 &&
            v.TryRaiseMultiple(3, out three) && three == 90 && v.PayTo(three) == 80, "raise-to vs extra payment");
        Play(h, 2, Move.Call);
        Require(h.Advance(), "flop preset");
        v = h.ViewFor(1);
        Require(v.Price == 0 && v.TryRaiseMultiple(2, out two) && two == 20 &&
            v.TryRaiseMultiple(3, out three) && three == 30, "unopened street uses big blind");
        Play(h, 1, Move.Bet, 37);
        v = h.ViewFor(2);
        Require(v.TryRaiseMultiple(3, out three) && three == 111, "exact non-round bet");
        v.Seats[2].Chips = 74;
        Require(v.TryRaiseMultiple(2, out two) && two == v.MaxTo && !v.TryRaiseMultiple(3, out _),
            "exact stack allowed but oversize multiple disabled");
        v.CanRaise = false;
        Require(!v.TryRaiseMultiple(2, out _), "closed betting cannot be reopened by shortcut");
        Console.WriteLine("PASS 2x / 3x total, big blind fallback, exact and short stacks");
    }

    static void Applause()
    {
        // Ending stack includes both payouts and uncalled bets returned to this seat.
        var v = new TableView { Settled = true, Seats = new Seat[2] };
        v.Seats[0] = new Seat { Paid = 10, Award = 20, Chips = 20 };
        Require(HandCue.Victory(v) == WinSound.Applause, "short-stack all-in win");
        Require(HandCue.Victory(v, replay:true) == WinSound.Win, "no applause in replay");
        v.Seats[0] = new Seat { Paid = 1000, Award = 20, Refund = 990, Chips = 1010 };
        Require(HandCue.Victory(v) == WinSound.Applause, "uncalled part of a profitable all-in");
        v.Seats[0] = new Seat { Paid = 600, Award = 899, Chips = 1299 };
        Require(HandCue.Victory(v) == WinSound.Win, "gross pot is not net profit");
        v.Seats[0].Award++; v.Seats[0].Chips++;
        Require(HandCue.Victory(v) == WinSound.Applause, "30 big blinds is inclusive");
        v.Seats[0] = new Seat { Paid = 600, Award = 500, Refund = 100, Chips = 600 };
        Require(HandCue.Victory(v) == WinSound.None, "break-even split");
        v.Seats[0] = new Seat { Paid = 600, Award = 500, Chips = 500 };
        Require(HandCue.Victory(v) == WinSound.None, "net loss despite side-pot award");
        v.Seats[0] = new Seat { Paid = 600, Refund = 600, Chips = 600 };
        Require(HandCue.Victory(v) == WinSound.None, "refund only");
        v.Seats[1] = new Seat { Paid = 500, Award = 1000, Chips = 1000 };
        Require(HandCue.Victory(v) == WinSound.None, "another player wins");
        v.Seats[0] = v.Seats[1];
        Require(HandCue.Victory(v) == WinSound.Applause, "both conditions trigger one sound");
        v.Settled = false;
        Require(HandCue.Victory(v) == WinSound.None, "no celebration before payout");
        Console.WriteLine("PASS applause for profitable all-ins or 30BB net, no refunds, losses, observers or replay");
    }

    static void AllInReveal()
    {
        // The blind positions are fixed, so the same test covers preflop, flop and turn shoves.
        for (int street=0; street<3; street++)
        {
            var h = new Hand(new[] {200,100}, 0, Enumerable.Range(0,52).ToArray());
            for (int i=0; i<street; i++)
            {
                while (h.Actor>=0) Play(h,h.Actor,h.ViewFor(h.Actor).CallCost>0?Move.Call:Move.Check);
                Require(h.Advance() && !h.ViewFor(0).AllInRevealed,"normal street stays private");
            }
            if (street==0) Play(h,0,Move.Call);
            Play(h,1,street==0?Move.Raise:Move.Bet,street==0?100:90);
            Require(!h.Advance() && !h.ViewFor(0).Seats[1].Visible, "covering player still has a choice");
            Play(h,0,Move.Call);
            var paid=h.ViewFor(0);
            Require(paid.CollectBets && !paid.Seats[1].Visible && h.Advance(),"sweep with hole cards covered");
            var revealed=h.ViewFor(0);
            Require(revealed.AllInRevealed && !revealed.Settled && revealed.Seats.All(s=>s.Visible) &&
                    !revealed.CollectBets && revealed.Board.SequenceEqual(paid.Board) &&
                    !paid.Seats[1].Visible && revealed.Pot==200 && revealed.Seats[0].Chips==100,
                    "standalone reveal with no new board card or payment");
            Require(HandCue.From(paid,revealed).Reveal && !HandCue.From(paid,revealed).Deal &&
                    !revealed.TryGetWinner(0,out _), "one reveal cue without early outcome");
            while(!h.Settled)
            {
                var prior=h.ViewFor(0);
                Require(h.Advance(),"complete after reveal");
                var next=h.ViewFor(0);
                Require(next.AllInRevealed && next.Seats.All(s=>s.Visible) && next.Actor==-1 &&
                        !HandCue.From(prior,next).Reveal && !next.NeedsShowdownFlip &&
                        (next.Settled || next.Board.Length>prior.Board.Length),"no repeated reveal or decisions");
            }
            Require(h.ViewFor(0).Board.SequenceEqual(new[]{5,6,7,9,11}),"reveal never burns a card");
        }
        var rng=new Random(281);
        var side=new Hand(new[]{40,200,200},0,Cards.Shuffle(rng));
        Play(side,0,Move.Raise,40); Play(side,1,Move.Call); Play(side,2,Move.Call);
        Require(side.Advance() && side.Actor==1 && side.ViewFor(1).Seats.Count(s=>s.Visible)==1,
                "two deep stacks can bet into a side pot");
        Play(side,1,Move.Bet,160);
        Require(!side.Advance() && !side.ViewFor(2).Seats[0].Visible,"no leak while facing side-pot shove");
        Play(side,2,Move.Call);
        Require(side.Advance() && side.ViewFor(0).Board.Length==3 && side.ViewFor(0).Seats.All(s=>s.Visible),
                "show all side-pot contestants together");
        while (!side.Settled) Require(side.Advance(),"side-pot runout");
        Require(side.ViewFor(0).Pots.Length==2 && side.ViewFor(0).Seats.Sum(s=>s.Chips)==440,"side-pot settlement");

        var blinds=new Hand(new[]{5,10},0,Cards.Shuffle(rng));
        Require(blinds.Actor<0 && blinds.Advance() && blinds.ViewFor(0).AllInRevealed &&
                blinds.ViewFor(0).Board.Length==0, "short blinds show before flop");
        var walk=new Hand(new[]{100,100},0,Cards.Shuffle(rng));
        Play(walk,0,Move.Raise,100); Play(walk,1,Move.Fold);
        Require(walk.Advance() && walk.Settled && !walk.ViewFor(1).Seats[0].Visible &&
                !walk.ViewFor(1).AllInRevealed, "uncontested all-in stays private");
        Console.WriteLine("PASS all-in exposure before flop/turn/river, covering call, side pots, blinds and uncontested privacy");
    }

    static void Rules()
    {
        var rng = new Random(45);
        var h = new Hand(new[] {100,100},0,Cards.Shuffle(rng));
        Require(h.Actor == 0 && h.ViewFor(0).CallCost == 5, "heads up blinds");
        Require(!h.Act(1,new Decision(Move.Check)) && !h.Act(0,new Decision(Move.Check)), "invalid action");
        Play(h,0,Move.Call);
        Play(h,1,Move.Check);
        Require(h.Advance() && h.Actor == 1, "heads up postflop");

        h = new Hand(new[] {200,40,200,200},1,Cards.Shuffle(rng));
        Require(!h.Act(0,new Decision(Move.Raise,19)) && !h.Act(0,new Decision(Move.Raise,201)), "raise bounds");
        Play(h,0,Move.Raise,30); Play(h,1,Move.Raise,40);
        Require(h.ViewFor(2).MinTo == 60, "unchanged full raise increment");
        Play(h,2,Move.Call); Play(h,3,Move.Fold);
        Require(!h.ViewFor(0).CanRaise && !h.Act(0,new Decision(Move.Raise,60)), "short all-in reopens");

        h = new Hand(new[] {200,40,50,200,200},2,Cards.Shuffle(rng));
        Play(h,0,Move.Raise,30); Play(h,1,Move.Raise,40); Play(h,2,Move.Raise,50);
        Play(h,3,Move.Call); Play(h,4,Move.Fold);
        Require(h.ViewFor(0).CanRaise && h.ViewFor(0).MinTo == 70, "cumulative short all-ins");
        Play(h,0,Move.Raise,70); Play(h,3,Move.Fold);
        while (!h.Settled) Require(h.Advance(), "no betting against all-in");
        Require(h.ViewFor(0).Seats[0].Refund == 20, "unmatched overbet");

        h = new Hand(new[] {1,3,2},0,Cards.Shuffle(rng));
        Require(h.ViewFor(0).CallCost == 1 && !h.ViewFor(0).CanRaise, "short blind");
        Play(h,0,Move.Call);
        while (!h.Settled) Require(h.Advance(), "runout");
        Require(h.ViewFor(0).Seats[1].Refund == 1, "short blind refund");
        Console.WriteLine("PASS blind rotation, betting rights, all-ins, odd chips and side pots");
    }

    static void DesignHand(Move choice)
    {
        // Design example 12. Ordered deck contains two rounds of hole cards followed by burns and board.
        var h = new Hand(new[] {1000,1000,1000,1000},0,
            StartWith("3s Kc Js As 7d Qd 4c Qs 3c Qh 8c 5s 6h 2d 7c 9h"));
        Play(h,3,Move.Call); Play(h,0,Move.Call); Play(h,1,Move.Call);
        Require(!h.ViewFor(0).CollectBets, "big blind has not responded");
        Play(h,2,Move.Check);
        Require(h.ViewFor(0).CollectBets && h.ViewFor(0).Board.Length == 0, "collect all blinds before flop");
        Require(h.Advance() && h.ViewFor(0).Pot == 40, "flop");
        Play(h,1,Move.Check); Play(h,2,Move.Bet,30); Play(h,3,Move.Fold); Play(h,0,Move.Call); Play(h,1,Move.Fold);
        Require(h.ViewFor(0).CollectBets && h.ViewFor(0).Board.Length == 3, "collect before turn");
        Require(h.Advance(), "turn");
        Play(h,2,Move.Check); Play(h,0,Move.Check);
        Require(!h.ViewFor(0).CollectBets, "no extra sweep for a checked street");
        Require(h.Advance(), "river");
        Play(h,2,Move.Bet,50);
        var before = h.ViewFor(0);
        Require(before.Pot == 150 && before.CallCost == 50 && before.MinTo == 100 && before.MaxTo == 960, "river cost");
        Require(before.RiverPrice().EndsWith("25%"), "river price");
        before.Seats[0].Chips = 20;
        Require(before.RiverPrice() == "", "no bad odds on short call");
        before.Seats[0].Chips = 960;
        Require(before.Board.SequenceEqual(Parse("Qh 8c 5s 2d 9h")), "burns/board");
        Require(before.Seats[0].Chips == 960 && !before.Seats[2].Visible, "no peek");
        Play(h,0,choice,choice == Move.Raise ? 150 : 0);
        if (choice == Move.Raise) Play(h,2,Move.Call);
        Require(h.ViewFor(0).CollectBets && h.ViewFor(0).Board.Length == 5, "river bets before award");
        Require(h.Advance() && h.Settled && !h.Advance(), "single settlement");
        var outcome = h.ViewFor(0);
        Require(!outcome.CollectBets, "settlement cannot re-collect");
        Require(outcome.Seats[0].Net == (choice == Move.Fold ? -40 : choice == Move.Call ? 110 : 210), "design hand net");
        Require(outcome.Pot == (choice == Move.Fold ? 100 : choice == Move.Call ? 200 : 400), "design pot");
        Require(outcome.ShowdownReason() == (choice == Move.Fold ? "" : "踢脚牌 A 胜 K"), "design hand explanation");
        Require(!outcome.Seats[1].Visible && outcome.Seats[2].Visible == (choice != Move.Fold), "showdown privacy");
        Require(!before.Seats[2].Visible && before.Seats[0].Chips == 960, "history immutability");
        if (choice == Move.Fold)
        {
            Require(outcome.Seats[2].Refund == 50, "unmatched river bet");
            foreach (var perspective in new[] {outcome, h.ViewFor(2)})
                Require(perspective.TryGetWinner(2, out var sole) && sole.BestFive.Length == 0 &&
                    sole.Category == "未摊牌" && sole.Net == 60, "uncontested award with refund and no reveal");
        }
        else
        {
            Require(outcome.TryGetWinner(0, out var winner) && winner.Category == "一对" &&
                winner.BestFive.OrderBy(c=>c).SequenceEqual(Parse("Qh Qs As 9h 8c").OrderBy(c=>c)), "winning kicker");
        }
    }

    static void Simulate()
    {
        var rng = new Random(126);
        var bot = new Opponent(new Random(928), 16);
        int actions = 0, showdowns = 0, splits = 0;
        for (int hand = 0; hand < 10000; hand++)
        {
            int count = 2 + hand % 8;
            var stacks = Enumerable.Range(0,count).Select(i => rng.Next(1, hand % 3 == 0 ? 45 : 1600)).ToArray();
            int total = stacks.Sum();
            var h = new Hand(stacks,rng.Next(count),Cards.Shuffle(rng));
            int step = 0;
            while (!h.Settled)
            {
                Require(++step <= 400, "action loop");
                if (h.Actor < 0) { Require(h.Advance(),"stuck"); continue; }
                var v = h.ViewFor(h.Actor);
                foreach (int multiplier in new[] {2,3})
                {
                    int desired = (v.Price == 0 ? Hand.BigBlind : v.Price) * multiplier;
                    bool valid = v.TryRaiseMultiple(multiplier, out int preset);
                    Require(valid == (v.CanRaise && desired >= v.MinTo && desired <= v.MaxTo) &&
                        (!valid || (preset == desired && v.PayTo(preset) <= v.Seats[v.Actor].Chips)), "legal preset");
                }
                Require(v.Seats.Sum(s => s.Chips) + v.Pot == total && v.Seats.All(s => s.Chips >= 0), "live chip conservation");
                Require(v.Seats.Count(s => s.Visible) == 1 && v.Seats[v.Actor].InPlay, "actor privacy");
                Decision choice;
                if (hand % 2 == 0) choice = bot.Choose(v);
                else if (v.CanRaise && rng.Next(4) == 0)
                    choice = Decision.Aggressive(v, rng.Next(2) == 0 ? v.MaxTo : rng.Next(v.MinTo,v.MaxTo+1));
                else choice = v.CallCost > 0 && rng.Next(4) == 0 ? new Decision(Move.Fold) : Decision.Passive(v);
                Require(h.Act(v.Actor,choice), "legal action rejected");
                actions++;
            }
            var end = h.ViewFor(0);
            var seen = end.Board.Concat(end.Seats.Where(p => p.Visible).SelectMany(p => new[] {p.First,p.Second})).ToList();
            Require(seen.Count == seen.Distinct().Count(), "duplicate card");
            Require(end.Seats.Sum(s => s.Chips) == total && end.Seats.All(s => s.Chips >= 0), "final conservation");
            Require(end.Pot == end.Pots.Sum(p => p.Amount) && end.Seats.Sum(s => s.Net) == 0, "prize accounting");
            Require(end.Seats.All(s => !s.Folded || s.Award == 0), "folded winner");
            for (int i = 0; i < count; i++)
            {
                bool won = end.TryGetWinner(i, out var winner);
                bool shown = end.TryGetShowdownCategory(i, out string category);
                Require(shown == (end.Showdown && !end.Seats[i].Folded), "only showdown seats get result labels");
                if (shown)
                {
                    var p = end.Seats[i];
                    Require(category == Evaluator.CategoryName(Evaluator.Score(p.First, p.Second, end.Board)) &&
                        p.Net == p.Chips - stacks[i], "every shown hand has its own category and exact net");
                }
                Require(won == end.Pots.Any(p => p.Winners.Contains(i)), "pot membership and winner highlights");
                if (!won) continue;
                var seat = end.Seats[i];
                Require(winner.Net == seat.Chips - stacks[i], "net is stack delta across every pot");
                if (!end.Showdown) Require(winner.BestFive.Length == 0, "no highlights without showdown");
                else
                {
                    Require(winner.BestFive.Distinct().Count() == 5 && winner.BestFive.All(c =>
                        c == seat.First || c == seat.Second || end.Board.Contains(c)), "winner's own five only");
                    Require(Evaluator.Score(winner.BestFive, 5) == Evaluator.Score(seat.First, seat.Second, end.Board),
                        "highlighted hand has winning rank");
                }
            }
            if (end.Showdown) showdowns++;
            if (end.Pots.Length > 1) splits++;
        }
        Console.WriteLine("PASS 10,000 hands: {0} actions, {1} showdowns, {2} multi-pot hands", actions,showdowns,splits);
    }

    static void SoundAndTime()
    {
        var timer = new DecisionClock();
        timer.Reset(3);
        timer.Sample(10.5, true);
        timer.Sample(400.5, false);
        timer.Sample(453.75, true);
        Require(timer.Milliseconds == 60750 && DecisionClock.Format(timer.Milliseconds) == "60 秒", "pause excluded");
        timer.Reset(500);
        timer.Sample(500.25, true);
        Require(timer.Milliseconds == 250 && DecisionClock.Format(timer.Milliseconds) == "0 秒" &&
            DecisionClock.Format(61999) == "61 秒", "whole seconds with per-turn reset");

        var rng = new Random(31);
        var h = new Hand(new[] {100, 250, 250}, 0, Cards.Shuffle(rng));
        var v = h.ViewFor(0);
        Require(HandCue.From(null, v).Deal && HandCue.From(null, v).Chips == ChipSound.Blinds, "blind cue");
        Require(HandCue.From(v, v).Voice == Announcement.None, "repaint should be silent");
        Play(h, 0, Move.Call);
        var now = h.ViewFor(0);
        var cue = HandCue.From(v, now);
        Require(cue.Speaker == 0 && cue.Voice == Announcement.Call && cue.Chips == ChipSound.Small, "human call");
        Play(h, 1, Move.Raise, 50);
        v = h.ViewFor(0);
        cue = HandCue.From(now, v);
        Require(cue.Speaker == 1 && cue.Voice == Announcement.Raise && cue.Chips == ChipSound.Stack, "bot raise");
        Play(h, 2, Move.Fold);
        now = h.ViewFor(0);
        cue = HandCue.From(v, now);
        Require(cue.Voice == Announcement.Fold && cue.Chips == ChipSound.None, "fold without chips");
        Play(h, 0, Move.Call);
        v = h.ViewFor(0);
        h.Advance();
        now = h.ViewFor(0);
        cue = HandCue.From(v, now);
        Require(cue.Deal && cue.Voice == Announcement.None && cue.Chips == ChipSound.None, "deal");
        Play(h, 1, Move.Check);
        v = h.ViewFor(0);
        cue = HandCue.From(now, v);
        Require(cue.Voice == Announcement.Check && cue.Chips == ChipSound.None, "check");
        Play(h, 0, Move.Bet, 25);
        now = h.ViewFor(0);
        Require(HandCue.From(v, now).Voice == Announcement.Bet, "bet");
        Play(h, 1, Move.Raise, 200);
        v = h.ViewFor(0);
        Require(HandCue.From(now, v).Voice == Announcement.Shove, "all-in raise");
        Play(h, 0, Move.Call);
        now = h.ViewFor(0);
        cue = HandCue.From(v, now);
        Require(cue.Voice == Announcement.Shove && cue.Chips == ChipSound.Push, "all-in call");
        // All-in runouts collect just once. Turn and river each expose one more card,
        // then the payout owns its sound without repeating the previous move.
        Require(now.CollectBets && now.Board.Length == 3, "collect the final all-in before the turn");
        Require(h.Advance(), "all-in reveal");
        v = h.ViewFor(0);
        cue = HandCue.From(now, v);
        Require(cue.Reveal && !cue.Deal && cue.Voice == Announcement.None && cue.Chips == ChipSound.None &&
                v.Board.Length == 3 && !v.CollectBets && v.Seats[1].Visible && !v.Seats[2].Visible,
                "turn remaining hands face up before dealing");
        now = v;
        for (int count = 4; count <= 5; count++)
        {
            Require(h.Advance(), "run out");
            v = h.ViewFor(0);
            cue = HandCue.From(now, v);
            Require(cue.Deal && cue.Voice == Announcement.None && cue.Chips == ChipSound.None,
                "isolated single-card reveal");
            Require(!v.CollectBets && v.Board.Length == count && now.Board.SequenceEqual(v.Board.Take(count - 1)),
                "old board stays in place and no repeat sweep");
            Require(v.Seats[1].Visible && !v.Seats[2].Visible && !cue.Reveal, "keep live hands face up, folds hidden");
            now = v;
        }
        Require(h.Advance() && h.Settled, "single settlement after runout");
        v = h.ViewFor(0);
        cue = HandCue.From(now, v);
        Require(!cue.Deal && cue.Voice == Announcement.None && cue.Chips == ChipSound.None, "silent payout entry");
        Require(v.Seats[1].Visible && !v.Seats[2].Visible, "only reveal live showdown hands");
        h = new Hand(new[] {1000,1000,1000}, 1, Cards.Shuffle(rng));
        Require(HandCue.From(v, h.ViewFor(0)).Chips == ChipSound.Blinds, "new hand only posts blinds");
        Console.WriteLine("PASS speech dispatch, stack changes, blind / refund boundaries and elapsed time");
    }

    static void SeatNames()
    {
        // Seed 53 is also the playback fixture: drawing nicknames must not consume the deal RNG.
        var first = new Practice(4, 53);
        var me = first.View.Seats[0];
        Require(me.First == Parse("9c")[0] && me.Second == Parse("9s")[0], "name selection changed deal");
        var another = new Practice(4, 54);
        Require(!first.Record.Names.SequenceEqual(another.Record.Names), "independent table names");

        var old = new HandRecord();
        old.Frames.Add(new TableView { Seats = new Seat[3], Event = "你 小盲 5  ·  晚霞 大盲 10" });
        old.Frames.Add(new TableView { Seats = new Seat[3], Event = "北辰 跟注 10" });
        Require(old.RestoreNames(), "legacy name migration");
        Require(old.Frames[0].Event == old.Last.PlayerName(0) + " 小盲 5  ·  " + old.Last.PlayerName(1) + " 大盲 10", "legacy blinds");
        Require(old.Last.Event == old.Frames[0].PlayerName(2) + " 跟注 10", "legacy action");
        old.Names = new[] { "Jack", "jack", "Rose" };
        Require(!old.RestoreNames(), "invalid duplicate names");
        Console.WriteLine("PASS English roster, original card order and old hand migration");
    }

    static void Sessions()
    {
        foreach (int invalid in new[] {2,10})
        {
            bool rejected = false;
            try { new Practice(invalid, 1); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Require(rejected,"initial count");
        }
        int busts = 0, wins = 0, duels = 0, eliminations = 0, multi = 0;
        // Cover real eliminations. A new table here represents a separate manual restart.
        for (int n = 3; n <= 9; n++)
        for (int seed = 0; seed < 14; seed++)
        {
            var game = new Practice(n, n * 123 + seed);
            Require(!game.NextHand(), "unfinished hand cannot advance");
            string[] names = game.Record.Names;
            Require(names.Length == n && names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == n &&
                names.All(name => name.Length >= 3 && name.Length <= 5 && name.All(c => c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z')),
                "short unique English names");
            for (int number = 1; number <= 100; number++)
            {
                Require(game.Record.Number == number && game.View.Seats.Length == names.Length, "surviving seat count");
                game.Skip();
                while (game.View.YourTurn)
                {
                    game.ToggleMark();
                    Require(game.Marked, "mark");
                    var action = seed % 2 == 1 && game.View.CanRaise
                        ? Decision.Aggressive(game.View, game.View.MaxTo) : Decision.Passive(game.View);
                    Require(game.Play(action), "human action");
                    game.Skip();
                }
                var log = game.Record;
                var last = log.Last;
                Require(last.Settled && last.Seats.Sum(p => p.Chips) == n * Hand.BuyIn, "no chip creation or loss");
                Require(log.Names.SequenceEqual(names), "name changed mid-session");
                Require(log.Frames[0].Event.Contains(names[last.Small] + " 小盲") &&
                        log.Frames[0].Event.Contains(names[last.Big] + " 大盲"), "blind names");
                for (int i = 0; i < log.Frames.Count; i++)
                {
                    var frame = log.Frames[i];
                    for (int seat = 0; seat < names.Length; seat++)
                        Require(frame.PlayerName(seat) == names[seat], "view name");
                    int actor = i == 0 ? -1 : log.Frames[i - 1].Actor;
                    if (actor >= 0)
                    {
                        Require(frame.Event.StartsWith(names[actor] + " ", StringComparison.Ordinal), "wrong action name");
                        var cue = HandCue.From(log.Frames[i - 1], frame);
                        Require(cue.Speaker == actor && cue.VoiceSlot == frame.StartingSeat(actor), "actor vs. original voice");
                    }
                }
                foreach (int index in log.Marks)
                    Require(log.Frames[index].YourTurn && log.Frames[index].Seats.Count(p => p.Visible) == 1, "safe replay");
                var live = Enumerable.Range(0, names.Length).Where(i => last.Seats[i].Chips > 0).ToArray();
                if (live.Length == 1 || last.Seats[0].Chips == 0)
                {
                    if (last.Seats[0].Chips == 0) busts++; else wins++;
                    Require(!last.CanDealAgain && !game.NextHand() && !game.NextHand() && game.Record == log,
                        "final table holds, without automatic buy-in");
                    break;
                }
                eliminations += names.Length - live.Length;
                if (names.Length - live.Length >= 2) multi++;
                Require(last.CanDealAgain && game.NextHand(), "advance on surviving balance");
                var next = game.View;
                Require(next.Seats.Length == live.Length && game.Record.Names.SequenceEqual(live.Select(i => names[i])),
                    "remove empty seats in order");
                for (int i = 0; i < live.Length; i++)
                {
                    Require(next.Seats[i].Chips + next.Seats[i].Paid == last.Seats[live[i]].Chips, "chips carried exactly");
                    Require(next.StartingSeat(i) == last.StartingSeat(live[i]), "stable voice after elimination");
                }
                int anchor = live.Length == 2 ? last.Big : last.Button;
                int after = (anchor + 1) % names.Length;
                while (last.Seats[after].Chips == 0) after = (after + 1) % names.Length;
                if (live.Length == 2)
                {
                    duels++;
                    Require(next.Button == next.Small && live[next.Big] == after, "heads-up button and blind rotation");
                }
                else Require(live[next.Button] == after, "rotate button past busted seats");
                Require(log.Names.SequenceEqual(names) && log.Last == last, "history stays immutable");
                names = game.Record.Names;
            }
        }
        Require(busts > 0 && wins > 0 && duels > 0 && multi > 0, "missing elimination coverage");
        Console.WriteLine($"PASS 3-9 seats, {eliminations} eliminations, {multi} multiple busts, {duels} duels, {busts} exits, {wins} wins");
    }

    public static void Main()
    {
        Rankings();
        Pots();
        WinnerHighlights();
        NetworkViews();
        VoluntaryExits();
        Applause();
        RaisePresets();
        AllInReveal();
        Rules();
        DesignHand(Move.Fold);
        DesignHand(Move.Call);
        DesignHand(Move.Raise);
        Console.WriteLine("PASS design hand 12, all three outcomes and privacy");
        SoundAndTime();
        SeatNames();
        Sessions();
        Simulate();
    }
}
