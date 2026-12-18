using System;

namespace Holdem
{
    // 只接收行动者自己的快照。独立随机源避免模拟消耗真实发牌的随机序列。
    public sealed class Opponent
    {
        readonly Random random;
        readonly int samples;
        readonly int[] pool = new int[52];
        readonly int[] test = new int[7];

        public Opponent(Random random, int samples = 112)
        {
            if (samples < 1) throw new ArgumentOutOfRangeException(nameof(samples));
            this.random = random;
            this.samples = samples;
        }

        public static bool Loose(int seat) => (seat & 1) != 0;

        public Decision Choose(TableView view)
        {
            int actor = view.Actor;
            if (actor < 0 || !view.Seats[actor].Visible) throw new ArgumentException("缺少行动者的视图。");
            Seat me = view.Seats[actor];
            int others = 0;
            foreach (var p in view.Seats) if (!p.Folded) others++;
            others--;
            bool loose = Loose(view.StartingSeat(actor));
            double price = view.CallCost / (double)Math.Max(1, view.Pot + view.CallCost);
            double roll = random.NextDouble();
            if (view.Street == Street.Preflop)
            {
                int a = Cards.Rank(me.First), b = Cards.Rank(me.Second);
                int high = Math.Max(a, b), low = Math.Min(a, b);
                bool suited = Cards.Suit(me.First) == Cards.Suit(me.Second);
                double strength = high == low ? 0.62 + high * 0.028
                    : (high + 0.65 * low) / 27 + (suited ? 0.075 : 0) + (high - low < 3 ? 0.045 : 0);
                bool late = actor == view.Button || (actor + 1) % view.Seats.Length == view.Button;
                double threshold = (loose ? 0.435 : 0.535) + 0.014 * (others - 2)
                    - (late ? 0.07 : 0) + Math.Min(0.26, (view.Price - Hand.BigBlind) / 360.0);
                if (view.Price > Hand.BigBlind) threshold += 0.15 * price;
                if (view.CallCost > 0 && strength + 0.15 * (roll - 0.5) < threshold)
                    return new Decision(Move.Fold);

                double aggression = view.Price <= Hand.BigBlind ? (loose ? 0.68 : 0.75) : 0.90;
                if (view.CanRaise && strength > aggression && random.NextDouble() < (me.Round > 10 ? 0.14 : 0.61))
                {
                    int target = view.Price <= Hand.BigBlind ? Hand.BigBlind * random.Next(2, 4) :
                        view.Price + Math.Max(view.Increment, view.Pot * 2 / 3);
                    return Decision.Aggressive(view, view.ClampTo(target));
                }
                return Decision.Passive(view);
            }

            double equity = Estimate(me, view.Board, others);
            double noise = (random.NextDouble() - 0.5) * (loose ? 0.16 : 0.09);
            double value = equity + noise;
            double margin = loose ? -0.025 : 0.045;
            double betFraction = (view.CallCost + 1.0) / (me.Chips + 1);
            // 模拟对手从未知牌中随机抽取。面对大额下注时提高防守门槛。
            if (view.CallCost > 0 && value < price + margin + 0.085 * betFraction && roll > 0.04)
                return new Decision(Move.Fold);

            bool bluff = others <= 2 && view.Price == 0 && roll < (loose ? 0.16 : 0.055);
            double strong = view.Price == 0 ? 0.62 : me.Round > 0 ? 0.93 : 0.79;
            if (view.CanRaise && (bluff || (value > strong - 0.03 * (others - 1) && roll < (loose ? 0.78 : 0.64))))
            {
                int afterCall = view.Pot + view.CallCost;
                int add = (int)(afterCall * (0.35 + random.NextDouble() * 0.43));
                int target = view.ClampTo(view.Price + add);
                if (target * 5 > view.MaxTo * 4 && equity > 0.71) target = view.MaxTo;
                return Decision.Aggressive(view, target);
            }
            return Decision.Passive(view);
        }

        // 仅扣除本人底牌和公共牌。独立模拟后续公共牌及所有仍在争池的对手。
        double Estimate(Seat me, int[] board, int opponents)
        {
            ulong known = (1UL << me.First) | (1UL << me.Second);
            for (int i = 0; i < board.Length; i++)
            {
                known |= 1UL << board[i];
                test[i] = board[i];
            }
            int available = 0;
            for (int i = 0; i < 52; i++)
                if ((known & (1UL << i)) == 0) pool[available++] = i;

            double wins = 0;
            for (int round = 0; round < samples; round++)
            {
                int n = available;
                for (int i = board.Length; i < 5; i++) test[i] = Draw(ref n);
                test[5] = me.First;
                test[6] = me.Second;
                int mine = Evaluator.Score(test, 7);
                int ties = 1;
                for (int i = 0; i < opponents; i++)
                {
                    test[5] = Draw(ref n);
                    test[6] = Draw(ref n);
                    int other = Evaluator.Score(test, 7);
                    if (other > mine) { ties = 0; break; }
                    if (other == mine) ties++;
                }
                if (ties > 0) wins += 1.0 / ties;
            }
            return wins / samples;
        }

        int Draw(ref int n)
        {
            int chosen = random.Next(n);
            int card = pool[chosen];
            pool[chosen] = pool[--n];
            pool[n] = card;
            return card;
        }
    }
}
