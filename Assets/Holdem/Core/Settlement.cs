using System;
using System.Collections.Generic;

namespace Holdem
{
    public sealed class Settlement
    {
        public int[] Won { get; private set; }
        public int[] Refunded { get; private set; }
        public Prize[] Pots { get; private set; }

        // 先退回唯一无人匹配的最高投入，再按仍有争池资格的玩家投入分层。
        // 弃牌者只贡献筹码，不额外切开同一个池，否则会重复分配奇数筹码。
        public static Settlement Calculate(int button, int[] paid, bool[] folded, int[] scores)
        {
            int count = paid.Length;
            var result = new Settlement { Won = new int[count], Refunded = new int[count] };
            var tiers = new List<Prize>();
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
            // A player who deliberately gives up the hand cannot take back a wager.
            // If every player in an upper tier leaves, its dead money flows to the
            // highest remaining contested tier, even if the last seat posted no blind.
            if (!folded[topSeat]) result.Refunded[topSeat] = highest - second;
            int limit = Math.Min(second, liveCeiling);
            int dead = -result.Refunded[topSeat];
            foreach (int amount in paid) dead += Math.Max(0, amount - limit);
            int floor = 0;
            do
            {
                int ceiling = limit;
                for (int i = 0; i < count; i++)
                    if (!folded[i] && paid[i] > floor) ceiling = Math.Min(ceiling, paid[i]);

                int best = -1, size = ceiling == limit ? dead : 0;
                var winners = new List<int>();
                for (int offset = 1; offset <= count; offset++)
                {
                    int i = (button + offset) % count;
                    size += Math.Max(0, Math.Min(paid[i], ceiling) - floor);
                    if (folded[i] || paid[i] < ceiling || scores[i] < best) continue;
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
                floor = ceiling;
            } while (floor < limit);
            result.Pots = tiers.ToArray();
            return result;
        }
    }
}
