using UnityEngine;

namespace Holdem
{
    // All values are local to the safe playing field. The betting rail never
    // participates in centring, and a vacant seat keeps its point on the ring.
    internal sealed class TableLayout
    {
        public readonly Vector2[] Points = new Vector2[Practice.Maximum];
        public readonly Vector2 Hand, Board, Wager;
        public readonly float Diameter, Hero, Pocket, Card, RankHeight, ClockHeight, WagerHeight;
        public readonly float MaxWagerWidth, ChipDiameter;
        readonly int poolCount, columns;
        readonly float poolGap, poolWidth, poolHeight;
        public readonly Rect PoolBounds;
        public const float ToolMargin = 8, SmallTool = 44;

        public static float Scale(float width, float height, float pixelRatio, out bool portrait, out bool compact)
        {
            portrait = width / height < 1.18f;
            compact = !portrait && (height / pixelRatio < 550 || width / pixelRatio < 940);
            float baseWidth = portrait ? 390 : compact ? 682 : 1200;
            float baseHeight = portrait ? 680 : compact ? 375 : 720;
            return Mathf.Max(.1f, Mathf.Min(width / baseWidth, height / baseHeight));
        }

        // Reserve a clock, a fixed gap, two CJK characters and one to four digits.
        public const float ClockGap = 4;
        public float ClockFont => ClockHeight * .53f;
        public float ClockIcon => ClockFont * 1.1f;
        public float ClockPadding => ClockHeight * .235f;
        public float CountdownWidth(int seconds)
        {
            int digits = seconds >= 1000 ? 4 : seconds >= 100 ? 3 : seconds >= 10 ? 2 : 1;
            // Allow for the font's bold metrics and UI Toolkit's pixel rounding.
            float caption = ClockFont * (2.69f + .61f * digits) + 4;
            return ClockPadding * 2 + ClockIcon + ClockGap + caption;
        }

        public static float Header(bool portrait, bool compact) => portrait ? 66 : compact ? 51 : 76;

        public static Rect Field(float width, float height, bool portrait, bool compact, out float lane)
        {
            lane = compact ? Mathf.Clamp(width * .232f, 184, 242) : 0;
            float y = Header(portrait, compact);
            float h = height - y - (compact ? 0 : portrait ? 200 : 128);
            float w = Mathf.Min(width - lane, portrait ? 610 : h * 2.64f);
            return new Rect((width - lane - w) / 2, y, w, h);
        }

