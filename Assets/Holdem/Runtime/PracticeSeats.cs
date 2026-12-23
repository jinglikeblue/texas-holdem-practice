using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Seat rectangles share the same local coordinates as cards, chip flights and
    // winner labels. Recalculate after a rotation, without resetting a turn.
    public sealed partial class PracticeGame
    {
        readonly Rect[] faceRegions = new Rect[Practice.Maximum];
        readonly Rect[] wagerRegions = new Rect[Practice.Maximum];
        readonly Texture2D[] portraits = new Texture2D[Practice.Maximum];
        float tableWidth, tableHeight;
        Rect actionBounds;
        VisualElement turnBadge;

        void ReleaseSeatBindings()
        {
            turnBadge = null;
            HidePoolDetail();
            picker = reactionLayer = selectedRim = null;
            actionBounds = default;
        }

        void PrepareSeatLayout(float width, float height)
        {
            tableWidth = width;
            tableHeight = height;
            spots.HeroResult = default;
            Array.Clear(spots.Exposed, 0, spots.Exposed.Length);
            Array.Clear(spots.Results, 0, spots.Results.Length);
            Array.Clear(faceRegions, 0, faceRegions.Length);
            Array.Clear(wagerRegions, 0, wagerRegions.Length);
            Array.Clear(spots.Holes, 0, spots.Holes.Length);
            Array.Clear(spots.Centers, 0, spots.Centers.Length);
            Array.Clear(spots.Radii, 0, spots.Radii.Length);
            Array.Clear(spots.Bets, 0, spots.Bets.Length);
            Array.Clear(spots.Wagers, 0, spots.Wagers.Length);
        }

        bool CanShowDecision(int index)
        {
            if (Reviewing || Motion != null || Collecting != null || View.Settled || ActionExpired) return false;
            if (!OnlineTable) return true;
            var actor = SeatMember(index);
            return !retrying && CurrentTurnReady && actor != null && actor.Connected && !actor.Away;
        }

        // Recenter the complete badge over its seat. Both marks ignore input,
        // and only the independent turn halo pulses.
        void DrawActionBadge(VisualElement table, TableView view)
        {
            int i = view.Actor;
            if (i < 0 || !CanShowDecision(i)) return;
            Rect face = faceRegions[i];
            float h = layout.ClockHeight;
            float w = 2.87f * h;
            float y = face.center.y - .45f * face.height - h;
            float x = face.center.x - w * .5f;
            actionBounds = new Rect(x, y, w, h);
            turnBadge = Box(table, x, y, w, h, Hex(0xFFDA8C), h / 2);
            turnBadge.name = "turn-clock";
            Border(turnBadge, Hex(0x173C31), 1.4f);
            float font = layout.ClockFont, labelX;
            var ink = Hex(0x36290E);
            if (ActionLimitMs > 0)
            {
                float diameter = layout.ClockIcon, inset = layout.ClockPadding - 1.4f;
                Icon(turnBadge, "countdown", inset, (h - diameter) / 2 - 1.4f, diameter, ink);
                labelX = inset + diameter + TableLayout.ClockGap;
            }
            else
            {
                float arrow = h * .43f;
                var mark = Box(turnBadge, h * .22f, (h - arrow) / 2 - 1.4f, arrow, arrow, Clear);
                mark.generateVisualContent += ctx => {
                    var p = ctx.painter2D;
                    p.fillColor = Ink;
                    p.BeginPath();
                    p.MoveTo(new Vector2(1, 0));
                    p.LineTo(new Vector2(arrow - 1, arrow / 2));
                    p.LineTo(new Vector2(1, arrow));
                    p.ClosePath();
                    p.Fill();
                };
                labelX = arrow + h * .18f;
            }
            elapsedLabel = Text(turnBadge, "", labelX, -1.4f, w - h * .85f, h, font,
                ink, TextAnchor.MiddleCenter, true);
            elapsedLabel.name = "action-seconds";
            RefreshActionBadge();
        }

        void RefreshActionBadge()
        {
            if (elapsedLabel == null || turnBadge == null) return;
            int ms = OnlineTable ? CurrentTurnMs : clock.Milliseconds;
            int limit = ActionLimitMs;
            int seconds = limit > 0 ? DecisionClock.RemainingSeconds(limit - ms) : DecisionClock.DisplaySecond(ms);
            if (limit > 0 && ms >= limit)
            {
                turnBadge.style.display = DisplayStyle.None;
                return;
            }
            if (lastClockValue == seconds) return;
            lastClockValue = seconds;
            // Keep the badge centred as the digit count changes.
            float h = actionBounds.height;
            float w = limit > 0 ? layout.CountdownWidth(seconds) :
                h * (2.60f + .32f * Mathf.Max(0, seconds.ToString().Length - 2));
            float x = faceRegions[View.Actor].center.x - w * .5f;
            actionBounds.x = x;
            actionBounds.width = w;
            turnBadge.style.left = x;
            turnBadge.style.width = w;
            elapsedLabel.style.width = limit > 0 ?
                w - 2 * layout.ClockPadding - layout.ClockIcon - TableLayout.ClockGap : w - h * .85f;
            elapsedLabel.text = (limit > 0 ? "剩 " : "") + seconds + " 秒";
            if (limit > 0) turnBadge.style.backgroundColor = Hex(seconds <= 10 ? 0xFFAB6D : 0xFFDA8C);
        }

        Vector2 SafeWager(int index, Vector2 origin, float width, float height)
        {
            // Keep the original bet position when clear. A bounded local search
            // favours the direction of the pot, including a small blind at the top.
            float angle = Mathf.Atan2(spots.Pot.y - origin.y, spots.Pot.x - origin.x);
            for (int ring = 0; ring < 16; ring++)
                for (int k = 0; k < (ring == 0 ? 1 : 12); k++)
                {
                    float a = angle + (k % 2 == 0 ? -1 : 1) * ((k + 1) / 2) * Mathf.PI / 6;
                    var p = origin + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (ring * (width > 20 ? 8 : 5));
                    Rect area = new Rect(p.x - width / 2, p.y - height / 2, width, height);
                    if (!SpaceIsFree(area, true)) continue;
                    wagerRegions[index] = area;
                    return p;
                }
            wagerRegions[index] = new Rect(origin.x - width / 2, origin.y - height / 2, width, height);
            return origin;
        }

        // Only the nine seat portraits and eight small picker PNGs opt into
        // CPU reads. Do not tint the original image or make the atlas readable.
        readonly Dictionary<Texture2D, Texture2D> grayArt = new Dictionary<Texture2D, Texture2D>();

        Texture2D GrayArtwork(Texture2D source)
        {
            if (source == null) return null;
            if (grayArt.TryGetValue(source, out var cached)) return cached;
            var pixels = source.GetPixels32();
            for (int i = 0; i < pixels.Length; i++)
            {
                var p = pixels[i];
                byte v = (byte)((54 * p.r + 183 * p.g + 19 * p.b + 128) >> 8);
                pixels[i] = new Color32(v, v, v, p.a);
            }
            var gray = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true) {
                name = source.name + "-gray", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            gray.SetPixels32(pixels);
            gray.Apply(true, true);
            grayArt.Add(source, gray);
            return gray;
        }

        void ReleaseGrayArtwork()
        {
            foreach (var copy in grayArt.Values) Destroy(copy);
            grayArt.Clear();
        }

        static void SmallClock(VisualElement parent, float x, float y, float size, Color color)
        {
            var clock = Box(parent, x, y, size, size, Clear, size / 2);
            float stroke = Mathf.Max(1, size * .11f);
            Border(clock, color, stroke);
            clock.generateVisualContent += ctx => {
                var r = ctx.visualElement.contentRect;
                var p = ctx.painter2D;
                p.strokeColor = color;
                p.lineWidth = stroke;
                p.BeginPath();
                p.MoveTo(r.center - new Vector2(0, r.height * .38f));
                p.LineTo(r.center);
                p.LineTo(r.center + new Vector2(r.width * .29f, r.height * .19f));
                p.Stroke();
            };
        }

        Texture2D SeatPortrait(int slot)
        {
            if (portraits[slot] == null)
                portraits[slot] = Resources.Load<Texture2D>("TableArt/Seat" + (slot + 1));
            return portraits[slot];
        }

        // The top half is the only emote target. The lower half is ordinary,
        // read-only text. No popup or action is bound to a stack or status.
        static readonly int[] PortraitColors = {
            0xF6C768, 0xC4ABE9, 0x75CBBB, 0x84BFE1, 0xE39273, 0x8D91DF, 0x78C0A0, 0x7BADCF, 0xEDB86C
        };

        void SeatDisc(VisualElement parent, TableView view, int i, Vector2 center, float d)
        {
            d = Mathf.Round(d * density) / density;
            float x = center.x - d / 2, y = center.y - d / 2;
            var seat = view.Seats[i];
            bool mine = i == 0 && !view.Spectating;
            bool small = portrait || compact;
            bool acting = view.Actor == i && CanShowDecision(i);
            bool shown = !mine && seat.Visible && !seat.Folded;
            bool shoved = shown && seat.Chips - seat.Refund - seat.Award == 0;
            var member = SeatMember(i);
            var state = SeatStyle.For(view, i, acting, Revealing);
            if (member?.Away == true && !view.Settled && (seat.Folded || seat.Chips > 0))
                state = new SeatStyle("暂离中", "close", 0xC9D7D3, 0x273F3B);
            if (seat.InPlay && OfflineSeat(view, i))
                state = new SeatStyle("已掉线", "close", 0xFFAF8D, 0x4A3329);
            if (OnlineTable && member == null && !view.Settled)
                state = new SeatStyle("已离桌", "close", 0xA7B4B3, 0x293F38);
            spots.Centers[i] = center;
            spots.Radii[i] = d / 2;
            faceRegions[i] = new Rect(x, y, d, d);
            bool won = view.Settled && !Revealing && seat.Award > 0;
            if (acting || (won && (winners == null || winners.InFocus(i))))
            {
                float gap = small ? 3 : 5;
                var ring = Box(parent, x - gap, y - gap, d + 2 * gap, d + 2 * gap, Clear, d);
                Border(ring, state.Accent, acting ? (small ? 2.1f : 3.2f) : (small ? 1.2f : 1.8f));
                if (acting) BindTurnHalo(ring, i);
            }

            // Clip the artwork inside the same circular frame on both clients.
            // Keep the balance label independent for each staged payout.
            float edge = small ? 2 : 3;
            float inner = d - 2 * edge;
            var disc = Box(parent, x, y, d, d, state.Fill, d / 2);
            disc.name = "seat-" + i;
            disc.style.overflow = Overflow.Hidden;
            Border(disc, state.Accent, edge);
            var upper = Box(disc, 0, 0, inner, inner * .464f, Hex(PortraitColors[view.StartingSeat(i)]));
            upper.style.overflow = Overflow.Hidden;
            float artSize = inner * .636f;
            var face = Box(upper, (inner - artSize) / 2, -inner * .028f, artSize, artSize, Clear);
            face.name = "avatar-" + i;
            face.style.backgroundImage = new StyleBackground(SeatPortrait(view.StartingSeat(i)));
            if (seat.Folded || member?.Away == true || (OnlineTable && member?.Connected != true))
                upper.style.opacity = .58f;

            // Public pairs take the upper portion of the seat. Keep the name
            // between the two position / action badges on the bottom rim.
            if (!mine) DrawOpponentPocket(parent, view, i, faceRegions[i]);
            string nick = view.PlayerName(i);
            float nameSize = Mathf.Min(20, Mathf.Max(10.5f, d * .137f));
            // The larger pair can cover an all-in zero stack. A covering
            // player's remaining chips stay visible next to their name.
            bool readout = shown && !shoved;
            bool position = i == view.Button || i == view.Small || i == view.Big;
            float nameX = shown ? .20f : .069f;
            float nameW = shown ? .60f : .862f;
            float moneyX = .075f, moneyW = .85f;
            float balanceSize = Mathf.Min(21, Mathf.Max(10.6f, d * .154f));
            if (readout)
            {
                Box(parent, x - .12f * d, y + .80f * d, 1.24f * d, .20f * d, state.Fill, .07f * d);
                nameX = position ? .10f : -.10f;
                float right = state.Icon.Length > 0 ? .90f : 1.10f;
                float nameUnits = Mathf.Min(4.7f, nick.Length * (HasChinese(nick) ? 1.04f : .82f));
                float moneyUnits = seat.Chips.ToString("N0").Length * .60f;
                nameW = (right - nameX - .025f) * nameUnits / (nameUnits + moneyUnits);
                moneyX = nameX + nameW + .025f;
                moneyW = right - moneyX;
                balanceSize = Mathf.Min(d * .145f, moneyW * d / moneyUnits);
            }
            if (shown) nameSize = Mathf.Min(nameSize, d * .15f);
            var label = Text(parent, nick, x + nameX * d, y + (shown ? .807f : .463f) * d, nameW * d,
                (shown ? .18f : .16f) * d, nameSize, seat.Folded ? Muted : White, TextAnchor.MiddleCenter, true);
            label.name = "nick-" + i;
            FitNickname(label, nick, nameW * d, nameSize, true);
            var balance = Text(parent, seat.Chips.ToString("N0"), x + moneyX * d, y + (readout ? .81f : .616f) * d,
                d * moneyW, d * .173f, balanceSize, seat.Folded ? Muted : Gold, TextAnchor.MiddleCenter, true);
            balance.name = "balance-" + i;
            Paying?.Bind(i, balance, "", center);
            if (shoved) balance.style.display = DisplayStyle.None;
            string caption = state.Caption.Length > 0 ? state.Caption : "等待";
            if (!mine && small && !acting && !view.Settled && !seat.Folded &&
                seat.Round > 0 && Motion?.Bettor != i && Collecting == null)
                caption += " " + seat.Round;
            float units = 0;
            foreach (var c in caption) units += c > 255 ? 1 : c == ' ' ? .3f : .58f;
            float font = Mathf.Min(Mathf.Clamp(d * .12f, 9.4f, 17), d * .648f / units);
            var status = Text(parent, caption, x + .14f * d, y + .779f * d, .72f * d, .155f * d,
                font, state.Accent, TextAnchor.MiddleCenter, true);
            status.name = "state-" + i;
            if (shown) status.style.display = DisplayStyle.None;

            float badge = Mathf.Clamp(.225f * d, 14, 29);
            if (shown) badge = d * .213f;
            float edgeX = x - (readout ? .12f : .03f) * d;
            float edgeY = y + (readout ? .784f : shown ? .752f : .055f) * d;
            PositionTag(parent, view, i, edgeX, edgeY, badge);
            if (mine)
            {
                var you = Text(parent, "你", edgeX, y + d * .71f, badge, badge,
                    badge * .55f, Ink, TextAnchor.MiddleCenter, true);
                you.name = "my-seat";
                Round(you, badge / 2);
                you.style.backgroundColor = White;
            }

            if (!acting && (shoved || state.Icon.Length > 0))
            {
                float px = x + d - badge + d * (readout ? .12f : .035f);
                var dot = Box(parent, px, edgeY, badge, badge, shoved ? Hex(0xFF9684) : state.Accent, badge / 2);
                if (shoved) dot.name = "all-in-" + i;
                Border(dot, Back);
                Icon(parent, shoved ? "shove" : state.Icon, px + .16f * badge, edgeY + .16f * badge, badge * .68f, Ink);
            }
            if (!mine && CanReactTo(member))
            {
                int visit = member.Visit;
                Rect hit = shown ? spots.Exposed[i] : new Rect(x + .041f * d, y, d * .918f, d * .464f);
                var area = Tap(parent, "reaction-face-" + i, "", hit.x, hit.y,
                    hit.width, hit.height, 1, () => PickReaction(visit), "face-hit");
                area.AddToClassList("reaction-face");
                area.tooltip = "给 " + nick + " 发表情";
                // Treat an accidental tap on the readout as a no-op, even with a picker open.
                var passive = Box(parent, readout ? hit.x : x + .09f * d, hit.yMax,
                    readout ? hit.width : .82f * d, y + d - hit.yMax, Clear);
                passive.AddToClassList("seat-readout");
                passive.pickingMode = PickingMode.Position;
            }
        }

        void DrawOpponentPocket(VisualElement table, TableView view, int index, Rect face)
        {
            var seat = view.Seats[index];
            for (int k = 0; k < 2; k++)
            {
                float sign = k == 0 ? -1 : 1;
                float cw = face.width * .19f;
                var back = new CardSpot(face.xMax - cw * .5f + sign * cw * .43f,
                    face.y + face.height * .61f, cw, sign * 10);
                spots.Holes[2 * index + k] = back;
                if (seat.Visible && !seat.Folded)
                {
                    float fw = face.width * .60f;
                    var open = new CardSpot(face.center.x + (k - 1) * fw + sign * face.width * .02f,
                        face.y - face.height * .009f, fw);
                    spots.Exposed[index] = new Rect(face.center.x - .62f * face.width,
                        open.Bounds.y, face.width * 1.24f, open.Bounds.height);
                    int card = k == 0 ? seat.First : seat.Second;
                    if (Motion?.RevealsHands == true) Motion.BindReveal(table, 2 * index + k, open, card);
                    else DrawCard(table, open, card, start:back);
                }
                else if (!Opening && !seat.Folded && ShownMask(index) == 0) DrawCard(table, back, Cards.Hidden);
            }
        }

    }
}
