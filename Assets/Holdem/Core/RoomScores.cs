using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Holdem
{
    public enum BuyInStatus { Playing, Offline, Departing, Left, Eliminated, TableEnded }

    // One entry per actual stack received, spanning as many hands as it lasts.
    // No cards, room secrets or seat-resume credentials belong in a score report.
    [Serializable]
    public struct RoomBuyIn
    {
        public string Nick;
        public int Visit, Seat, FirstHand, LastHand, Hands, Amount, CashOut, Balance, Pending;
        public long StartedAt, ClosedAt;
        public bool Late;
        public BuyInStatus Status;
        public long Net => (long)CashOut + Balance + Pending - Amount;
        public string StatusText
        {
            get
            {
                switch (Status)
                {
                    case BuyInStatus.Offline: return "掉线";
                    case BuyInStatus.Departing: return "离桌待结算";
                    case BuyInStatus.Left: return "已离桌";
                    case BuyInStatus.Eliminated: return "已出局";
                    case BuyInStatus.TableEnded: return "本桌结束";
                    default: return "在桌";
                }
            }
        }
    }

    public sealed class PlayerScore
    {
        public readonly List<RoomBuyIn> Entries = new List<RoomBuyIn>();
        public long BuyIn, CashOut, Balance, Pending;
        public int Hands;
        public long Net => CashOut + Balance + Pending - BuyIn;
        public string Nick => Entries[0].Nick;
        public int Visit => Entries[0].Visit;
        public string DisplayName => Nick + " #" + Visit;
        public bool HasLeft, Watching;
        public string Status => Watching ? "观战·已出局" : HasLeft && Entries[Entries.Count - 1].Status != BuyInStatus.Departing ?
            "已离桌" : Entries[Entries.Count - 1].StatusText;

        public void Add(RoomBuyIn entry)
        {
            Entries.Add(entry);
            BuyIn += entry.Amount;
            CashOut += entry.CashOut;
            Balance += entry.Balance;
            Pending += entry.Pending;
            Hands += entry.Hands;
        }
    }

    // The on-screen report and CSV use the very same immutable delivery from the server.
    public sealed class RoomScores
    {
        public readonly List<PlayerScore> Players = new List<PlayerScore>();
        public readonly PlayerScore Total = new PlayerScore();
        public readonly string Code;
        public readonly int Hand;

        public RoomScores(string code, int hand, RoomBuyIn[] entries, RoomMember[] members = null, RoomMember[] observers = null)
        {
            Code = code;
            Hand = hand;
            // A reconnect retains the server-issued visit number. A new admission
            // never inherits a previous player's score, even under the same name.
            var byVisit = new Dictionary<int, PlayerScore>();
            foreach (var entry in entries)
            {
                if (!byVisit.TryGetValue(entry.Visit, out var player))
                {
                    player = new PlayerScore();
                    player.Watching = observers != null && Array.Exists(observers, m => m.Visit == entry.Visit);
                    player.HasLeft = !player.Watching && members != null && !Array.Exists(members, m => m.Visit == entry.Visit);
                    byVisit.Add(entry.Visit, player);
                    Players.Add(player);
                }
                player.Add(entry);
                Total.Add(entry);
            }
            // Current participants go first so returning players and the former owner
            // of the same name can both be identified by their visit number.
            Players.Sort((a, b) => a.HasLeft == b.HasLeft ? a.Visit.CompareTo(b.Visit) : a.HasLeft ? 1 : -1);
        }

        public static string LocalTime(long timestamp, string format) => timestamp <= 0 ? "" :
            DateTimeOffset.FromUnixTimeSeconds(timestamp).ToLocalTime().ToString(format, CultureInfo.InvariantCulture);

        // Each row has a type so spreadsheet users can filter summaries separately from entries.
        public string ToCsv(int? visit = null)
        {
            if (!RoomProtocol.Digits(Code, 6, 6)) throw new FormatException("无效的房间号");
            PlayerScore selected = null;
            if (visit.HasValue)
                selected = Players.Find(player => player.Visit == visit.Value)
                    ?? throw new ArgumentException("找不到该次入座记录");
            var csv = new StringBuilder();
            csv.Append("记录类型,房间号,截至第几手,入座序号,玩家,状态,带入次数,带入,已带出,在桌余额,本手待结算,净盈亏,已结算手数,座位,带入方式,起始手,最后参与手,带入时间,带出时间\r\n");
            if (selected == null)
                csv.AppendFormat(CultureInfo.InvariantCulture, "房间合计,{0},{1},,{2} 人次,,{3},{4},{5},{6},{7},{8},,,,,,,\r\n",
                    Code, Hand, Players.Count, Total.Entries.Count, Total.BuyIn, Total.CashOut, Total.Balance, Total.Pending, Total.Net);
            foreach (var player in Players)
            {
                if (selected != null && selected != player) continue;
                // Use the room's allowlist before placing a nickname in a CSV field.
                if (!RoomProtocol.ValidName(player.Nick))
                    throw new FormatException("无效的积分记录");
                csv.AppendFormat(CultureInfo.InvariantCulture,
                    "玩家汇总,{0},{1},{11},{2},{3},{4},{5},{6},{7},{8},{9},{10},,,,,,\r\n",
                    Code, Hand, player.Nick, player.Status, player.Entries.Count, player.BuyIn,
                    player.CashOut, player.Balance, player.Pending, player.Net, player.Hands, player.Visit);
            }
            foreach (var entry in (selected ?? Total).Entries)
            {
                if (!RoomProtocol.ValidName(entry.Nick)) throw new FormatException("无效的玩家昵称");
                csv.AppendFormat(CultureInfo.InvariantCulture,
                    "带入明细,{0},{1},{16},{2},{3},1,{4},{5},{6},{7},{8},{9},{10},{11},{12},{13},{14},{15}\r\n",
                    Code, Hand, entry.Nick, entry.StatusText, entry.Amount, entry.CashOut,
                    entry.Balance, entry.Pending, entry.Net, entry.Hands, entry.Seat,
                    entry.Late ? "中途入座" : "开桌", entry.FirstHand, entry.LastHand,
                    LocalTime(entry.StartedAt, "yyyy-MM-dd HH:mm:ss"), LocalTime(entry.ClosedAt, "yyyy-MM-dd HH:mm:ss"), entry.Visit);
            }
            return csv.ToString();
        }
    }
}