        public TableLayout(float w, float h, bool portrait, bool compact, int layers, float density = 1f)
        {
            bool small = portrait || compact;
            // Snap once per layout so moving a chip to a fractional position
            // cannot change its rendered width by a pixel between pot tiers.
            ChipDiameter = Mathf.Max(1, Mathf.Round((small ? 13f : 19f) * density)) / density;
            float d = Diameter = portrait ? Mathf.Min(w * .183f, Mathf.Max(44, (h - 96) / 5.72f), 96) :
                Mathf.Min(w * .111f, h * .196f, compact ? 80 : 118);
            float hd = Hero = d * (portrait ? 1.068f : 1.07f);
            float cw = Pocket = Mathf.Min(hd * .735f, w * (portrait ? .128f : .064f), h * (portrait ? .101f : .149f));
            RankHeight = Mathf.Clamp(cw * .342f, 14, 33);
            float heroY = h - Mathf.Max(hd * .61f, cw * 1.36f * .54f + RankHeight +
                Mathf.Max(portrait && h > 400 ? 12 : 7, cw * .14f));
            float timer = ClockHeight = Mathf.Max(d < 53 ? 15.5f : 17, hd * .243f);
            float north = portrait ? Mathf.Max(h * .105f, d * .5f + timer + 3) :
                Mathf.Max(h * .147f, d * .5f + timer + 2);
            float belowTools = (small ? 5 + SmallTool * 2 : 10 + 48 * 2) + 10 + d * .45f + timer;
            bool shortPhone = portrait && h < 466;
            float shoulder = ToolMargin + SmallTool + d * .705f + 6;
            float upper = shortPhone ? north + d * .975f + timer + 3 : Mathf.Max(h * .254f, belowTools);
            float lower = Mathf.Min(h * .723f, heroY - hd * .45f - timer - d * .54f - 6);
            float mid = portrait ? (upper + lower) / 2 : Mathf.Max(h * .49f, belowTools);
            Points[1] = portrait ? new Vector2(.125f * w, lower) : new Vector2(.166f * w, h * .812f);
            Points[2] = new Vector2((portrait ? .125f : .092f) * w, mid);
            Points[3] = portrait ? new Vector2(shortPhone ? shoulder : w * .125f, upper) : new Vector2(.202f * w, north);
            Points[4] = new Vector2((portrait ? .363f : .396f) * w, north);
            Points[5] = new Vector2((portrait ? .637f : .604f) * w, north);
            Points[6] = portrait ? new Vector2(shortPhone ? w - shoulder : w * .854f, upper) : new Vector2(.798f * w, north);
            Points[7] = new Vector2((portrait ? .854f : .905f) * w, mid);
            Points[8] = portrait ? new Vector2(.854f * w, lower) : new Vector2(.842f * w, h * .812f);

            // Include the halo and the rotated outer edge of the pocket in the span.
            float anchor = (Points[1].x + Points[8].x) * .5f;
            float halfHead = hd * .54f, halfPair = cw * 1.138f, gap = Mathf.Max(10, d * .15f);
            Points[0] = new Vector2(anchor - halfPair - gap * .5f, heroY);
            Hand = new Vector2(anchor + halfHead + gap * .5f, heroY + cw * .017f);
            WagerHeight = Mathf.Clamp(hd * .257f, 20, 42);
            MaxWagerWidth = 2 * (gap + halfPair - 5);
            Wager = new Vector2(Hand.x, Hand.y - cw * .718f - Mathf.Clamp(d * .075f, 5, 14) - WagerHeight * .5f);
            float boardY = portrait ? mid : h * (compact ? .455f : .435f);
            float nominal = Mathf.Min(w * (portrait ? .083f : .082f), h * (compact ? .161f : .15f));
            // Multiple side pots may need several rows. Reserve that space without
            // moving any seats, the private cards or the action area.
            int rows = portrait && layers > 3 ? (layers + 2) / 3 : compact && layers > 4 ? 2 : 1;
            float reserve = rows * (portrait ? (shortPhone ? 30 : 34) : compact ? 28 : 40) + 6;
            float bottom = Wager.y - WagerHeight / 2 - reserve;
            float top = north + d / 2 + (small ? 26 : 40);
            // Inset upper seats on short portrait screens can project over the
            // first board column. Allow their tilted backs the full lower rim.
            if (shortPhone) top = Mathf.Max(top, upper + d * .45f + 3);
            Card = Mathf.Min(nominal, Mathf.Max(28, (bottom - top) / 1.36f));
            Board = new Vector2(w / 2, Mathf.Min(boardY, bottom - Card * .68f));

            // Centre each row separately and reserve the entire chip group for
            // hit testing. The empty pot still provides a stable motion origin.
            poolCount = layers;
            poolGap = small ? 3 : 5;
            float start = Board.y + Card * .68f + poolGap;
            float space = Wager.y - WagerHeight * .5f - poolGap - start;
            if (layers == 0)
            {
                PoolBounds = new Rect(w / 2, start + space / 2, 0, 0);
                return;
            }
            columns = (layers + rows - 1) / rows;
            // Leave the lower side seats enough space for a four-digit clock.
            float limit = portrait ? w * .708f - Mathf.Max(d * 1.25f + 7,
                CountdownWidth(QuickTable.MaxAwaySeconds) + 3) : w * .516f;
            poolWidth = Mathf.Min(small ? 138 : 188, (limit - (columns - 1) * poolGap) / columns);
            poolHeight = Mathf.Min(small ? 42 : 54, (space - (rows - 1) * poolGap) / rows);
            float totalW = columns * (poolWidth + poolGap) - poolGap;
            float totalH = rows * (poolHeight + poolGap) - poolGap;
            start += Mathf.Min((space - totalH) * .5f, poolGap * 1.5f);
            PoolBounds = new Rect((w - totalW) / 2, start, totalW, totalH);
        }

