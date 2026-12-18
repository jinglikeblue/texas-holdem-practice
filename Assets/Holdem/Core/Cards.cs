using System;

namespace Holdem
{
    // 0..51 分成黑桃、红桃、梅花、方块四组，每组从 2 排到 A。负数代表未公开。
    public static class Cards
    {
        public const int Hidden = -1;
        public const string Suits = "♠♥♣♦";
        public static int Suit(int card) => card / 13;
        public static int Rank(int card) => card % 13 + 2;
        public static string Face(int card) => RankText(Rank(card));
        public static string RankText(int rank) => rank == 10 ? "10" : "  23456789TJQKA"[rank].ToString();
        public static string Text(int card) => card < 0 ? "?" : Face(card) + Suits[Suit(card)];

        public static int[] Shuffle(Random random)
        {
            var deck = new int[52];
            for (int i = 0; i < deck.Length; i++)
            {
                int j = random.Next(i + 1);
                deck[i] = deck[j];
                deck[j] = i;
            }
            return deck;
        }
    }

    public enum Category
    {
        HighCard, Pair, TwoPair, Trips, Straight, Flush, FullHouse, Quads, StraightFlush
    }

    public static class Evaluator
    {
        // 最高位是牌型，之后五个十六进制位依次放比较点数，花色永不参与比大小。
        public static Category Type(int score) => (Category)(score >> 20);
        public static int Key(int score, int index = 0) => (score >> (16 - 4 * index)) & 15;

        static int Pack(Category type, int a, int b = 0, int c = 0, int d = 0, int e = 0) =>
            (int)type << 20 | a << 16 | b << 12 | c << 8 | d << 4 | e;

        static int High(int mask)
        {
            for (int r = 14; r >= 2; r--)
                if ((mask & (1 << r)) != 0) return r;
            return 0;
        }

        static int StraightHigh(int mask)
        {
            // A 既能作最高点，也能在 5 高顺子中作 1。
            mask |= (mask & (1 << 14)) >> 13;
            int tops = mask & (mask << 1) & (mask << 2) & (mask << 3) & (mask << 4);
            return High(tops);
        }

        static int TopFive(int mask)
        {
            int score = 0;
            for (int r = 14, shift = 16; r >= 2 && shift >= 0; r--)
            {
                if ((mask & (1 << r)) == 0) continue;
                score |= r << shift;
                shift -= 4;
            }
            return score;
        }

        // 只读前 count 张。重复点数用递进的位集记录，便于电脑多次抽样时复用缓冲。
        public static int Score(int[] cards, int count)
        {
            if (count < 5 || count > 7) throw new ArgumentOutOfRangeException(nameof(count));
            int ranks = 0, twice = 0, three = 0, four = 0;
            int spades = 0, hearts = 0, clubs = 0, diamonds = 0;
            int ns = 0, nh = 0, nc = 0, nd = 0;
            for (int i = 0; i < count; i++)
            {
                int card = cards[i];
                if ((uint)card >= 52) throw new ArgumentException("牌面未公开或无效。");
                int bit = 1 << Cards.Rank(card);
                four |= three & bit;
                three |= twice & bit;
                twice |= ranks & bit;
                ranks |= bit;
                switch (Cards.Suit(card))
                {
                    case 0: spades |= bit; ns++; break;
                    case 1: hearts |= bit; nh++; break;
                    case 2: clubs |= bit; nc++; break;
                    default: diamonds |= bit; nd++; break;
                }
            }
            int flush = ns >= 5 ? spades : nh >= 5 ? hearts : nc >= 5 ? clubs : nd >= 5 ? diamonds : 0;
            if (flush != 0)
            {
                int sf = StraightHigh(flush);
                // 七张以内出现同花时，剩下两张不足以再组成四条或葫芦。
                return sf > 0 ? Pack(Category.StraightFlush, sf) : ((int)Category.Flush << 20) | TopFive(flush);
            }
            if (four != 0)
                return Pack(Category.Quads, High(four), High(ranks & ~four));

            int trip = High(three);
            if (trip != 0 && (twice & ~(1 << trip)) != 0)
                return Pack(Category.FullHouse, trip, High(twice & ~(1 << trip)));

            int straight = StraightHigh(ranks);
            if (straight != 0) return Pack(Category.Straight, straight);

            int kickers = ranks & ~twice;
            if (trip != 0) return Pack(Category.Trips, trip) | (TopFive(kickers) >> 4 & 0xff00);
            if (twice == 0) return TopFive(ranks);
            int highPair = High(twice);
            int lowPair = High(twice & ~(1 << highPair));
            if (lowPair != 0)
                return Pack(Category.TwoPair, highPair, lowPair, High(ranks & ~(1 << highPair) & ~(1 << lowPair)));
            return Pack(Category.Pair, highPair) | (TopFive(kickers) >> 4 & 0xfff0);
        }

