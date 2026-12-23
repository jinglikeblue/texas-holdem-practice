using System;
using System.Collections.Generic;

namespace Holdem
{
    // 一手牌的唯一裁决者。每次 Act 或 Advance 只产生一个可回放的步骤。
    public sealed class Hand
    {
        public const int SmallBlind = 5, BigBlind = 10, BuyIn = 1000;
        readonly int[] deck;
        readonly Seat[] players;
        readonly string[] roster;
        readonly int[] startingSeats;
        readonly int[] lastPrice;
        readonly List<int> board = new List<int>(5);
        readonly int button, smallBlind, bigBlind;
        readonly bool returnUncalled;
        int cursor, price, increment, pot;
        Street street;
        string message;
        Prize[] prizes = Array.Empty<Prize>();
        bool showdown, allInRevealed;

        public int Actor { get; private set; }
        public bool Settled { get; private set; }
        // Read one undealt card from the original layout without advancing the hand.
        // Burn offsets after the two private rounds are 0, 4 and 6.
        public bool TryPreview(int slot, out int card)
        {
            card = Cards.Hidden;
            if (!Settled || showdown || slot <= board.Count || slot > 5) return false;
            card = deck[Count * 2 + slot + (slot > 3 ? slot - 3 : 0)];
            return true;
        }
        int Count => players.Length;
        int Next(int index) => (index + 1) % Count;

        public Hand(int[] stacks, int dealer, int[] order) : this(stacks, dealer, order, TableView.NamePool) { }

        internal Hand(int[] stacks, int dealer, int[] order, string[] roster, int[] startingSeats = null,
            int stakes = SmallBlind, bool refundDepartures = false)
        {
            if (stacks == null || stacks.Length < 2 || stacks.Length > 9 || Array.Exists(stacks, c => c <= 0))
                throw new ArgumentException("需要 2 至 9 个有筹码的座位。");
            if (dealer < 0 || dealer >= stacks.Length) throw new ArgumentOutOfRangeException(nameof(dealer));
            if (order == null || order.Length != 52) throw new ArgumentException("需要完整的 52 张牌。");
            deck = (int[])order.Clone();
            ulong used = 0;
            foreach (int card in deck)
            {
                if ((uint)card >= 52 || (used & (1UL << card)) != 0)
                    throw new ArgumentException("牌序无效或存在重牌。");
                used |= 1UL << card;
            }

            players = new Seat[stacks.Length];
            this.roster = roster;
            this.startingSeats = startingSeats;
            lastPrice = new int[Count];
            button = dealer;
            if (!QuickTable.ValidBlind(stakes)) throw new ArgumentOutOfRangeException(nameof(stakes));
            smallBlind = stakes;
            bigBlind = 2 * stakes;
            returnUncalled = refundDepartures;
            ResetRound();
            int small = Count == 2 ? button : Next(button), big = Next(small);
            for (int i = 0; i < Count; ++i)
            {
                int seat = (button + 1 + i) % Count;
                players[seat].Chips = stacks[seat];
                players[seat].First = deck[cursor++];
                players[seat].Second = deck[Count + i];
            }
            cursor += Count;
            Put(small, smallBlind, Move.SmallBlind);
            Put(big, bigBlind, Move.BigBlind);
            price = bigBlind;
            message = roster[small] + " 小盲 " + players[small].Round + "  ·  " +
                      roster[big] + " 大盲 " + players[big].Round;
            FindActor(big);
        }

        void Put(int index, int amount, Move move)
        {
            ref Seat seat = ref players[index];
            int paid = Math.Min(seat.Chips, amount);
            seat.Chips -= paid;
            seat.Round += paid;
            seat.Paid += paid;
            seat.LastMove = move;
            pot += paid;
        }

        void ResetRound()
        {
            price = 0;
            increment = bigBlind;
            for (int i = 0; i < Count; i++)
            {
                lastPrice[i] = -1;
                players[i].Round = 0;
                players[i].LastMove = Move.None;
            }
        }

