using System;
using System.Collections.Generic;

namespace Holdem
{
    // 每一帧均从玩家本人视角生成；存档不含牌堆、随机种子或未公开底牌。
    [Serializable]
    public sealed class HandRecord
    {
        public int Version = 1;
        public int Number;
        public bool Online, Quick;
        public string RoomHand;
        public string Time;
        public string[] Names;
        // Store this once per hand so changing the size of the table never changes a voice.
        public int[] StartingSeats;
        public List<TableView> Frames = new List<TableView>();
        public List<int> Marks = new List<int>();

        public TableView Last => Frames[Frames.Count - 1];

        // 旧牌谱没有名单，事件文本使用固定的中文昵称。按原座位映射，原文件保持不变。
        static readonly string[] LegacyNames = { "你", "晚霞", "北辰", "青松", "云帆", "白露", "清风", "星河", "小满" };
        public bool RestoreNames()
        {
            int count = Last.Seats.Length;
            bool legacy = Names == null || Names.Length == 0;
            if (legacy)
            {
                Names = new string[count];
                Array.Copy(TableView.NamePool, Names, count);
            }
            if (Names.Length != count) return false;
            if (StartingSeats != null && StartingSeats.Length > 0)
            {
                if (StartingSeats.Length != count || (!Online && StartingSeats[0] != 0)) return false;
                var slots = new HashSet<int>();
                for (int i = 0; i < count; i++)
                    if ((!Online && i > 0 && StartingSeats[i] <= StartingSeats[i - 1]) ||
                        (uint)StartingSeats[i] >= Practice.Maximum || !slots.Add(StartingSeats[i])) return false;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in Names)
            {
                // Quick table identities are independent of display names.
                if (!RoomProtocol.ValidName(name) || (!(Online && Quick) && !seen.Add(name))) return false;
            }
            foreach (var frame in Frames)
            {
                frame.Roster = Names;
                frame.StartingSeats = StartingSeats;
                if (!legacy || string.IsNullOrEmpty(frame.Event)) continue;
                for (int i = 0; i < count; i++)
                    frame.Event = frame.Event.Replace(LegacyNames[i] + " ", Names[i] + " ");
            }
            return true;
        }

        public int NextMark(int current)
        {
            foreach (int mark in Marks) if (mark > current) return mark;
            return Marks.Count == 0 ? 0 : Marks[0];
        }
    }

    public sealed class Practice
    {
        public const int Minimum = 3, Maximum = 9;
        readonly Random dealer;
        readonly Opponent bot;
        Hand hand;

        public HandRecord Record { get; private set; }
        public TableView View => Record.Last;
        public bool Marked => Record.Marks.Contains(Record.Frames.Count - 1);

        // AI-only hands are ephemeral public views and never become personal hand records.
        readonly bool watchAfterBust;
        public bool Watching { get; private set; }
        // This value belongs to the temporary result UI only. Never append it to a frame.
        public bool TryPreview(int slot, out int card)
        {
            card = Cards.Hidden;
            return !Watching && hand.TryPreview(slot, out card);
        }
        public bool WillWatch => watchAfterBust && View.Settled && View.FundedCount >= 2 &&
            (Watching || View.Seats[0].Chips == 0);
        TableView Snapshot() => Watching ? hand.PublicView() : hand.ViewFor(0);

        public Practice(int count, int seed, bool watchAfterBust = false, string playerName = null)
        {
            if (count < Minimum || count > Maximum) throw new ArgumentOutOfRangeException(nameof(count));
            this.watchAfterBust = watchAfterBust;
            dealer = new Random(seed);
            bot = new Opponent(new Random(dealer.Next()));
            // 开桌一次抽取不重复昵称。独立随机流不改变发牌顺序或电脑策略。
            var random = new Random(seed ^ 0x2F4D1A37);
            var candidates = (string[])TableView.NamePool.Clone();
            var roster = new string[count];
            for (int i = 0; i < count; i++)
            {
                int j = random.Next(i, candidates.Length);
                roster[i] = candidates[j];
                candidates[j] = candidates[i];
            }
            if (RoomProtocol.ValidName(playerName))
            {
                int duplicate = Array.IndexOf(roster, playerName);
                if (duplicate > 0) roster[duplicate] = roster[0];
                roster[0] = playerName;
            }
            // Use the same distributed nine-seat ring as a newly opened room.
            // Numbering stays clockwise and survives all later eliminations.
            var slots = new int[count];
            int occupied = 0;
            for (int i = 0; i < count; i++)
            {
                slots[i] = RoomProtocol.AvailableSeat(occupied) - 1;
                occupied |= 1 << slots[i];
            }
            Array.Sort(slots);
            var chips = new int[count];
            for (int i = 0; i < count; i++) chips[i] = Hand.BuyIn;
            Begin(1, chips, dealer.Next(count), roster, slots);
        }

        void Begin(int number, int[] chips, int button, string[] roster, int[] slots = null)
        {
            hand = new Hand(chips, button, Cards.Shuffle(dealer), roster, slots);
            Record = new HandRecord {
                Number = number, Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                Names = (string[])roster.Clone(), StartingSeats = slots
            };
            Record.Frames.Add(Snapshot());
        }

        // Only the final balance counts. A player at zero during an all-in can still win
        // a pot or receive uncalled chips. Preserve the completed record for replay.
        public bool NextHand()
        {
            var last = View;
            if (!last.CanDealAgain && !WillWatch) return false;
            Watching = WillWatch;
            int remaining = last.FundedCount;
            var chips = new int[remaining];
            var names = new string[remaining];
            var slots = new int[remaining];
            // Seats remain in clockwise order with the human at zero. On entering heads-up,
            // move the big blind to the next survivor and give the other seat the button.
            int anchor = remaining == 2 ? last.Big : last.Button;
            int next = 0, cursor = 0;
            for (int i = 0; i < last.Seats.Length; i++)
            {
                if (last.Seats[i].Chips <= 0) continue;
                chips[cursor] = last.Seats[i].Chips;
                slots[cursor] = last.StartingSeat(i);
                names[cursor++] = Record.Names[i];
                if (i <= anchor) next = cursor;
            }
            int button = (next + (remaining == 2 ? 1 : 0)) % remaining;
            Begin(Record.Number + 1, chips, button, names, slots);
            return true;
        }

        public void ToggleMark()
        {
            if (!View.YourTurn) return;
            int index = Record.Frames.Count - 1;
            if (!Record.Marks.Remove(index)) Record.Marks.Add(index);
        }

        public bool Play(Decision choice, int elapsedMs = 0)
        {
            if (!View.YourTurn || !hand.Act(0, choice)) return false;
            Append(elapsedMs);
            return true;
        }

        void Append(int elapsedMs)
        {
            var next = Snapshot();
            next.ActionMs = Math.Max(0, elapsedMs);
            Record.Frames.Add(next);
        }

        public void Tick(int elapsedMs = 0)
        {
            if (hand.Settled || (!Watching && hand.Actor == 0)) return;
            bool automatic = hand.Actor == -1;
            bool success = automatic
                ? hand.Advance()
                : hand.Act(hand.Actor, bot.Choose(hand.ViewFor(hand.Actor)));
            if (!success) throw new InvalidOperationException("无法推进牌局。");
            Append(automatic ? 0 : elapsedMs);
        }

        public void Skip()
        {
            // 即使跳过等待，也逐步记录所有动作以备复盘。
            while (!hand.Settled && (Watching || hand.Actor != 0)) Tick();
        }
    }
}
