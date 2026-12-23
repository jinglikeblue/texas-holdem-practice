using System;

namespace Holdem
{
    public enum Street { Preflop, Flop, Turn, River }
    public enum RaisePreset { None, Minimum, TwoBlinds, ThreeBlinds, ThirdPot, HalfPot, Pot, DoublePot, AllIn, TriplePot }
    public enum PresetState { Unavailable, TooSmall, TooLarge, Ready }
    public enum Move { None, SmallBlind, BigBlind, Fold, Check, Call, Bet, Raise }

    [Serializable]
    public struct Seat
    {
        public int First, Second;
        public int Chips, Round, Paid;
        public bool Folded;
        public Move LastMove;
        public int Award, Refund;

        public bool InPlay => !Folded && Chips > 0;
        public int Net => Award + Refund - Paid;
        public bool Visible => First != Cards.Hidden;
    }

    [Serializable]
    public struct Prize
    {
        public int Amount;
        public int[] Winners;
        public int[] Shares;
    }

    // Derived on demand from one observer's snapshot. Never serialized into the hand history.
    public readonly struct WinnerInfo
    {
        public readonly int[] BestFive;
        public readonly string Category;
        public readonly int Net;

        internal WinnerInfo(int[] bestFive, string category, int net)
        {
            BestFive = bestFive;
            Category = category;
            Net = net;
        }
    }

    // 这份快照只带一个观察者有权看到的牌。电脑、UI 和牌谱使用同一套可见性规则。
    [Serializable]
    public sealed class TableView
    {
        public Street Street;
        public int Button, Actor, Pot, Price, Increment, Blind;
        public bool RefundDepartures;
        // Earlier saved hands and protocol 6 snapshots used the fixed 5/10 stakes.
        public int BigBlind => Blind > 0 ? Blind : Hand.BigBlind;
        public bool CanRaise, Settled, Showdown, AllInRevealed, Spectating;
        public Seat[] Seats;
        public int[] Board;
        public Prize[] Pots;
        // Online values arrive from the room. Older hand records and solo play
        // can derive the exact same public tiers from their contribution totals.
        [NonSerialized] PotLayer[] pools;
        public PotLayer[] Layers => pools ?? (pools = PotLayer.From(this));
        public void UseServerPools(PotLayer[] value) => pools = value;

        // While calls remain possible, the total includes all outstanding bets.
        // During a locked runout an unmatched overbet no longer belongs to a pot.
        public int TableTotal
        {
            get
            {
                if (!AllInRevealed || Settled) return Pot;
                int amount = 0;
                foreach (var layer in Layers) amount += layer.Amount;
                return amount;
            }
        }
        public string Event;
        // Actual thinking time for the action leading to this frame. Older records have no timing.
        public int ActionMs;

        public int Small => Seats.Length == 2 ? Button : (Button + 1) % Seats.Length;
        public int Big => (Small + 1) % Seats.Length;
        public bool YourTurn => !Spectating && Actor == 0 && !Settled;
        public string Stage => Settled ? "结算" : StageName(Street);
        public bool NeedsShowdownFlip => Settled && Showdown && !AllInRevealed;

        // Only call after the last outstanding decision. A player covering the all-ins
        // may still have chips, but cannot place a new bet without another funded seat.
        public static bool BettingLocked(Seat[] seats)
        {
            int live = 0, funded = 0;
            foreach (var seat in seats)
            {
                if (seat.Folded) continue;
                live++;
                if (seat.Chips > 0) funded++;
                if (funded > 1) return false;
            }
            return live > 1;
        }

        // A table may shrink to heads-up after starting with at least three players.
        public int FundedCount
        {
            get
            {
                int count = 0;
                foreach (var seat in Seats) if (seat.Chips > 0) count++;
                return count;
            }
        }
        public bool CanDealAgain => Settled && (Spectating || Seats[0].Chips > 0) && FundedCount >= 2;

        // Only fresh bets move. Folded contributions stay on the table, while prior streets
        // have already reached the pot and must not animate again on a check-through.
        public bool CollectBets
        {
            get
            {
                if (Actor != -1 || Settled) return false;
                foreach (var seat in Seats) if (seat.Round > 0) return true;
                return false;
            }
        }

        public static string StageName(Street street)
        {
            switch (street)
            {
                case Street.Flop: return "翻牌";
                case Street.Turn: return "转牌";
                case Street.River: return "河牌";
                default: return "翻牌前";
            }
        }