        int Remaining()
        {
            int n = 0;
            foreach (var seat in players) if (!seat.Folded) n++;
            return n;
        }

        // 盲注不算主动行动。若只剩一人有筹码，只允许其回应对手实际投入。
        void FindActor(int after)
        {
            Actor = -1;
            int capable = 0, last = -1, highest = 0;
            for (int i = 0; i < Count; ++i)
            {
                if (players[i].Folded) continue;
                highest = Math.Max(highest, players[i].Round);
                if (!players[i].InPlay) continue;
                capable++;
                last = i;
            }
            if (capable <= 1)
            {
                price = highest;
                if (capable == 1 && players[last].Round < highest) Actor = last;
                return;
            }
            for (int i = 0; i < Count; i++)
            {
                after = Next(after);
                if (!players[after].InPlay || lastPrice[after] >= price) continue;
                Actor = after;
                return;
            }
        }

        bool RaiseAllowed()
        {
            if (Actor < 0 || players[Actor].Chips + players[Actor].Round <= price) return false;
            // 短码全下不改变上一个完整增量。多次短加注累计达标才会重开加注权。
            if (lastPrice[Actor] >= 0 && price - lastPrice[Actor] < increment) return false;
            for (int i = 0; i < Count; i++)
                if (i != Actor && players[i].InPlay) return true;
            return false;
        }

        public TableView ViewFor(int player)
        {
            if ((uint)player >= Count) throw new ArgumentOutOfRangeException(nameof(player));
            return Snapshot(player);
        }

        // An observer owns no pocket. Redact at the same source as player snapshots,
        // before any roster rotation, history or serialization can see the cards.
        public TableView PublicView() => Snapshot(-1);

        TableView Snapshot(int player)
        {
            var visible = (Seat[])players.Clone();
            for (int i = 0; i < Count; i++)
            {
                if (i == player || ((showdown || allInRevealed) && !players[i].Folded)) continue;
                visible[i].First = visible[i].Second = Cards.Hidden;
            }
            return new TableView {
                Button = button, Actor = Actor, Street = street, Seats = visible, Board = board.ToArray(),
                Blind = bigBlind, RefundDepartures = returnUncalled,
                Pot = pot, Price = price, Increment = increment, CanRaise = player >= 0 && RaiseAllowed(), Spectating = player < 0,
                Settled = Settled, Showdown = showdown, AllInRevealed = allInRevealed,
                Pots = prizes, Event = message, Roster = roster,
                StartingSeats = startingSeats
            };
        }

        // Network snapshots put the recipient at the bottom (slot zero). Redact first,
        // then rotate seats, dealer and every winner index without changing pot order.
        public TableView RelativeViewFor(int player)
        {
            var view = ViewFor(player);
            var visible = view.Seats;
            view.Seats = new Seat[Count];
            view.Roster = new string[Count];
            view.StartingSeats = new int[Count];
            for (int i = 0; i < Count; i++)
            {
                int source = (player + i) % Count;
                view.Seats[i] = visible[source];
                view.Roster[i] = roster[source];
                view.StartingSeats[i] = startingSeats == null ? source : startingSeats[source];
            }
            view.Button = (button + Count - player) % Count;
            if (Actor >= 0) view.Actor = (Actor + Count - player) % Count;
            view.Pots = new Prize[prizes.Length];
            for (int i = 0; i < prizes.Length; i++)
            {
                var pot = prizes[i];
                var mapped = new int[pot.Winners.Length];
                for (int j = 0; j < mapped.Length; j++) mapped[j] = (pot.Winners[j] + Count - player) % Count;
                view.Pots[i] = new Prize { Amount = pot.Amount, Winners = mapped, Shares = (int[])pot.Shares.Clone() };
            }
            return view;
        }