        public Rect PoolAt(int index)
        {
            int row = index / columns, col = index % columns;
            int across = Mathf.Min(columns, poolCount - row * columns);
            float cx = Board.x + (col - (across - 1) * .5f) * (poolWidth + poolGap);
            return new Rect(cx - poolWidth / 2, PoolBounds.y + row * (poolHeight + poolGap), poolWidth, poolHeight);
        }

        // A narrow side-pot tile shares its top row with the title. Leave
        // enough space for a full chip and three overlapping rows above the amount.
        public Rect SidePotGraphic(Rect tile)
        {
            bool tight = tile.width < 84;
            float w = Mathf.Min(tile.width * .39f, tile.height * 1.48f);
            float h = tight ? Mathf.Max(ChipDiameter + 3, tile.height * .46f) : tile.height * .85f;
            return new Rect(2, tight ? 1.5f : (tile.height - h) / 2, w, h);
        }

        // Only the gaps shrink to fit a crowded side pot. Each row remains
        // centred even when the last row contains fewer chips.
        internal readonly struct ChipPile
        {
            public readonly int Count, Columns;
            public readonly float Diameter;
            readonly int rows;
            readonly float stepX, stepY;

            public ChipPile(int amount, float diameter, float width, float height)
            {
                Diameter = diameter;
                Count = PotLayer.ChipCount(amount);
                Columns = Count <= 1 ? 1 : Count <= 5 ? 3 : Count < 20 ? 4 : 5;
                rows = (Count + Columns - 1) / Columns;
                stepX = Columns <= 1 ? 0 : Mathf.Clamp((width - diameter) / (Columns - 1), 0, .65f * diameter);
                stepY = rows <= 1 ? 0 : Mathf.Clamp((height - diameter) / (rows - 1), 0, .34f * diameter);
            }

            public Vector2 Offset(int index)
            {
                int row = index / Columns, across = Mathf.Min(Columns, Count - row * Columns);
                return new Vector2((index % Columns - (across - 1) * .5f) * stepX,
                    (row - (rows - 1) * .5f) * stepY);
            }
        }

        // Size the plaque from the complete formatted number. The centre belongs
        // to all five board slots, including slots that are still empty.
        public readonly struct PotBadge
        {
            public readonly Rect Bounds;
            public readonly float Size, Split, Padding;
            public readonly bool Framed;

            public PotBadge(TableLayout table, bool portrait, string amount)
            {
                float size = Mathf.Clamp(table.Card * (portrait ? .51f : .344f), 14, 38);
                float digits = 0;
                foreach (char c in amount) digits += c == ',' ? .32f : .604f;
                float bottom = table.Board.y - table.Card * .68f - Mathf.Max(3, size * .19f);
                float space = table.Board.x * (portrait ? .98f : 1.1f);
                // North seats restrict height on wide phones. On a short portrait
                // table the left shoulder's card backs can also project inwards.
                for (int i = 3; i <= 6; ++i)
                {
                    Vector2 seat = table.Points[i];
                    float reach = table.Diameter * (seat.x < table.Board.x ? .71f : .62f);
                    float between = 2 * (Mathf.Abs(seat.x - table.Board.x) - reach - 4);
                    float below = (bottom - seat.y - table.Diameter * .5f - 4) / 1.32f;
                    if (size <= below || size * (digits + 3.2f) <= between) continue;
                    if (below >= 12 && below > between / (digits + 2.64f)) size = below;
                    else space = Mathf.Min(space, between);
                }

                float pad = Mathf.Clamp((space / size - digits - 2.20f) / 2, .22f, .5f);
                float units = 2.20f + pad * 2 + digits;
                Framed = space >= units * 12;
                if (!Framed)
                {
                    // Last resort on a very tight table: single outlined line.
                    units = digits + 1.84f;
                    pad = 0;
                }
                Size = Mathf.Min(size, Mathf.Max(11, space / units));
                Padding = pad * Size;
                Split = Padding + (Framed ? 1.84f : 1.64f) * Size;
                float width = units * Size, height = Size * (Framed ? 1.32f : 1.15f);
                Bounds = new Rect(table.Board.x - width / 2, bottom - height, width, height);
            }
        }

