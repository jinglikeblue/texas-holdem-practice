using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // The hand is immutable history. Quick-table occupancy can change several
    // times during that hand, including repeated reuse of one physical seat.
    public sealed partial class PracticeGame
    {
        readonly bool[] occupiedByHand = new bool[RoomProtocol.MaxSeats];
        readonly RoomMember[] currentOccupants = new RoomMember[RoomProtocol.MaxSeats];
        int quickAnchor;
        bool hasReleasedBets;

        static int PhysicalSlot(int seat, int capacity) =>
            (seat - 1) * RoomProtocol.MaxSeats / capacity;

        void ReadQuickOccupants()
        {
            Array.Clear(currentOccupants, 0, currentOccupants.Length);
            quickAnchor = 0;
            foreach (var m in room.Members)
            {
                if (m.Id < 1 || m.Id > room.Table.Capacity || m.Spectating || m.Left) continue;
                int slot = PhysicalSlot(m.Id, room.Table.Capacity);
                currentOccupants[slot] = m;
                // Waiting players receive a public frame (You == 0) but still
                // own a real seat, which must point down in their own view.
                if (m.Visit == room.YouVisit) quickAnchor = slot;
            }
        }

        void PrepareOccupancy(TableView view)
        {
            spots.ExtraSeats.Clear();
            Array.Clear(spots.Absent, 0, spots.Absent.Length);
            hasReleasedBets = false;
            if (!OnlineTable || !QuickRoom) return;
            ReadQuickOccupants();
            Array.Clear(occupiedByHand, 0, occupiedByHand.Length);
            for (int i = 0; i < view.Seats.Length; i++)
            {
                int slot = view.StartingSeat(i);
                var occupant = currentOccupants[slot];
                if (occupant != null && room.Visits != null && i < room.Visits.Length &&
                    occupant.Visit == room.Visits[i] && !occupant.Waiting)
                {
                    occupiedByHand[slot] = true;
                    continue;
                }
                spots.Absent[i] = true;
                if (view.Seats[i].Round > 0) hasReleasedBets = true;
            }
        }

        Vector2 QuickCenter(int slot)
        {
            int relative = RoomProtocol.DisplaySlot(slot, quickAnchor);
            return relative == 0 ? new Vector2(layout.Board.x, layout.Points[0].y) : layout.Points[relative];
        }

        void DrawQuickOccupancy(VisualElement table)
        {
            if (!OnlineTable || !QuickRoom) return;
            for (int id = 1; id <= room.Table.Capacity; id++)
            {
                int slot = PhysicalSlot(id, room.Table.Capacity);
                var occupant = currentOccupants[slot];
                // Only idle tables show vacant seats. During a hand leave their
                // space free for bets and reactions, without moving other seats.
                if (occupant == null || occupiedByHand[slot]) continue;
                float d = occupant.Visit == room.YouVisit ? layout.Hero : layout.Diameter;
                var rect = DrawOpenSeat(table, id, slot, occupant, QuickCenter(slot), d, idle:false);
                spots.ExtraSeats.Add(rect);
            }
        }

        bool OverlapsQuickSeat(Rect area) => spots.OverlapsExtraSeat(area);

        // Seats outside this deal never get a wager, action clock, blind, deal
        // animation or a reaction target. Keep the blue clock outside the gray disk.
        Rect DrawOpenSeat(VisualElement parent, int id, int slot, RoomMember member, Vector2 center,
            float diameter, bool idle)
        {
            if (member == null)
            {
                float size = diameter * .80f;
                QuickIcon(parent, 0, center.x, center.y, size).name = "quick-empty-" + id;
                return new Rect(center.x - size / 2, center.y - size / 2, size, size);
            }

            bool waiting = member.Connected && (!idle || member.Waiting);
            bool mine = member.Visit == room.YouVisit;
            string prefix = waiting ? "quick-wait-" : "quick-idle-";
            float d = Mathf.Round(diameter * density) / density;
            float x = center.x - d / 2, y = center.y - d / 2, line = d < 85 ? 2 : 2.5f;
            float inner = d - 2 * line;
            Color rim = waiting ? Hex(0xB5B5B5) : member.Connected ? Mint : Loss;
            var disc = Box(parent, x, y, d, d, waiting ? Hex(0x303030) : Hex(0x123C33), d / 2);
            disc.name = prefix + id;
            disc.style.overflow = Overflow.Hidden;
            Border(disc, rim, line);
            Color background = Hex(PortraitColors[slot]);
            if (waiting)
            {
                float gray = background.r * .2126f + background.g * .7152f + background.b * .0722f;
                background = new Color(gray, gray, gray, 1);
            }
            var top = Box(disc, 0, 0, inner, inner * .464f, background);
            top.style.overflow = Overflow.Hidden;
            float artSize = inner * .636f;
            var face = Box(top, (inner - artSize) / 2, -inner * .028f, artSize, artSize, Clear);
            face.name = prefix + "avatar-" + id;
            var art = SeatPortrait(slot);
            face.style.backgroundImage = new StyleBackground(waiting ? GrayArtwork(art) : art);
            if (!member.Connected) top.style.opacity = .58f;

            float fs = Mathf.Clamp(d * .148f, 9, 20);
            var nick = Text(parent, member.Nick, x + .075f * d, y + .46f * d, .85f * d,
                .16f * d, fs, waiting ? Color.white : White, TextAnchor.MiddleCenter, true);
            nick.name = prefix + "nick-" + id;
            FitNickname(nick, member.Nick, .85f * d, fs, true);
            string amount = member.Stack.ToString("N0");
            if (amount.Length * fs * .60f > d * .80f) amount = member.Stack.ToString();
            float number = Mathf.Min(fs * 1.03f, d * .80f / (amount.Length * .63f));
            Text(parent, amount, x + .1f * d, y + .618f * d, .80f * d, .17f * d, number,
                waiting ? Hex(0xE1E1E1) : Gold, TextAnchor.MiddleCenter, true).name = prefix + "balance-" + id;

            float badgeWidth = Mathf.Max(42, d * .71f);
            float badgeHeight = Mathf.Max(14, d * .226f);
            float badgeTop = y + .80f * d;
            if (waiting)
            {
                var ink = Hex(0x113E56);
                var badge = Box(parent, center.x - badgeWidth / 2, badgeTop,
                    badgeWidth, badgeHeight, Hex(0xA9E3FF), badgeHeight / 2);
                badge.name = prefix + "badge-" + id;
                Border(badge, Hex(0x0F3A46));
                float clock = badgeWidth * .184f;
                SmallClock(badge, badgeWidth * .072f, (badgeHeight - clock) / 2 - 1, clock, ink);
                Text(badge, "待发牌", badgeWidth * .26f, -.8f, badgeWidth * .656f, badgeHeight - 1,
                    badgeWidth * .204f, ink, TextAnchor.MiddleCenter, true).name = prefix + "state-" + id;
            }
            else
            {
                string status = !member.Connected ? "已掉线" : member.Away ? "暂离中" : "等人中";
                Text(parent, status, x, y + .772f * d, d, .17f * d,
                    Mathf.Clamp(d * .127f, 8, 16), rim, TextAnchor.MiddleCenter, true).name = prefix + "state-" + id;
            }

            float left = x;
            if (mine)
            {
                float size = Mathf.Max(13, d * .222f);
                left = Mathf.Min(x - d * .035f, center.x - badgeWidth / 2 - size + 1);
                var mark = Text(parent, "你", left, y + d * .67f, size, size, size * .60f,
                    Hex(0x222222), TextAnchor.MiddleCenter, true);
                mark.name = "my-seat";
                Round(mark, size / 2);
                mark.style.backgroundColor = Color.white;
            }
            return Rect.MinMaxRect(left, y, x + d, Mathf.Max(y + d, badgeTop + badgeHeight));
        }
    }
}
