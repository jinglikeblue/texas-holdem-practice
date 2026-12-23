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

    // Teach with the same legal actions, pot math and private information as live play.
    static void GuidedPractice()
    {
        var lesson = GuidedHand.Deal();
        Require(lesson.Length == 4 && lesson[0].CallCost == 10 && lesson[0].Pot == 15, "lesson blinds");
        Require(lesson[0].CurrentHand() == "高牌 A", "preflop ace high");
        Require(lesson[1].Board.Length == 3 && lesson[1].CurrentHand() == "一对 A" &&
            lesson[1].CallCost == 0 && lesson[1].Pot == 25 && lesson[1].Seats[1].Folded, "flop check");
        Require(lesson[2].Board.Length == 4 && lesson[2].CurrentHand() == "两对 A 和 K" &&
            lesson[2].MinTo == 40 && lesson[2].CallCost == 20 && lesson[2].Pot == 45, "turn raise");
        Require(lesson[3].Board.Length == 5 && lesson[3].Pot == 105 && lesson[3].CallCost == 0, "river check");
        Require(lesson.Take(3).All(v => v.YourTurn && !v.Seats[2].Visible), "private until showdown");
        var final = lesson.Last();
        Require(final.Settled && final.MadeHand(2) == "一对 A" && final.Seats[0].Award == 105 &&
            final.Seats[0].Paid == 50 && final.Seats[0].Net == 55 && final.Seats.Sum(s => s.Net) == 0, "tutorial result");

        var test = new TableView { Seats = new[] { new Seat { First = 12, Second = 25 } }, Board = new int[0] };
        Require(test.CurrentHand() == "一对 A", "pocket pair");
        test.Seats[0].Second = 11;
        Require(test.CurrentHand() == "高牌 A", "two suited cards are not a flush");
        test.Board = Parse("Th Jh Qh Kh Ah");
        Require(test.CurrentHand() == "皇家同花顺", "best five can be the board");
        test.Seats[0].First = Cards.Hidden;
        Require(test.CurrentHand() == "", "redacted pocket");
        for (int i = 0; i < 4; i++)
        {
            var trips = GuidedHand.Trips(i);
            int a = Evaluator.Score(trips.Mine[0], trips.Mine[1], trips.Board);
            int b = Evaluator.Score(trips.Other[0], trips.Other[1], trips.Board);
            Require(Evaluator.Type(a) == Category.Trips && Evaluator.Type(b) == Category.Trips &&
                (i == 3 ? a == b : a > b) && trips.Difference == new[] {0,3,4,-1}[i], "trips comparison");
            Require(trips.Board.Concat(trips.Mine).Concat(trips.Other).Distinct().Count() == 9,
                "independent example without repeated cards");
        }
        Console.WriteLine("PASS four-step tutorial, trips, kickers, shared board, visibility and net payout");
    }

    static void NetworkViews()
    {
        Require(RoomProtocol.PublicPageUrl("http://192.168.1.5:18788/#/room/123456/private") ==
            "http://192.168.1.5:18788/", "home excludes room invitation");
        Require(RoomProtocol.PublicPageUrl("https://example.org/Holdem/index.html?token=private#/room/123456") ==
            "https://example.org/Holdem/", "static homepage preserves the site path only");
        Require(RoomProtocol.PublicPageUrl("file:///tmp/index.html") == null &&
            RoomProtocol.PublicPageUrl("https://user@example.org/") == null, "reject non-public page URLs");
        const string key = "A0123456789BCDEFA0123456789BCDEF";
        Require(RoomProtocol.ParseAddress("http://192.168.1.7:18788/#/room/031729/" + key,
            out string socket, out string room, out string grant) && socket == "ws://192.168.1.7:18788/ws" &&
            room == "031729" && grant == key, "invitation separated from socket address");
        Require(RoomProtocol.ParseInvitation("#/room/031729", out room, out grant) &&
            room == "031729" && grant.Length == 0, "a number alone still needs a PIN");
        foreach (var tail in new[] { "/", "/0123", "/" + key + "0", "/" + key + "/next", "/!" + key.Substring(1) })
            Require(!RoomProtocol.ParseInvitation("#/room/031729" + tail, out _, out _), "invalid room link");
        Require(RoomProtocol.IsWebHome("http://192.168.1.20:18788/") &&
            RoomProtocol.IsWebHome("http://127.0.0.1:18788/") &&
            RoomProtocol.IsWebHome("https://room.example/"), "desktop home link");
        foreach (var bad in new[] { "", "file:///game", "ws://localhost:18788/ws", "http://user@example.com/",
            "http://example.com/?pin=1234", "https://room.example/#/room/672451", "http://example.com/lobby" })
            Require(!RoomProtocol.IsWebHome(bad), "private or invalid desktop link");
        Require(RoomProtocol.WebServerAddress(new Uri("http://192.168.1.20/play/index.html"))=="http://192.168.1.20:18788" &&
            RoomProtocol.WebServerAddress(new Uri("http://127.0.0.1:18763/"))=="http://127.0.0.1:18763" &&
            RoomProtocol.WebServerAddress(new Uri("https://room.example/play/"))=="https://room.example",
            "PC, IIS and bundled WebGL use the expected room endpoint");
        Require(RoomProtocol.ParseAddress(RoomProtocol.LocalAddress, out string local, out _) &&
            RoomProtocol.IsLocalHost(local) && RoomProtocol.IsLocalHost("ws://localhost:18788/ws") &&
            !RoomProtocol.IsLocalHost("wss://localhost:18788/ws") &&
            !RoomProtocol.IsLocalHost("ws://localhost:18888/ws") &&
            !RoomProtocol.IsLocalHost("ws://127.0.0.1.example.com:18788/ws") &&
            !RoomProtocol.IsLocalHost("ws://192.168.1.20:18788/ws"), "only default local endpoint can start LAN");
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
        foreach (string nick in new[]{"长安一夜听雨","WWWWWWWWWWWW","清风RiverAce","清风River_01","001234567890","_Hi_12345_90"})
            Require(RoomProtocol.ValidName(nick) && RoomProtocol.NameUnits(nick) == 12, "full name budget");
        Require(RoomProtocol.ValidName("0") && RoomProtocol.ValidName("_") &&
            RoomProtocol.NameUnits("玩家_007") == 8 && RoomProtocol.NameError("清风River_012").Contains("超出 1 格") &&
            new[]{"A B","A-B","A.B","A,B","=2","玩家!","a\\_","１２","＿"}.All(n=>!RoomProtocol.ValidName(n)),
            "ASCII numeric names and underscores without widening other punctuation");
        Require(!RoomProtocol.ValidName("<tag>") && !RoomProtocol.ValidName("") &&
            RoomProtocol.NameError("七个汉字的昵称").Contains("超出 2 格") &&
            RoomProtocol.NameError("清风RiverAces").Contains("超出 1 格") &&
            RoomProtocol.NameError("ABCDEFGHIJKLM").Contains("超出 1 格"), "weighted name validation");
        var distinct = new HandRecord { Online = true, Names = new[]{"Alex","alex","小林A_01","小林a_01"} };
        distinct.Frames.Add(new TableView { Seats = new Seat[4] });
        Require(distinct.RestoreNames(), "case-sensitive roster and replay");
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

    static void Preset(TableView v, RaisePreset preset, int expected, int pay)
    {
        int amount;
        Require(v.RaisePresetTotal(preset, out amount) == PresetState.Ready &&
            amount == expected && v.PayTo(amount) == pay, "total/payment " + preset + " expected " + expected);
    }

    static void RaisePresets()
    {
        var h = new Hand(new[] { 1000, 1000 }, 0, Cards.Shuffle(new Random(73)));
        var v = h.ViewFor(0);
        Preset(v, RaisePreset.TwoBlinds, 20, 15);
        Preset(v, RaisePreset.ThreeBlinds, 30, 25);
        Require(v.RaisePresetTotal(RaisePreset.Pot, out _) == PresetState.Unavailable, "no pot key on opening");

        h = new Hand(new[] {1000,1000,1000,1000}, 0, Cards.Shuffle(new Random(14)));
        foreach (int actor in new[]{3,0,1}) Play(h, actor, Move.Call);
        v = h.ViewFor(2);
        Require(v.Pot == 40 && v.BlindPresets, "four players limped");
        Preset(v, RaisePreset.TwoBlinds, 20, 10);
        Preset(v, RaisePreset.ThreeBlinds, 30, 20);
        Play(h, 2, Move.Check);
        Require(h.Advance(), "flop preset");
        v = h.ViewFor(1);
        Require(v.Price == 0 && v.Pot == 40 && !v.BlindPresets, "same pot now on flop");
        Preset(v, RaisePreset.ThirdPot, 13, 13);
        Preset(v, RaisePreset.HalfPot, 20, 20);
        Preset(v, RaisePreset.Pot, 40, 40);
        Preset(v, RaisePreset.DoublePot, 80, 80);

        h = new Hand(new[] {1000,1000,1000,1000}, 0, Cards.Shuffle(new Random(12)));
        Play(h, 3, Move.Raise, 30);
        Play(h, 0, Move.Call);
        Play(h, 1, Move.Call);
        v = h.ViewFor(2);
        Require(v.Pot == 100 && v.CallCost == 20 && v.MinTo == 50, "call before sizing");
        Require(v.RaisePresetTotal(RaisePreset.TwoBlinds, out _) == PresetState.Unavailable, "old keyboard shortcut blocked");
        Preset(v, RaisePreset.ThirdPot, 70, 60);
        Preset(v, RaisePreset.HalfPot, 90, 80);
        Preset(v, RaisePreset.Pot, 150, 140);
        Preset(v, RaisePreset.DoublePot, 270, 260);
        v.Seats[v.Actor].Chips = 140;
        Preset(v, RaisePreset.Pot, 150, 140);
        Require(v.RaisePresetTotal(RaisePreset.DoublePot, out int oversized) == PresetState.TooLarge &&
            oversized == 0, "no silent all-in");
        v.Seats[v.Actor].Chips = 990;
        v.Pot = 115; v.Price = 100; v.Increment = 90;
        Require(v.RaisePresetTotal(RaisePreset.ThirdPot, out _) == PresetState.TooSmall, "under minimum disabled");
        Preset(v, RaisePreset.HalfPot, 203, 193);
        v.Street = Street.Flop; v.Pot = 155; v.Price = v.Increment = 30; v.Seats[v.Actor].Round = 0;
        Preset(v, RaisePreset.HalfPot, 123, 123);
        v.Pot = 750; v.Price = 90; v.Increment = 60; v.Seats[v.Actor].Round = 30;
        Preset(v, RaisePreset.HalfPot, 495, 465);
        v.Street = Street.Preflop; v.Price = 15; v.Increment = 10; v.Seats[v.Actor].Round = 10;
        v.Pot = 40;
        Require(!v.BlindPresets, "short all-in switches sizing only");
        v.CanRaise = false;
        Require(v.RaisePresetTotal(RaisePreset.Pot, out _) == PresetState.Unavailable, "no reopening by shortcut");
        v.CanRaise = true; v.Seats[v.Actor].Chips = 15;
        Require(v.MinTo == v.MaxTo && v.RaisePresetTotal(RaisePreset.Pot, out _) == PresetState.Unavailable,
            "only all-in legal");
        Console.WriteLine("PASS big blinds, pot after calling, exact chips, limits and short all-ins");
    }

    // Exact values from the quick-pick and persistent table acceptance cases.
    static void QuickTableChecks()
    {
        var v = new TableView { Street = Street.Flop, Actor = 0, Seats = new Seat[2], Pot = 20,
            Increment = 10, CanRaise = true };
        v.Seats[0].Chips = 1080;
        Require(RoomProtocol.ParseDeskLink("#/table/123456",out var code) && code=="123456" &&
            !RoomProtocol.ParseInvitation("#/table/123456",out _,out _) &&
            !RoomProtocol.ParseDeskLink("#/table/123456/secret",out _) &&
            !RoomProtocol.ParseDeskLink("#/table/12345",out _) &&
            !RoomProtocol.ParseDeskLink("#/room/123456",out _), "only public quick room numbers");
        var editable=new QuickTable{SmallBlind=5,BuyMin=510,BuyMax=840,MinManual=true,MaxManual=true};
        Require(editable.BuyChoices().SequenceEqual(new[]{60,80}) && editable.Accepts(510) && !editable.Accepts(509),"only affordable BB buttons");
        var filled = new[] { RaisePreset.HalfPot, RaisePreset.Pot, RaisePreset.DoublePot, RaisePreset.TriplePot };
        Require(v.RaiseChoices().SequenceEqual(filled), "QWER shifted to visible order");
        Preset(v, filled[0], 10, 10);
        Preset(v, filled[2], 40, 40);
        Preset(v, filled[3], 60, 60);
        v.Seats[0].Chips = 50;
        Require(v.RaiseChoices().SequenceEqual(filled.Take(3)), "no disabled substitute");
        v.Seats[0].Chips = 60;
        Require(v.RaiseChoices().Length == 4, "all-in allowed at exact maximum");
        v.Pot = 29; v.Seats[0].Chips = 50;
        Require(v.RaiseChoices()[0] == RaisePreset.ThirdPot && v.RaiseChoices()[3] == RaisePreset.DoublePot, "round first, preserve high slot");
        v.Pot = 110; v.Price = 100; v.Increment = 90; v.Seats[0].Round = 10; v.Seats[0].Chips = 990;
        Require(v.RaiseChoices().SequenceEqual(filled), "facing a raise");
        Preset(v, filled[3], 700, 690);
        v.CanRaise = false;
        Require(v.RaiseChoices().Length == 0, "no choices without rights");
        var h = new Hand(new[] { 800, 2000 }, 0, Cards.Shuffle(new Random(32)), new[] { "A", "A" }, null, 10, true);
        v = h.ViewFor(0);
        Require(v.MinTo == 40 && v.Pot == 30 && v.Price == 20 && v.BigBlind == 20, "variable blinds");
        Preset(v, RaisePreset.ThreeBlinds, 60, 50);
        Play(h, 0, Move.Raise, 800);
        Require(h.FoldForExit(0) && h.Advance(), "all-in forfeited immediately");
        v = h.ViewFor(0);
        Require(v.Settled && v.Seats[0].Refund == 780 && v.Seats[0].Chips == 780 && v.Seats[1].Chips == 2020,
            "departing overbet returns only uncalled amount");
        // A replacement occupies only the physical slot. The visible stacks
        // include the released wager once and leave ledger inputs unchanged.
        var partial = new TableView { Actor = 1, Pot = 100, Seats = new[] {
            new Seat { Paid = 40, Round = 20, Folded = true },
            new Seat { Paid = 40, Round = 20 }, new Seat { Paid = 20 }
        }};
        var released = new[] { true, false, false };
        var swept = PotLayer.From(partial, released:released).Single();
        Require(swept.Amount == 80 && !swept.Includes(0) && swept.Includes(1) && swept.Includes(2),
            "quick exit removes the old marker without crediting the replacement");
        Require(partial.Layers.Single().Amount == 60 && partial.Seats[0].Round == 20 &&
            PotLayer.From(partial, true, released).Sum(x => x.Amount) == partial.Pot,
            "quick overlay cannot mutate the hand or double-count a sweep");
        var rows = new[] {
            new RoomBuyIn { Owner = 1, Visit = 1, Nick = "A", Amount = 1000, CashOut = 1250 },
            new RoomBuyIn { Owner = 1, Visit = 3, Nick = "B", Amount = 600, CashOut = 420 },
            new RoomBuyIn { Owner = 2, Visit = 2, Nick = "B", Amount = 1000, CashOut = 930 }
        };
        var scores = new RoomScores("123456", 12, rows);
        var first = scores.Players.Single(p => p.Visit == 1);
        Require(scores.Players.Count == 2 && first.Entries.Count == 2 && first.Nick == "B" &&
            first.BuyIn == 1600 && first.CashOut == 1670 && first.Net == 70 && scores.Total.Net == 0,
            "same identity with name changes, distinct identities with same name");
        var export = scores.ToCsv().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split(',')).ToArray();
        Require(export.All(line => line.Length == 20) && export[4][3] == export[5][3] &&
            export[4][19] != export[5][19] && export[5][3] != export[6][3], "owner versus visit CSV");
        Console.WriteLine("PASS 12/23 quick picks, changing blinds, departure refunds, identity ledger +70");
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
                bool blind = v.Street == Street.Preflop && v.Price <= Hand.BigBlind;
                decimal basis = v.Pot + v.CallCost;
                for (int k = 0; k < 6; k++)
                {
                    var kind = (RaisePreset)((int)RaisePreset.TwoBlinds + k);
                    int expected = k < 2 ? Hand.BigBlind * (2 + k) : v.Price +
                        (int)Math.Round(k == 2 ? basis / 3 : k == 3 ? basis / 2 : k == 4 ? basis : basis * 2,
                            MidpointRounding.AwayFromZero);
                    bool legal = v.CanRaise && v.MinTo < v.MaxTo && blind == (k < 2) &&
                        expected >= v.MinTo && expected <= v.MaxTo;
                    bool ready = v.RaisePresetTotal(kind, out int value) == PresetState.Ready;
                    Require(ready == legal && (ready ? value == expected && v.PayTo(value) <= v.Seats[v.Actor].Chips :
                        value == 0), "current street legal preset");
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

    // Use a virtual monotonic clock, including late replies at both boundaries.
    static void LatencyChecks()
    {
        var meter = new RoomLatency();
        Require(meter.Read(0) < 0 && RoomLatency.Label(-1) == "— ms", "no stale readings");
        double[] elapsed = { .4, 1, 79.5, 80, 81, 150, 150.5, 151, 999, 1000, 2999 };
        int[] expected = { 0, 1, 80, 80, 81, 150, 151, 151, 999, 1000, 1000 };
        int[] bars = { 3,3,3,3,2,2,1,1,1,1,1 };
        for (int i=0; i<elapsed.Length; i++)
        {
            double at = i * 7000;
            string key = "p" + i;
            meter.Sent(key, at);
            meter.Reply(key, at + elapsed[i]);
            int value = RoomLatency.Display(meter.Read(at + elapsed[i] + 90));
            Require(value == expected[i] && RoomLatency.Bars(value) == bars[i], "latency tier " + i);
            meter.Reply(key, at + 2000);
            Require(RoomLatency.Display(meter.Read(at + 3000)) == value, "duplicate ignored");
        }
        Require(RoomLatency.Label(0) == "<1 ms" && RoomLatency.Label(999) == "999 ms" &&
            RoomLatency.Label(1000) == "999+ ms", "fixed reading bounds");
        meter.Sent("late",80000);
        Require(meter.Read(82999) > 0 && meter.Read(83000) < 0, "probe timeout");
        meter.Sent("new",87000);
        meter.Reply("late",87010);
        meter.Reply(null,87011);
        Require(meter.Read(87011) < 0, "tag mismatch or unnumbered pong");
        meter.Reply("new",87042);
        Require(meter.Read(102041) == 42 && meter.Read(102042) < 0, "stale age");
        meter.Sent("hidden",110000);
        meter.Invalidate();
        meter.Reply("hidden",110001);
        Require(meter.Read(110002) < 0, "late reply after wake");
        var old = new RoomLatency();
        old.Sent("a", 0); old.Reply(null, 34);
        Require(old.Read(34) == 34, "legacy single");
        old.Sent("b",100); old.Invalidate(); old.Sent("c",200);
        old.Reply(null,202); old.Reply(null,204);
        Require(old.Read(204) < 0, "ambiguous legacy responses");
        old.Sent("d",500); old.Reply(null,521);
        Require(old.Read(522)==21, "legacy recovers on next clean pair");
        Console.WriteLine("PASS room latency thresholds, matching, duplicate, wake, timeout, legacy and stale readings");
    }

    static void SoundAndTime()
    {
        // Display changes at whole second boundaries, with no offset to stored data.
        foreach (int ms in new[] {-1,0,1,999,1000,1999,2000,8999,9000,99000,99400,Int32.MaxValue})
            Require(DecisionClock.DisplaySecond(ms) == 1 + Math.Max(0,ms) / 1000, "action badge second");
        // A displayed countdown must not preempt the server's exact cutoff.
        foreach (int ms in new[] {0,1,999,1000,1001,9999,10000,10001,59000,59999,60000,60001,277000,299999,300000,3600000})
            Require(DecisionClock.RemainingSeconds(ms) == Math.Max(1, (int)Math.Ceiling(ms / 1000d)), "remaining second");
        Require(DecisionClock.MinutesAndSeconds(300) == "05:00" &&
            DecisionClock.MinutesAndSeconds(277) == "04:37" && DecisionClock.MinutesAndSeconds(61) == "01:01" &&
            DecisionClock.MinutesAndSeconds(60) == "01:00" && DecisionClock.MinutesAndSeconds(59) == "00:59" &&
            DecisionClock.MinutesAndSeconds(1) == "00:01", "away clock and leading zeros");
        Require(!RoomProtocol.ForceAllowed(60000) && RoomProtocol.ForceAllowed(60001), "force threshold unchanged");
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
        Require(old.RestoreNames(), "case-sensitive names");
        old.Names[1] = "Jack";
        Require(!old.RestoreNames(), "invalid duplicate names");
        var solo = new Practice(4, 53, playerName:"长安一夜听雨");
        Require(solo.Record.Names[0] == "长安一夜听雨" &&
            solo.Record.StartingSeats.SequenceEqual(new[]{0,2,4,6}), "chosen name and physical solo seats");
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
            Require(names.Length == n && names.Distinct(StringComparer.Ordinal).Count() == n &&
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

    static void RoomAccounting()
    {
        // A fresh stack during one visit adds to that visit. A later visit with
        // the same nickname and seat is a new, independent score.
        var rows = new[] {
            new RoomBuyIn { Visit = 1, Nick = "Jack", Seat = 1, FirstHand = 1, LastHand = 2,
                Amount = 1000, CashOut = 1300, Hands = 2, StartedAt = 1234567890, ClosedAt = 1234567910, Status = BuyInStatus.TableEnded },
            new RoomBuyIn { Visit = 2, Nick = "小雨", Seat = 2, FirstHand = 1, LastHand = 2,
                Amount = 1000, CashOut = 700, Hands = 2, Status = BuyInStatus.Left },
            new RoomBuyIn { Visit = 1, Nick = "Jack", Seat = 1, FirstHand = 3, LastHand = 3,
                Amount = 1000, Balance = 995, Pending = 5 },
            new RoomBuyIn { Visit = 3, Nick = "小雨", Seat = 2, FirstHand = 3, LastHand = 3,
                Amount = 1000, Balance = 990, Pending = 10 }
        };
        var sheet = new RoomScores("123456", 3, rows);
        Require(sheet.Players.Count == 3 && sheet.Total.Entries.Count == 4 && sheet.Total.BuyIn == 4000 &&
            sheet.Total.Net == 0 && sheet.Total.Pending == 15 && sheet.Total.CashOut == 2000, "room totals");
        Require(sheet.Players[0].Net == 300 && sheet.Players[1].Net == -300 &&
            sheet.Players[0].BuyIn == 2000 && sheet.Players[0].Hands == 2 && sheet.Players[2].Net == 0 &&
            sheet.Players[1].DisplayName != sheet.Players[2].DisplayName, "separate visits and multiple stacks");
        string[] lines = sheet.ToCsv().Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
        Require(lines.Length == 9 && lines.All(line => line.Split(',').Length == 19) &&
            lines[2].Contains("1,Jack,在桌,2,2000,1300,995,5,300,2") && lines.Last().Contains("3,小雨,在桌"),
            "score export columns and values");
        string individual = sheet.ToCsv(3);
        Require(individual.Contains("3,小雨,在桌") && !individual.Contains("2,小雨,已离桌") &&
            !individual.Contains("Jack") && individual.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries).Length == 3,
            "individual report excludes all other visits, including the same nickname");
        var longNames = new[] {"WWWWWaaWWWWW", "WWWWWbbWWWWW", "清风RiverAce", "长安一夜听雨", "Alex", "alex", "007", "7", "清风River_01"};
        var records = longNames.Select((name,i) => new RoomBuyIn {
            Visit = i + 1, Nick = name, Seat = i + 1, FirstHand = 1, LastHand = 1, Amount = 1000, Balance = 1000
        }).ToArray();
        var report = new RoomScores("123456", 1, records);
        string full = report.ToCsv();
        Require(report.Players.Count == longNames.Length && longNames.All(name => full.Contains("," + name + ",")),
            "full case-sensitive names in score export");
        Console.WriteLine("PASS room balances, pending bets, full names, same-name visits and 19-column CSV");
    }

    // Spectators cannot inherit a private hand, local action permissions, or applause.
    static void ObserverAndTiming()
    {
        var blind = new Hand(new[]{100,100}, 0, Cards.Shuffle(new Random(735)));
        Require(!blind.FoldForAway(1), "away cannot act out of turn");
        Require(blind.Act(0, new Decision(Move.Call)), "blind call");
        Require(!blind.Act(1, new Decision(Move.Fold)), "manual free fold still illegal");
        Require(blind.FoldForAway(1) && !blind.FoldForAway(1), "away free fold once");
        Require(blind.Advance() && blind.Settled && blind.PublicView().Seats.All(p=>!p.Visible), "uncontested privacy");
        Require(RoomProtocol.Duration(125000)=="00:02:05" && RoomProtocol.Duration(90123000)=="25:02:03", "room time");
        Require(DecisionClock.PulseSeconds(0)==2 && DecisionClock.PulseSeconds(20000)==1.5f &&
            DecisionClock.PulseSeconds(40000)==1 && DecisionClock.PulseSeconds(600000)==1, "pulse curve");
        Require(!RoomProtocol.ForceAllowed(59999) && !RoomProtocol.ForceAllowed(60000) &&
            RoomProtocol.ForceAllowed(60001), "strict one-minute host boundary");
        Require(RoomProtocol.OlderService(new RoomMessage {Protocol=2, Type="error", Message="版本不一致，请更新客户端"}) &&
            RoomProtocol.OlderService(new RoomMessage {Protocol=3, Type="error", Message="版本不一致，请更新客户端"}) &&
            RoomProtocol.OlderService(new RoomMessage {Protocol=4, Type="error", Message="版本不一致，请更新客户端"}) &&
            RoomProtocol.OlderService(new RoomMessage {Protocol=5, Type="error", Message="版本不一致，请更新客户端"}) &&
            !RoomProtocol.OlderService(new RoomMessage {Protocol=6, Type="error", Message="版本不一致，请更新客户端"}) &&
            !RoomProtocol.OlderService(new RoomMessage {Protocol=2, Type="pong"}), "only the legacy mismatch selects fallback");
        var locked = new Hand(new[]{10,10}, 0, Cards.Shuffle(new Random(780)));
        Require(!locked.FoldForAway(1) && locked.Act(0,new Decision(Move.Call)), "all-in blind protected");
        Require(!locked.PublicView().Seats.Any(p=>p.Visible), "no public disclosure before reveal");
        Require(locked.Advance() && locked.PublicView().AllInRevealed && locked.PublicView().Seats.All(p=>p.Visible),
            "both hands public on runout");
        int hands=0;
        for(int seed=1;seed<=150;seed++)
        {
            var game = new Practice(6,seed,true);
            if (!game.View.YourTurn || !game.View.CanRaise) continue;
            game.Play(Decision.Aggressive(game.View,game.View.MaxTo));
            game.Skip();
            if (!game.WillWatch) continue;
            while (game.NextHand())
            {
                Require(!game.View.YourTurn && !game.Play(new Decision(Move.Fold)), "no spectator action");
                game.Skip();
                Require(game.View.Settled && game.View.Seats.Sum(s=>s.Chips)==6000, "watch showdown funds");
                foreach(var frame in game.Record.Frames)
                {
                    Require(frame.Spectating && !frame.YourTurn && !frame.CanRaise && frame.CurrentHand()=="", "public controls");
                    foreach(var p in frame.Seats)
                        Require(p.Visible==(!p.Folded && (frame.Showdown||frame.AllInRevealed)), "watch redaction");
                    Require(HandCue.Victory(frame)==WinSound.None && Enumerable.Range(0, frame.Seats.Length).All(i=>frame.StartingSeat(i)!=0), "no local identity");
                }
                hands++;
                Require(game.Record.Number<5000,"finite AI-only table");
            }
            Require(game.View.FundedCount==1,"AI table plays until last survivor");
        }
        Require(hands>10,"natural post-bust play");
        Console.WriteLine("PASS public view, immediate away fold, room clock, motion and "+hands+" spectator hands");
    }

    // The layout and the service share physical seats and the same tier boundaries.
    static void RoomAndPotChecks()
    {
        int mask=0;
        foreach(int expected in new[]{1,5,7,3,8,2,6,4,9})
        {
            Require(RoomProtocol.AvailableSeat(mask)==expected,"dispersed seat "+expected);
            mask|=1<<(expected-1);
        }
        Require(RoomProtocol.AvailableSeat(mask)==0,"full");
        for(int a=1;a<=9;a++)for(int b=1;b<=9;b++)
            Require(RoomProtocol.DisplaySlot(a,b)==(a-b+9)%9,"fixed clockwise layout");
        var cutoffs=new[]{0,1,49,50,99,100,249,250,499,500,999,1000,1999,2000,9000};
        Require(cutoffs.Select(PotLayer.ChipCount).SequenceEqual(new[]{0,1,1,3,3,5,5,8,8,12,12,16,16,20,20}),"chip tiers");
        var pools=PotLayer.Divide(new[]{195,350,350,50,25,25},new[]{false,false,false,true,true,true},null);
        Require(pools.Select(p=>p.Amount).SequenceEqual(new[]{685,310})&&pools[0].Includes(0)&&!pools[1].Includes(0),"995");
        pools=PotLayer.Divide(new[]{250,350,1000,25,50,1000},new[]{false,false,false,true,false,false},null);
        Require(pools.Select(p=>p.Amount).SequenceEqual(new[]{275,800,300,1300})&&pools.Where(p=>p.Includes(0)).Sum(p=>p.Amount)==1075,"multi all in");
        var pending=new TableView {Pot=360,Seats=new[]{new Seat{Paid=80},new Seat{Paid=80,Folded=true},new Seat{Paid=200,Round=120}}};
        Require(pending.Layers.Single().Amount==240&&pending.TableTotal==360,"current bets not banked");
        var runout=new TableView {Pot=290,Actor=-1,AllInRevealed=true,
            Seats=new[]{new Seat{Paid=40},new Seat{Paid=100},new Seat{Paid=150}}};
        Require(runout.TableTotal==240&&runout.Layers.Select(p=>p.Amount).SequenceEqual(new[]{120,120}),"return 50 without a third pot");
        var called=new TableView {Pot=480,Actor=-1,Seats=new[]{new Seat{Paid=200,Round=120},new Seat{Paid=80,Folded=true},new Seat{Paid=200,Round=120}}};
        Require(called.Layers.Single().Amount==240&&PotLayer.From(called,true).Single().Amount==480,"sweep both increments once");
        Require(PotLayer.Divide(new[]{200,50,100,150,250,300,350,400,400},new bool[9],null).Length==8,"eight tiers");
        for(int dealt=0;dealt<=4;dealt+=dealt==0?3:1)
        {
            var deck=Enumerable.Range(0,52).ToArray();
            var h=new Hand(new[]{1000,1000},0,deck);
            int value;
            Require(!h.TryPreview(5,out value),"preview before settlement");
            while(h.PublicView().Board.Length<dealt)
            {
                if(h.Actor<0)h.Advance();else h.Act(h.Actor,Decision.Passive(h.ViewFor(h.Actor)));
            }
            if(dealt>0) Require(h.Act(h.Actor,new Decision(Move.Bet,20)),"bet for early finish");
            Require(h.Act(h.Actor,new Decision(Move.Fold))&&h.Advance()&&h.Settled,"early finish");
            var before=h.PublicView();
            foreach(int slot in new[]{5,4,2,1,3,6,0})
            {
                bool valid=slot>dealt&&slot<=5;
                Require(h.TryPreview(slot,out value)==valid,"only undealt slots");
                if(valid)Require(value==new[]{5,6,7,9,11}[slot-1],"burns and original deck");
            }
            Require(before.Board.SequenceEqual(h.PublicView().Board)&&before.Pot==h.PublicView().Pot,"preview never settles twice");
        }
        Console.WriteLine("PASS seat spacing, chip tiers, side pots, post-hand previews with burns");
    }

    public static void Main()
    {
        RoomAndPotChecks();
        RoomAccounting();
        ObserverAndTiming();
        GuidedPractice();
        Rankings();
        Pots();
        WinnerHighlights();
        NetworkViews();
        VoluntaryExits();
        Applause();
        RaisePresets();
        QuickTableChecks();
        AllInReveal();
        Rules();
        DesignHand(Move.Fold);
        DesignHand(Move.Call);
        DesignHand(Move.Raise);
        Console.WriteLine("PASS design hand 12, all three outcomes and privacy");
        LatencyChecks();
        SoundAndTime();
        SeatNames();
        Sessions();
        Simulate();
    }
}
