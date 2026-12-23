using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // A physical card has a unique ID. Keying by that ID distinguishes equal ranks in different suits.
    internal sealed class WinnerDisplay
    {
        readonly List<int> labelled = new List<int>();
        readonly string[] categories;
        readonly Seat[] seats;
        readonly ulong[] masks;
        readonly List<ulong> groups = new List<ulong>();
        public int Focus { get; private set; }
        public bool Alternating => groups.Count > 1;
        public int CurrentSeat => labelled.Find(InFocus);

        public WinnerDisplay(TableView result)
        {
            seats = result.Seats;
            categories = new string[seats.Length];
            masks = new ulong[seats.Length];
            // Main pot first. One player may receive several pots, or several winners may play the board.
            foreach (var pot in result.Pots)
            foreach (int seat in pot.Winners)
            {
                if (HasLabel(seat) || !result.TryGetWinner(seat, out var win)) continue;
                labelled.Add(seat);
                categories[seat] = win.Category;
                foreach (int card in win.BestFive) masks[seat] |= 1UL << card;
                if (!groups.Contains(masks[seat])) groups.Add(masks[seat]);
            }
            // Other shown hands get a label, never a turn in the winning-card rotation.
            for (int seat = 0; seat < seats.Length; seat++)
                if (!HasLabel(seat) && result.TryGetShowdownCategory(seat, out categories[seat]))
                    labelled.Add(seat);
        }

        // Share the existing five seconds between distinct hands. No extra delay for side pots.
        public void Select(float fraction)
        {
            if (groups.Count > 1)
                Focus = Mathf.Clamp(Mathf.FloorToInt(fraction * groups.Count), 0, groups.Count - 1);
        }

        public CardTone Tone(int value)
        {
            if (value < 0 || groups.Count == 0 || groups[Focus] == 0) return CardTone.Normal;
            return (groups[Focus] & (1UL << value)) != 0 ? CardTone.Best : CardTone.Gray;
        }

        public bool HasLabel(int seat) => categories[seat] != null;
        public bool InFocus(int seat) => seats[seat].Award > 0 && groups.Count > 0 && masks[seat] == groups[Focus];

        public void Draw(VisualElement table, TableSpots spots, float w, float h, bool portrait, bool compact, Rect menu = default)
        {
            bool small = portrait || compact;
            bool dense = small && spots.Count >= 7;
            var used = new List<Rect>();
            var order = labelled;
            if (menu.width > 0)
            {
                used.Add(menu);
                // The top row has the least clearance above the board. Allocate
                // that row first, in physical order, before side seats take its
                // remaining gaps. Winner rotation keeps its original pot order.
                order = new List<int>(labelled);
                order.Sort((a, b) => {
                    var left = spots.Centers[a];
                    var right = spots.Centers[b];
                    int row = left.y.CompareTo(right.y);
                    return row != 0 ? row : left.x.CompareTo(right.x);
                });
            }
            if (spots.HeroResult.width > 0 && HasLabel(0)) used.Add(spots.HeroResult);
            foreach (int seat in order)
            {
                if (spots.Absent[seat]) continue;
                var category = categories[seat];
                int net = seats[seat].Net;
                string delta = net.ToString("+#,0;-#,0;0");
                bool focus = InFocus(seat);
                string label = dense && net != 0 ? delta : (net > 0 ? "净赢 " : net < 0 ? "净亏 " : "持平 ") + delta;
                // The personal result occupies the now-empty wager area. Other
                // labels follow their actual seat rather than a contiguous index.
                var slot = seat == 0 && spots.HeroResult.width > 0 ?
                    new Slot { Area = spots.HeroResult, Stacked = true, Size = small ? 13 : 17 } :
                    Position(spots, seat, w, h, small, used, category.Length, delta.Length, dense && net != 0);
                var bounds = slot.Area;
                used.Add(bounds);
                spots.Results[seat] = bounds;
                // Sign determines the colour, independent of who took the main or a side pot.
                Color accent = net > 0 ? Profit : net < 0 ? Loss : White;
                Color fill = net > 0 ? Hex(0x0B3926) : net < 0 ? Hex(0x401D23) : Hex(0x243634);
                Color rim = Color.Lerp(fill, accent, focus ? .9f : .52f);
                if (dense)
                {
                    // A small pointer makes the owner unambiguous between two neighbouring rows.
                    Vector2 at = spots.Centers[seat];
                    var pin = new Vector2(Mathf.Clamp(at.x, bounds.xMin, bounds.xMax),
                        Mathf.Clamp(at.y, bounds.yMin, bounds.yMax));
                    var tip = Box(table, pin.x - 3, pin.y - 3, 6, 6, rim);
                    tip.style.rotate = new Rotate(new Angle(45, AngleUnit.Degree));
                }
                var tag = Box(table, bounds.x, bounds.y, bounds.width, bounds.height,
                    fill, slot.Stacked ? 8 : bounds.height / 2);
                tag.name = (seats[seat].Award > 0 ? "winner-" : "showdown-") + seat;
                if (focus) tag.AddToClassList("winner-focus");
                float border = focus && !small ? 1.6f : 1;
                Border(tag, rim, border);
                float width = bounds.width - border * 2, height = bounds.height - border * 2;
                if (slot.Stacked)
                {
                    Text(tag, category, 0, 1, width, height * .5f, slot.Size, accent, TextAnchor.MiddleCenter, true);
                    Text(tag, label, 0, height * .5f - 1, width, height * .5f, slot.Size, accent, TextAnchor.MiddleCenter, true);
                }
                else
                {
                    float split = (category.Length + (dense ? .85f : 1.2f)) * slot.Size;
                    Text(tag, category, 1, 0, split - 1, height, slot.Size, accent, TextAnchor.MiddleCenter, true);
                    Box(tag, split, height * .28f, 1, height * .44f, Color.Lerp(fill, accent, .35f));
                    Text(tag, label, split, 0, width - split - 2, height, slot.Size, accent, TextAnchor.MiddleCenter, true);
                }
            }
        }

        struct Slot
        {
            public Rect Area;
            public float Size;
            public bool Stacked;
        }

        // Prefer the seat's old wager position. Search around its rim for a free spot when
        // a neighbouring seat, another prize, a card or the pot caption would cover the label.
        static Slot Position(TableSpots spots, int seat, float w, float h, bool small, List<Rect> used,
            int categoryLength, int amountLength, bool brief)
        {
            Vector2 at = spots.Centers[seat], preferred = spots.Wagers[seat];
            float best = float.MaxValue, radius = spots.Radii[seat];
            Slot chosen = default;
            for (int variant = 0; variant < (small ? 6 : 4); variant++)
            {
                bool stacked = (variant % 2 == 0) == small;
                float size = (small ? 13 : 17) - 1.6f * (variant / 2);
                float number = (brief ? 0 : 2.5f) + amountLength * .64f;
                float tw = Mathf.Ceil(size * (stacked ? Mathf.Max(categoryLength, number) + .94f : categoryLength + number + 2.4f));
                float th = Mathf.Ceil(size * (stacked ? 2.42f : 1.25f) + (small ? 4 : 6));
                var half = new Vector2(tw / 2, th / 2);
                // Three rings reach the gaps between seats on short portrait panels.
                for (int k = 0; k < 72; k++)
                {
                    int ring = k / 24;
                    float angle = (k % 24) * Mathf.PI / 12;
                    var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    var center = at + dir * (radius + 10 + ring * 17) + Vector2.Scale(dir, half);
                    var box = new Rect(Mathf.Clamp(center.x - half.x, 2, w - tw - 2),
                        Mathf.Clamp(center.y - half.y, 2, h - th - 2), tw, th);
                    float penalty = (box.center - preferred).sqrMagnitude + (variant + ring) * radius * radius;
                    if (penalty >= best) continue;
                    float cost = CollisionCost(spots, box, used);
                    penalty += cost * 10000;
                    if (penalty >= best) continue;
                    best = penalty;
                    chosen = new Slot { Area = box, Size = size, Stacked = stacked };
                }
                // If the ring samples are all blocked, a thin gap can still fit
                // the small stacked label. Search close to this seat only.
                if (!small || !stacked || variant != 4 || best < 1000000) continue;
                float extent = radius * 4;
                float minX = Mathf.Max(2, at.x - extent - half.x);
                float minY = Mathf.Max(2, at.y - extent - half.y);
                float maxX = Mathf.Min(w - tw - 2, at.x + extent - half.x);
                float maxY = Mathf.Min(h - th - 2, at.y + extent - half.y);
                for (float y = minY; y <= maxY; y += 4)
                for (float x = minX; x <= maxX; x += 4)
                {
                    var rect = new Rect(x, y, tw, th);
                    float score = (rect.center - preferred).sqrMagnitude + (rect.center - at).sqrMagnitude;
                    if (score >= best || CollisionCost(spots, rect, used) > 0) continue;
                    best = score;
                    chosen = new Slot { Area = rect, Size = size, Stacked = true };
                }
            }
            return chosen;
        }

        static float CollisionCost(TableSpots spots, Rect rect, List<Rect> used)
        {
            rect.xMin -= 3;
            rect.yMin -= 3;
            rect.xMax += 3;
            rect.yMax += 3;
            float cost = 0;
            foreach (Rect prior in used) if (rect.Overlaps(prior)) cost += 500;
            if (rect.Overlaps(spots.PotLabel) || rect.Overlaps(spots.HandLabel)) cost += 100;
            if (spots.OverlapsExtraSeat(rect)) cost += 500;
            if (rect.Overlaps(spots.Holes[0].Bounds) || rect.Overlaps(spots.Holes[1].Bounds)) cost += 500;
            foreach (var card in spots.Board) if (rect.Overlaps(card.Bounds)) cost += 500;
            bool small = spots.ChipSize < 16;
            if (rect.Overlaps(new Rect(0, 0, small ? 55 : 89, small ? 100 : 114)) ||
                rect.Overlaps(new Rect(spots.Board[2].Center.x * 2 - (small ? 54 : 74), 0,
                    small ? 54 : 74, small ? 100 : 115))) cost += 500;
            for (int i = 0; i < spots.Count; i++)
            {
                if (spots.Absent[i]) continue;
                if (rect.Overlaps(spots.Exposed[i])) cost += 500;
                Vector2 p = spots.Centers[i];
                var nearest = new Vector2(Mathf.Clamp(p.x, rect.xMin, rect.xMax), Mathf.Clamp(p.y, rect.yMin, rect.yMax));
                float overlap = spots.Radii[i] + 4 - (p - nearest).magnitude;
                if (overlap > 0) cost += overlap * overlap;
            }
            return cost;
        }
    }
}