        public bool Act(int player, Decision action)
        {
            if (Settled || Actor < 0 || player != Actor) return false;
            ref Seat seat = ref players[Actor];
            int owe = price - seat.Round;
            int spend = 0;
            string text;
            switch (action.Move)
            {
                case Move.Fold:
                    if (owe == 0) return false;
                    seat.Folded = true;
                    text = "弃牌";
                    break;
                case Move.Check:
                    if (owe != 0) return false;
                    text = "过牌";
                    break;
                case Move.Call:
                    if (owe <= 0) return false;
                    spend = Math.Min(owe, seat.Chips);
                    text = spend == seat.Chips ? "全下跟注 " + spend : "跟注 " + spend;
                    break;
                case Move.Bet:
                case Move.Raise:
                    if ((price == 0) != (action.Move == Move.Bet) || !RaiseAllowed()) return false;
                    int max = seat.Chips + seat.Round;
                    if (action.Target <= price || action.Target > max) return false;
                    int raise = action.Target - price;
                    if (raise < increment && action.Target < max) return false;
                    spend = action.Target - seat.Round;
                    text = (action.Target == max ? "全下到 " : price == 0 ? "下注 " : "加注到 ") + action.Target;
                    if (raise >= increment) increment = raise;
                    price = action.Target;
                    break;
                default: return false;
            }
            Put(Actor, spend, action.Move);
            message = roster[Actor] + " " + text;
            lastPrice[Actor] = price;
            FindActor(player);
            return true;
        }

        // Only the server can take this path, including a big blind entitled to check.
        // An all-in seat has no decision and must keep its right to every pot.
        public bool FoldForAway(int player, bool timedOut = false)
        {
            if (Settled || player != Actor || (uint)player >= Count || !players[player].InPlay || Remaining() <= 1)
                return false;
            players[player].Folded = true;
            Put(player, 0, Move.Fold);
            lastPrice[player] = price;
            message = roster[player] + (timedOut ? " 行动超时，进入暂离" : " 暂离弃牌");
            FindActor(player);
            return true;
        }

        // Explicit departure is not a normal Fold button. It also applies out of
        // turn or when checking is free. Already settled awards never change.
        public bool FoldForExit(int player)
        {
            if (Settled || (uint)player >= Count || players[player].Folded || Remaining() <= 1) return false;
            players[player].Folded = true;
            players[player].LastMove = Move.Fold;
            message = roster[player] + " 离桌弃牌";
            if (Actor >= 0)
                FindActor(Actor == player ? player : (Actor + Count - 1) % Count);
            return true;
        }

        public bool Advance()
        {
            if (Settled || Actor != -1) return false;
            if (Remaining() == 1 || street == Street.River)
            {
                Settle();
                return true;
            }
            // 先归池、亮底牌，下一步才烧牌和发公共牌。仍能争边池的两人必须继续暗牌行动。
            if (!allInRevealed && TableView.BettingLocked(players))
            {
                ResetRound();
                allInRevealed = true;
                message = "全下摊牌";
                return true;
            }
            street++;
            ResetRound();
            cursor++; // 每次发公共牌之前烧一张牌。
            int reveal = street == Street.Flop ? 3 : 1;
            for (int i = 0; i < reveal; i++) board.Add(deck[cursor++]);
            message = "发出" + TableView.StageName(street);
            FindActor(button);
            return true;
        }

        void Settle()
        {
            showdown = Remaining() > 1;
            var scores = new int[Count];
            var paid = new int[Count];
            var folded = new bool[Count];
            var cards = board.ToArray();
            for (int i = 0; i < Count; i++)
            {
                var seat = players[i];
                if (showdown && !seat.Folded) scores[i] = Evaluator.Score(seat.First, seat.Second, cards);
                paid[i] = seat.Paid;
                folded[i] = seat.Folded;
            }
            var settlement = Settlement.Calculate(button, paid, folded, scores, returnUncalled);
            prizes = settlement.Pots;
            for (int i = 0; i < Count; i++)
            {
                ref Seat seat = ref players[i];
                seat.Award = settlement.Won[i];
                seat.Refund = settlement.Refunded[i];
                seat.Chips += seat.Award + seat.Refund;
                pot -= seat.Refund;
            }
            message = showdown ? "摊牌结算" : "其余玩家弃牌";
            Settled = true;
        }
    }
}
