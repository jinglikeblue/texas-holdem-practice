using System;

namespace Holdem
{
    // Public directory data contains only seat icons. The visitor credential and
    // the history of buy-ins never travel in a public table listing.
    [Serializable]
    public sealed class QuickTable
    {
        public string Code, Name;
        public int Capacity, SmallBlind, Count, Watchers, Revision, Hand;
        public bool Playing, Closed;
        public long Stamp;
        public string Pending;
        public int[] Seats;
        // Presence of a manual bound is independent of its value. Older
        // snapshots have both flags false and keep following the blinds.
        public int BuyMin, BuyMax;
        public bool MinManual, MaxManual;
        // Missing saved settings opt in to the default. An older live server
        // never sets the capability flag and still has unrestricted decisions.
        public const int DefaultAwaySeconds = 60, MaxAwaySeconds = 3600, AwaySeatMs = 300000;
        public bool SupportsAwayTimer, AutoAway = true;
        public int AwaySeconds = DefaultAwaySeconds;
        public bool ValidAway => AwaySeconds >= 1 && AwaySeconds <= MaxAwaySeconds;
        public int TurnLimitMs => AutoAway && ValidAway ? AwaySeconds * 1000 : 0;
        public string AwayLabel => TurnLimitMs > 0 ? "行动限时 " + AwaySeconds + " 秒 · 超时自动暂离" : "自动暂离已关闭";
        public int BigBlind => SmallBlind * 2;
        public int Minimum => MinManual ? BuyMin : SmallBlind * 80;
        public int Maximum => MaxManual ? BuyMax : SmallBlind * 200;
        public bool FixedBuy => Minimum == Maximum;
        public bool ValidRange => ValidBlind(SmallBlind) && Minimum > 0 &&
            Minimum <= Maximum && Maximum <= MaxBuyIn;
        public bool EntryChanged(QuickTable next) => SmallBlind != next.SmallBlind ||
            Minimum != next.Minimum || Maximum != next.Maximum;
        public bool Full => Count >= Capacity;
        public string Blinds => SmallBlind.ToString("N0") + " / " + BigBlind.ToString("N0");
        public string Bounds => FixedBuy ? "固定 " + Minimum.ToString("N0") : Minimum.ToString("N0") + " – " + Maximum.ToString("N0");
        public string State => Closed ? "已关闭" : Playing ? "进行中" : "等人中";
        public bool Accepts(int amount) => ValidRange && amount >= Minimum && amount <= Maximum;
        public int[] BuyChoices()
        {
            if (FixedBuy || !ValidRange) return Array.Empty<int>();
            return Array.FindAll(new[] { 40, 60, 80, 100 }, n => Accepts(n * BigBlind));
        }
        // Leave headroom for nine initial stacks. The server also checks the
        // actual table total before adding a new stack to long-running games.
        public const int MaxBuyIn = int.MaxValue / RoomProtocol.MaxSeats;
        public const int MaxBlind = MaxBuyIn / 200;
        public static bool ValidBlind(int amount) => amount > 0 && amount <= MaxBlind;
        public static bool Positive(string value, out int amount)
        {
            amount = 0;
            return RoomProtocol.Digits(value, 1, 10) && int.TryParse(value, out amount) && amount > 0;
        }
        public static bool ValidTitle(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 10) return false;
            foreach (char c in name)
                if (char.IsControl(c) || char.IsSurrogate(c) || c == '<' || c == '>') return false;
            return true;
        }
    }
}