        public static int Score(int first, int second, int[] board)
        {
            int[] all = { first, second, 0, 0, 0, 0, 0 };
            Array.Copy(board, 0, all, 2, board.Length);
            return Score(all, board.Length + 2);
        }

        // 只有摊牌展示才需要实际的五张。先从公共牌取，避免把平分误画成底牌获胜。
        public static int[] BestFive(int first, int second, int[] board)
        {
            var all = new int[board.Length + 2];
            board.CopyTo(all, 0);
            all[board.Length] = first;
            all[board.Length + 1] = second;
            int target = Score(all, all.Length);
            int[] five = new int[5];
            for (int subset = 31; subset < (1 << all.Length); subset++)
            {
                int n = 0;
                for (int i = 0; i < all.Length; i++)
                {
                    if ((subset & (1 << i)) == 0) continue;
                    if (++n > 5) break;
                    five[n - 1] = all[i];
                }
                if (n != 5 || Score(five, 5) != target) continue;

                Array.Sort(five, (a, b) => Priority(target, Cards.Rank(b)) - Priority(target, Cards.Rank(a)));
                return five;
            }
            throw new InvalidOperationException("无法确定获胜牌。");
        }

        static int Priority(int score, int rank)
        {
            if (Type(score) == Category.Straight || Type(score) == Category.StraightFlush)
                return Key(score) == 5 && rank == 14 ? 1 : rank;
            for (int i = 0; i < 5; i++)
                if (Key(score, i) == rank) return 15 - i;
            return 0;
        }

        // The first unequal rank is enough to explain a close showdown without using suits.
        public static string Difference(int higher, int lower)
        {
            if (higher == lower) return "最佳五张相同，平分";
            if (Type(higher) != Type(lower)) return "";
            Category type = Type(higher);
            for (int i = 0; i < 5; i++)
            {
                int a = Key(higher, i), b = Key(lower, i);
                if (a == b) continue;
                string part = "";
                if (type == Category.HighCard || type == Category.Flush)
                    part = "第" + (i + 1) + "张 ";
                else if ((type == Category.TwoPair && i == 2) ||
                         (i > 0 && (type == Category.Pair || type == Category.Trips || type == Category.Quads)))
                    part = "踢脚牌 ";
                return part + Cards.RankText(a) + " 胜 " + Cards.RankText(b);
            }
            return "";
        }

        // Seat captions use only the category. The detailed hand description adds ranks.
        static readonly string[] CategoryNames =
            { "高牌", "一对", "两对", "三条", "顺子", "同花", "葫芦", "四条", "同花顺" };

        public static string CategoryName(int score)
        {
            var type = Type(score);
            return type == Category.StraightFlush && Key(score) == 14 ? "皇家同花顺" : CategoryNames[(int)type];
        }

        public static string Describe(int score)
        {
            string main = Cards.RankText(Key(score));
            string name = CategoryName(score);
            switch (Type(score))
            {
                case Category.HighCard: return main + " " + name;
                case Category.TwoPair: return name + " " + main + " 和 " + Cards.RankText(Key(score, 1));
                case Category.FullHouse: return name + " " + main + " 带 " + Cards.RankText(Key(score, 1));
                case Category.StraightFlush: return Key(score) == 14 ? name : main + " 高" + name;
                case Category.Straight:
                case Category.Flush: return main + " 高" + name;
                default: return name + " " + main;
            }
        }
    }
}
