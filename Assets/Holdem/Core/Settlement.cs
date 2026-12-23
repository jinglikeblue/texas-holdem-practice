using System;
using System.Collections.Generic;

namespace Holdem
{
    // Bit i refers to seat i in this recipient's hand, never a reusable room id.
    [Serializable]
    public struct PotLayer
    {
        public int Amount, Floor, Ceiling, Eligible;
        public bool Includes(int i) => (Eligible & (1 << i)) != 0;
        public int Contribution(int paid) => Math.Max(0, Math.Min(paid, Ceiling) - Floor);
        public static int ChipCount(int amount) => amount <= 0 ? 0 : amount < 50 ? 1 :
            amount < 100 ? 3 : amount < 250 ? 5 : amount < 500 ? 8 :
            amount < 1000 ? 12 : amount < 2000 ? 16 : 20;

        // During betting, only show money already swept. Never infer a refund
        // from a bet that can still be called or raised.
        // Quick-table exits remove the bet marker now. Only that former visit's
        // round amount joins the visible stack before the usual street sweep.
        public static PotLayer[] From(TableView view, bool collecting = false, bool[] released = null)
        {
            int n = view.Seats.Length;
            var paid = new int[n];
            var folded = new bool[n];
            for (int i = 0; i < n; i++)
            {
                var p = view.Seats[i];
                paid[i] = p.Paid - (view.Settled || collecting || released?[i] == true ? 0 : p.Round);
                folded[i] = p.Folded;
            }
            // Once the last decision is over, an unmatched excess is on its
            // way back to the bettor. Do not count it in a contestable pool.
            bool final = view.Settled || view.AllInRevealed || (collecting && view.Actor < 0);
            return Divide(paid, folded, final ? new int[n] : null, view.RefundDepartures);
        }

        // Folded contributions do not introduce extra tiers. An unmatched
        // excess is returned only at settlement, not while actions are pending.
        internal static PotLayer[] Divide(int[] paid, bool[] folded, int[] refunds, bool refundDepartures = false)
        {
            int count = paid.Length;
            var layers = new List<PotLayer>();
            int highest = 0, second = 0, topSeat = 0, liveCeiling = 0;
            for (int i = 0; i < count; i++)
            {
                if (!folded[i]) liveCeiling = Math.Max(liveCeiling, paid[i]);
                if (paid[i] > highest)
                {
                    second = highest;
                    highest = paid[i];
                    topSeat = i;
                }
                else second = Math.Max(second, paid[i]);
            }
            if (highest == 0) return Array.Empty<PotLayer>();
            // A departing quick-table player forfeits matched chips only. A
            // unique uncalled overbet returns to that same buy-in at settlement.
            int refund = refunds != null && (refundDepartures || !folded[topSeat]) ? highest - second : 0;
            if (refunds != null) refunds[topSeat] = refund;
            int limit = Math.Min(second, liveCeiling);
            int dead = -refund;
            foreach (int amount in paid) dead += Math.Max(0, amount - limit);
            int floor = 0;
            do
            {
                int ceiling = limit;
                for (int i = 0; i < count; i++)
                    if (!folded[i] && paid[i] > floor) ceiling = Math.Min(ceiling, paid[i]);
                var layer = new PotLayer { Floor = floor, Ceiling = ceiling, Amount = ceiling == limit ? dead : 0 };
                for (int i = 0; i < count; i++)
                {
                    layer.Amount += layer.Contribution(paid[i]);
                    if (!folded[i] && paid[i] >= ceiling) layer.Eligible |= 1 << i;
                }
                if (layer.Amount > 0) layers.Add(layer);
                floor = ceiling;
            } while (floor < limit);
            return layers.ToArray();
        }
    }

    public sealed class Settlement
    {
        public int[] Won { get; private set; }
        public int[] Refunded { get; private set; }
        public Prize[] Pots { get; private set; }

        // 先退回唯一无人匹配的最高投入，再按仍有争池资格的玩家投入分层。
        // 弃牌者只贡献筹码，不额外切开同一个池，否则会重复分配奇数筹码。
        public static Settlement Calculate(int button, int[] paid, bool[] folded, int[] scores, bool refundDepartures = false)
        {
            int count = paid.Length;
            var result = new Settlement { Won = new int[count], Refunded = new int[count] };
            var tiers = new List<Prize>();
            foreach (var layer in PotLayer.Divide(paid, folded, result.Refunded, refundDepartures))
            {
                int best = -1, size = layer.Amount;
                var winners = new List<int>();
                for (int offset = 1; offset <= count; offset++)
                {
                    int i = (button + offset) % count;
                    if (!layer.Includes(i) || scores[i] < best) continue;
                    if (scores[i] > best)
                    {
                        best = scores[i];
                        winners.Clear();
                    }
                    winners.Add(i);
                }
                if (winners.Count == 0) throw new InvalidOperationException("底池缺少有效玩家。");
                int[] shares = new int[winners.Count];
                for (int i = 0; i < winners.Count; i++)
                {
                    // winners 已按庄家左侧起的顺时针顺序排列。
                    shares[i] = size / winners.Count + (i < size % winners.Count ? 1 : 0);
                    result.Won[winners[i]] += shares[i];
                }
                tiers.Add(new Prize { Amount = size, Winners = winners.ToArray(), Shares = shares });
            }
            result.Pots = tiers.ToArray();
            return result;
        }
    }
}