        public int CallCost => Actor < 0 ? 0 : Math.Min(Seats[Actor].Chips, Price - Seats[Actor].Round);
        public int MaxTo => Actor < 0 ? 0 : Seats[Actor].Round + Seats[Actor].Chips;
        public int MinTo => (int)Math.Min(MaxTo, (long)Price + Increment);
        public int PayTo(int target) => target - Seats[Actor].Round;
        public bool AllInCall => Actor >= 0 && CallCost == Seats[Actor].Chips;
        public string RaiseVerb => Price == 0 ? "下注" : "加注";
        public int ClampTo(int requested) => Math.Max(MinTo, Math.Min(MaxTo, requested));

        // A limped pot stays in big blinds even if many players called. Every
        // postflop decision (including the first bet) uses the price after calling.
        public bool BlindPresets => Street == Street.Preflop && Price <= BigBlind;

        static readonly RaisePreset[] blindChoices = { RaisePreset.TwoBlinds, RaisePreset.ThreeBlinds };
        static readonly RaisePreset[] potChoices = {
            RaisePreset.ThirdPot, RaisePreset.HalfPot, RaisePreset.Pot, RaisePreset.DoublePot
        };

        // Build one ordered list for the button row and Q/W/E/R. An original
        // over-limit slot stays disabled. Only a missing low slot can add 3x.
        public RaisePreset[] RaiseChoices()
        {
            if (Settled || Spectating || Actor < 0 || !CanRaise || MinTo >= MaxTo)
                return Array.Empty<RaisePreset>();
            if (BlindPresets) return blindChoices;
            int skip = 0;
            while (skip < potChoices.Length &&
                RaisePresetTotal(potChoices[skip], out _) == PresetState.TooSmall) skip++;
            if (skip == 0) return potChoices;
            bool add = RaisePresetTotal(RaisePreset.TriplePot, out int extra) == PresetState.Ready &&
                (RaisePresetTotal(RaisePreset.DoublePot, out int previous) != PresetState.Ready || extra != previous);
            int count = potChoices.Length - skip;
            var row = new RaisePreset[count + (add ? 1 : 0)];
            Array.Copy(potChoices, skip, row, 0, count);
            if (add) row[count] = RaisePreset.TriplePot;
            return row;
        }

        public PresetState RaisePresetTotal(RaisePreset preset, out int total)
        {
            total = 0;
            if (Settled || Spectating || Actor < 0 || !CanRaise || MinTo >= MaxTo)
                return PresetState.Unavailable;

            long amount;
            if (BlindPresets)
            {
                if (preset != RaisePreset.TwoBlinds && preset != RaisePreset.ThreeBlinds)
                    return PresetState.Unavailable;
                amount = (preset == RaisePreset.TwoBlinds ? 2L : 3L) * BigBlind;
            }
            else
            {
                // Pot already includes all visible wagers. Round only the increment,
                // once, to the nearest chip. Integer division rounds a half up.
                long called = (long)Pot + CallCost;
                switch (preset)
                {
                    case RaisePreset.ThirdPot: amount = Price + (called + 1) / 3; break;
                    case RaisePreset.HalfPot: amount = Price + (called + 1) / 2; break;
                    case RaisePreset.Pot: amount = Price + called; break;
                    case RaisePreset.DoublePot: amount = Price + 2 * called; break;
                    case RaisePreset.TriplePot: amount = Price + 3 * called; break;
                    default: return PresetState.Unavailable;
                }
            }
            if (amount < MinTo) return PresetState.TooSmall;
            if (amount > MaxTo) return PresetState.TooLarge;
            total = (int)amount;
            return PresetState.Ready;
        }

        // Only a closing, full river call against one remaining opponent has a fixed final pot.
        // With an unmatched overbet or side pots this simple threshold would be misleading.
        public string RiverPrice()
        {
            if (Street != Street.River || !YourTurn || CallCost == 0 || Price > MaxTo) return "";
            int live = 0;
            foreach (var seat in Seats) if (!seat.Folded) live++;
            if (live != 2) return "";
            string percent = (100f * CallCost / (Pot + CallCost)).ToString("0.#");
            return "跟注持平需 " + percent + "%";
        }

        // Before the flop two suited cards are not a flush. From the flop onwards
        // evaluate all five, six or seven available cards, including a board-only hand.
        public string CurrentHand()
        {
            if (Spectating) return "";
            var me = Seats[0];
            if (!me.Visible || me.Second == Cards.Hidden) return "";
            if (Board.Length >= 3) return MadeHand(0);
            int a = Cards.Rank(me.First), b = Cards.Rank(me.Second);
            return (a == b ? "一对 " : "高牌 ") + Cards.RankText(System.Math.Max(a, b));
        }