        // Slide along a side of the recipient, keeping the arrow directly
        // opposite the centre of the face. Never push a wide bubble outwards
        // to make it fit: the caller can try a shorter nickname first.
        internal static Rect AttachedReaction(Rect face, float w, float h, float fieldW, float fieldH,
            System.Func<Rect, bool> clear)
        {
            const float gap = 9, margin = 4;
            if (w + 2 * margin > fieldW || h + 2 * margin > fieldH) return default;
            var c = face.center;
            for (int side = 0; side < 4; side++)
            {
                bool beside = side < 2;
                bool positive = beside ? c.x < fieldW / 2 : c.y < fieldH / 2;
                if (side % 2 != 0) positive = !positive;
                float slide = Mathf.Max(0, (beside ? h : w) / 2 - 10);
                int steps = Mathf.CeilToInt(slide / 4);
                for (int k = 0; k <= steps * 2; k++)
                {
                    float offset = Mathf.Min(slide, ((k + 1) / 2) * 4) * (k % 2 == 0 ? 1 : -1);
                    float x = beside ? (positive ? face.xMax + gap : face.xMin - w - gap) :
                        Mathf.Clamp(c.x - w / 2 + offset, margin, fieldW - w - margin);
                    float y = beside ? Mathf.Clamp(c.y - h / 2 + offset, margin, fieldH - h - margin) :
                        (positive ? face.yMax + gap : face.yMin - h - gap);
                    var candidate = new Rect(x, y, w, h);
                    if (candidate.xMin < margin || candidate.yMin < margin ||
                        candidate.xMax > fieldW - margin || candidate.yMax > fieldH - margin) break;
                    if (Mathf.Abs(beside ? candidate.center.y - c.y : candidate.center.x - c.x) > slide + .01f) continue;
                    if (clear(candidate)) return candidate;
                }
            }
            return default;
        }

        // Normal displacement changes only arc height, never progress along the path.
        internal static Vector2 ReactionPoint(Vector2 a, Vector2 b, float t, float w, float h, float size)
        {
            float u = Mathf.SmoothStep(0, 1, t);
            Vector2 mid = (a + b) * .5f;
            Vector2 normal = Vector2.Perpendicular(b - a).normalized;
            if (Mathf.Abs(normal.y) > .45f ? normal.y > 0 : (mid.x - w * .5f) * normal.x > 0)
                normal = -normal;
            float rise = Mathf.Min(48, Vector2.Distance(a, b) * .10f);
            // Keep the control point inside the field to avoid clipping at the top.
            var control = mid + normal * (2 * rise);
            if (control.y < size / 2 || control.y > h - size / 2 || control.x < size / 2 || control.x > w - size / 2)
                normal = -normal;
            return Vector2.Lerp(a, b, u) + normal * (4 * rise * u * (1 - u));
        }

        // Idle quick tables have a shorter field and no corner tools. Keep
        // the same clockwise slots and viewer rotation as an active table.
        internal static Vector2 IdlePosition(int slot, float w, float h, bool portrait)
        {
            float left = portrait ? .12f : .09f, edge = portrait ? .117f : .16f;
            float x, y;
            switch (slot)
            {
                case 0: x = .5f; y = 1 - edge; break;
                case 1: x = portrait ? left : .17f; y = portrait ? .70f : .815f; break;
                case 2: x = left; y = .5f; break;
                case 3: x = portrait ? left : .20f; y = portrait ? .30f : edge; break;
                case 4: x = portrait ? .36f : .395f; y = edge; break;
                default:
                    var mirror = IdlePosition(Practice.Maximum - slot, w, h, portrait);
                    return new Vector2(w - mirror.x, mirror.y);
            }
            return new Vector2(w * x, h * y);
        }

        public Vector2 Position(TableView view, int index)
        {
            int slot = RoomProtocol.DisplaySlot(view.StartingSeat(index), view.Spectating ? 0 : view.StartingSeat(0));
            if (view.Spectating && slot == 0) return new Vector2(Board.x, Points[0].y);
            return Points[slot];
        }
    }
}