        public string MadeHand(int index)
        {
            Seat player = Seats[index];
            if (!player.Visible) return "";
            if (Board.Length >= 3)
                return Evaluator.Describe(Evaluator.Score(player.First, player.Second, Board));
            if (Cards.Rank(player.First) == Cards.Rank(player.Second)) return "口袋对子 " + Cards.Face(player.First);
            return Cards.Suit(player.First) == Cards.Suit(player.Second) ? "同花起手" : "不同花起手";
        }

        // Only contested, publicly shown hands get a category. Even the local player may have folded.
        public bool TryGetShowdownCategory(int index, out string category)
        {
            category = null;
            if (!Settled || !Showdown || Seats == null || (uint)index >= Seats.Length ||
                Board == null || Board.Length != 5) return false;
            var player = Seats[index];
            if (player.Folded || !player.Visible || player.Second == Cards.Hidden) return false;
            category = Evaluator.CategoryName(Evaluator.Score(player.First, player.Second, Board));
            return true;
        }

        // Award includes all pot shares for this player. A refund alone does not make a winner,
        // and a side-pot winner can still have zero or negative net earnings across the hand.
        public bool TryGetWinner(int index, out WinnerInfo winner)
        {
            winner = default;
            if (!Settled || Seats == null || (uint)index >= Seats.Length) return false;
            var player = Seats[index];
            if (player.Folded || player.Award <= 0) return false;

            // An uncontested win has no winning combination, even for the player's own cards.
            if (!TryGetShowdownCategory(index, out string category))
            {
                winner = new WinnerInfo(Array.Empty<int>(), "未摊牌", player.Net);
                return true;
            }
            var five = Evaluator.BestFive(player.First, player.Second, Board);
            winner = new WinnerInfo(five, category, player.Net);
            return true;
        }

        // Compare the two best hands in the main pot, only after their cards are public.
        public string ShowdownReason()
        {
            if (!Settled || !Showdown) return "";
            int best = -1, second = -1;
            foreach (var seat in Seats)
            {
                if (seat.Folded || !seat.Visible) continue;
                int score = Evaluator.Score(seat.First, seat.Second, Board);
                if (score > best) { second = best; best = score; }
                else second = Math.Max(second, score);
            }
            return second < 0 ? "" : Evaluator.Difference(best, second);
        }

        // 一手只存一次座位名单。回放时各帧重新引用这份名单，避免逐帧重复序列化。
        [NonSerialized] internal string[] Roster;
        [NonSerialized] internal int[] StartingSeats;
        // Earlier records kept every player, so their displayed slots already match the originals.
        public int StartingSeat(int index) => StartingSeats == null || StartingSeats.Length == 0 ? index : StartingSeats[index];
        public string PlayerName(int index) => (Roster ?? NamePool)[index];

        internal static readonly string[] NamePool = {
            "Jack", "Rose", "Saint", "Alex", "Lily", "Noah", "Grace", "Liam", "Max",
            "Sofia", "Felix", "Ava", "Leo", "Bella", "Ryan", "Mia", "David", "Ruby",
            "Luke", "Eva", "Oscar", "Iris", "Theo", "Sam", "Ben", "Amy", "Owen", "Eli"
        };

        public static string ActionText(Seat seat)
        {
            if (seat.Folded) return "已弃牌";
            if (seat.Chips == 0 && seat.Paid > 0) return "全下 " + seat.Paid;
            switch (seat.LastMove)
            {
                case Move.SmallBlind: return "小盲 " + seat.Round;
                case Move.BigBlind: return "大盲 " + seat.Round;
                case Move.Check: return "过牌";
                case Move.Call: return "跟到 " + seat.Round;
                case Move.Bet: return "下注 " + seat.Round;
                case Move.Raise: return "加到 " + seat.Round;
                default: return "";
            }
        }
    }

    public readonly struct Decision
    {
        public readonly Move Move;
        public readonly int Target;

        public Decision(Move move, int target = 0)
        {
            Move = move;
            Target = target;
        }

        public static Decision Passive(TableView view) => new Decision(view.CallCost == 0 ? Move.Check : Move.Call);

        // Target 始终是本轮投入总额，不能误当作还需支付的差额。
        public static Decision Aggressive(TableView view, int target) =>
            new Decision(view.Price == 0 ? Move.Bet : Move.Raise, target);
    }
}
