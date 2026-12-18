using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // Clockwise from the local player's lower-left neighbour. In portrait the side seats
        // move outwards, leaving a continuous lane for all five community cards.
        static readonly Vector2[][] Places = {
            null, null,
            new[] { new Vector2(.5f,.09f) }, // One opponent after eliminations.
            new[] { new Vector2(.19f,.23f), new Vector2(.81f,.23f) },
            new[] { new Vector2(.09f,.49f), new Vector2(.5f,.09f), new Vector2(.91f,.49f) },
            new[] { new Vector2(.09f,.56f), new Vector2(.34f,.09f), new Vector2(.66f,.09f), new Vector2(.91f,.56f) },
            new[] { new Vector2(.10f,.67f), new Vector2(.16f,.235f), new Vector2(.5f,.09f),
                    new Vector2(.84f,.235f), new Vector2(.90f,.67f) },
            new[] { new Vector2(.10f,.68f), new Vector2(.12f,.28f), new Vector2(.345f,.09f),
                    new Vector2(.655f,.09f), new Vector2(.88f,.28f), new Vector2(.90f,.68f) },
            new[] { new Vector2(.15f,.765f), new Vector2(.09f,.48f), new Vector2(.175f,.19f), new Vector2(.50f,.09f),
                    new Vector2(.825f,.19f), new Vector2(.91f,.48f), new Vector2(.85f,.765f) },
            new[] { new Vector2(.145f,.77f), new Vector2(.09f,.48f), new Vector2(.16f,.20f), new Vector2(.392f,.09f),
                    new Vector2(.608f,.09f), new Vector2(.84f,.20f), new Vector2(.91f,.48f), new Vector2(.855f,.77f) }
        };

        readonly TableSpots spots = new TableSpots();
        WinnerDisplay winners;

        // The two north seats need the space above the board for their result tags on phones.
        bool TotalInHeader(TableView view) => view.Settled && (portrait || compact) && view.Seats.Length >= 7;

        void Table(TableView view)
        {
            TableHeader(view);
            // The betting editor shares the action bar's footprint so the cards never shift.
            bool aside = compact;
            float lane = compact ? 198 : 0;
            float bottom = compact ? 0 : portrait ? 200 : 128;
            float roomH = H - Header - bottom;
            float fieldH = roomH - (compact ? 7 : portrait ? 15 : 26);
            float fieldW = Mathf.Min(W - lane - (portrait ? 12 : compact ? 12 : 50),
                portrait ? 590 : fieldH * 2.42f);
            float x = (W - lane - fieldW) / 2;
            var table = Box(canvas, x, Header + (roomH - fieldH) / 2, fieldW, fieldH, Clear);
            tableOrigin = new Vector2(x + safeArea.x / density,
                Header + (roomH - fieldH) / 2 + (lastH - safeArea.yMax) / density);
            table.name = "table";
            // Direct jumps in a replay have no flight. They still show the completed result.
            winners = !view.Settled ? null : Paying == null ? new WinnerDisplay(view) :
                Paying.FullyPaid ? Paying.Winners : null;
            spots.Count = view.Seats.Length;
            FeltView(table, fieldW, fieldH);
            spots.Deck = new Vector2(fieldW * .5f, fieldH * .42f);
            spots.ChipSize = compact || portrait ? 13 : 19;
            var chipLayer = Box(table, 0, 0, fieldW, fieldH, Clear);
            Paying?.BeginLayout();
            // Reserve the board first. Opponents' bets can then clear the actual card edges
            // on short screens, including the wide three-seat board.
            Community(table, view, fieldW, fieldH);
            var seatLayout = Places[view.Seats.Length];
            for (int i = 0; i < seatLayout.Length; i++)
                Rival(table, view, i + 1, seatLayout[i], fieldW, fieldH);
            Pocket(table, view, fieldW, fieldH);
            Collecting?.Attach(chipLayer, view, spots);
            Motion?.Attach(table, spots, PrivatePocket);
            Paying?.Attach(table, spots, fieldW, fieldH, portrait || compact);
            winners?.Draw(table, spots, fieldW, fieldH, portrait, compact);

            float aw = aside ? lane : W;
            float ah = aside ? H - Header : bottom;
            var bar = Box(canvas, W - aw, H - ah, aw, ah, Hex(0x0A211F));
            bar.name = "controls";
            Box(bar, 0, 0, aside ? 1 : aw, aside ? ah : 1, Line);
            if (Reviewing) ReplayBar(bar, view, aw, ah);
            else if (TableOver) FinishedBar(bar, view, aw, ah);
            else if (view.Settled) EndBar(bar, view, aw, ah);
            else if (ShowRaise) RaiseBar(bar, view, aw, ah);
            else ActionBar(bar, view, aw, ah);
            // Leave every card and balance visible while locking pointer and keyboard navigation.
            if (DealLocked) canvas.Query<Button>().ForEach(button => {
                if (button.name != "peek-folded" && !(OnlineTable && button.name == "back"))
                    button.SetEnabled(false);
            });
        }

        void TableHeader(TableView view)
        {
            float side = portrait ? 6 : compact ? 10 : 28;
            float size = portrait ? (OnlineTable ? 40 : 49) : compact ? 48 : 52;
            float y = (Header - size) / 2;
            Symbol(canvas, "back", "back", side, y, size, () => {
                if (OnlineTable) ExitOnline();
                else if (Reviewing) EndReplay();
                else if (TableOver) ToMenu();
                else Open(Window.Leave);
            });
            // Reserve the compact header for the non-modal request. The back button
            // and all lower betting controls retain their positions.
            if (JoinRequestVisible && portrait) return;
            int n = Reviewing ? replay.Number : LiveRecord.Number;
            string stage = (Reviewing ? "复盘 " + n : "第 " + n + " 手") + "  ·  " + view.Stage;
            float sx = side + size + (portrait ? 1 : 9);
            string stakes = TotalInHeader(view) ? "派彩 " + view.Pot.ToString("N0") + " · " :
                portrait ? "盲注 5/10 · " : "盲注 5 / 10  ·  ";
            string info = stakes + view.Seats.Length + " 人桌";
            if (OnlineTable)
            {
                info = "房间 " + room.Code + " · " + view.Seats.Length + "人";
                if (portrait) stage = "第" + n + "手 · " + view.Stage;
            }
            if (JoinRequestVisible)
            {
                if (!compact) Left(canvas, stage, sx, 0, 265, Header, 23, White, true);
            }
            else if (portrait)
            {
                Left(canvas, stage, sx, 5, W - sx - (OnlineTable ? 192 : 153), 30, Reviewing || OnlineTable ? 16 : 18, White, true);
                Left(canvas, info, sx, 33, 169, 24, OnlineTable ? 12 : 13, TotalInHeader(view) ? Gold : Muted);
            }
            else
            {
                Left(canvas, stage, sx, 0, compact ? 215 : 265, Header, compact ? 17 : 23, White, true);
                Left(canvas, info, sx + (compact ? (OnlineTable ? 177 : 215) : 300), 0, compact ? 172 : 208, Header,
                    compact ? 14 : 18, TotalInHeader(view) ? Gold : Muted);
            }
            // The same quiet, whole-second label serves both people and bots.
            if (!Reviewing && !JoinRequestVisible && view.Actor >= 0 && Motion == null)
            {
                float timerX = sx + (portrait ? 124 : compact ? 357 : 486);
                if (OnlineTable) timerX = sx + (portrait ? 113 : compact ? 315 : 486);
                elapsedLabel = Left(canvas, "", timerX, portrait ? 33 : 0,
                    portrait ? W - timerX - (OnlineTable ? 192 : 151) : compact && OnlineTable ? 65 : 94,
                    portrait ? 24 : Header, portrait ? 11 : compact ? 12 : 14, Hex(0x86A59C));
                elapsedLabel.name = "action-seconds";
            }
            float rx = W - side;
            if (OnlineTable)
            {
                if (!compact || !JoinRequestVisible) PrivacySwitch(rx - size * 3 - 4, y, size);
                Symbol(canvas, "log", "log", rx - size * 3, y, size, () => Open(Window.Actions));
                Symbol(canvas, "online-sound", Options.Sound ? "sound" : "mute", rx - size * 2, y, size, ToggleSound);
                Symbol(canvas, "invite", "room", rx - size, y, size, () => Open(Window.Invite));
            }
            else if (Reviewing)
            {
                if (portrait || compact)
                    Symbol(canvas, "timeline", "log", rx - size, y, size, () => Open(Window.Actions));
                else
                    Tap(canvas, "timeline", "行动记录", rx - 120, y, 120, size, 18, () => Open(Window.Actions), "bare");
                if (replay.Marks.Contains(frame))
                    Icon(canvas, "mark", rx - (portrait || compact ? 81 : 150), Header / 2 - 12, 24, Gold);
            }
            else if (TableOver)
            {
                if (portrait || compact) Symbol(canvas, "log", "log", rx - size, y, size, () => Open(Window.Actions));
                else Tap(canvas, "log", "本手记录", rx - 126, y, 126, size, 18, () => Open(Window.Actions), "bare");
            }
            else if (portrait || compact)
            {
                Symbol(canvas, "log", "log", rx - size * 3, y, size, () => Open(Window.Actions));
                var mark = Symbol(canvas, "mark", "mark", rx - size * 2, y, size, ToggleMark, session.Marked);
                mark.SetEnabled(view.YourTurn && Motion == null);
                Symbol(canvas, "pause", "pause", rx - size, y, size, () => Open(Window.Pause));
            }
            else
            {
                Tap(canvas, "log", "本手记录", rx - 388, y, 126, size, 18, () => Open(Window.Actions), "bare");
                var mark = Tap(canvas, "mark", session.Marked ? "已标记" : "标记决策", rx - 256, y, 136, size, 18,
                    ToggleMark, session.Marked ? "selected" : "bare");
                mark.SetEnabled(view.YourTurn && Motion == null);
                var pause = Tap(canvas, "pause", " 暂停", rx - 108, y, 108, size, 18, () => Open(Window.Pause));
                pause.style.paddingLeft = 14;
                Icon(pause, "pause", 13, (size - 19) / 2, 19, White);
            }
            Box(canvas, 0, Header - 1, W, 1, Line);
        }

        void FeltView(VisualElement parent, float w, float h)
        {
            float x = w * (portrait ? .092f : .065f);
            float y = h * (portrait ? .066f : .078f);
            float width = w - 2 * x, height = h - 2 * y;
            float radius = Mathf.Min(width, height) * .49f;
            float inset = compact || portrait ? 6 : 12;
            var felt = Box(parent, x, y, width, height, Felt, radius);
            Border(felt, Hex(0x478F78), 1.3f);
            var inner = Box(parent, x + inset, y + inset, width - 2 * inset, height - 2 * inset, Clear, radius - inset);
            Border(inner, Hex(0x36846C));
        }

        void PositionTag(VisualElement parent, TableView view, int index, float x, float y, float diameter)
        {
            string code = index == view.Button ? "D" : index == view.Small ? "小" : index == view.Big ? "大" : "";
            if (code.Length == 0) return;
            bool dealer = index == view.Button;
            var tag = Text(parent, code, x, y, diameter, diameter, diameter * .57f, Ink, TextAnchor.MiddleCenter, true);
            Round(tag, diameter / 2);
            tag.style.backgroundColor = dealer ? Gold : Hex(0xBAD7CB);
        }

        // The ring, action word and badge carry the same state. Colour alone is never required.
        readonly struct SeatStyle
        {
            public readonly string Caption, Icon;
            public readonly Color Accent, Fill;

            public SeatStyle(string caption, string icon, int accent, int fill)
            {
                Caption = caption;
                Icon = icon;
                Accent = Hex(accent);
                Fill = Hex(fill);
            }

            public static SeatStyle For(TableView view, int i, bool acting, bool revealing)
            {
                var p = view.Seats[i];
                if (p.Folded) return new SeatStyle("弃牌", "close", 0xDA958D, 0x273533);
                if (view.Settled) return !revealing && p.Award > 0
                    ? new SeatStyle("获胜", "winner", 0xFFE097, 0x533E20)
                    : new SeatStyle("摊牌", "", 0xA5B9B1, 0x1B3732);
                if (acting) return new SeatStyle("行动中", "active", 0xFFD37C, 0x514421);
                if (p.Chips == 0) return new SeatStyle("全下", "shove", 0xFF796C, 0x6B292D);
                switch (p.LastMove)
                {
                    case Move.Check: return new SeatStyle("过牌", "check", 0x92D5FF, 0x123D56);
                    case Move.Call: return new SeatStyle("跟注", "call", 0x77EABB, 0x0D4736);
                    case Move.Bet: return new SeatStyle("下注", "bet", 0xD4B1FF, 0x403159);
                    case Move.Raise: return new SeatStyle("加注", "raise", 0xFFAF65, 0x5D361B);
                    case Move.SmallBlind: return new SeatStyle("小盲", "", 0xBDCECE, 0x173833);
                    case Move.BigBlind: return new SeatStyle("大盲", "", 0xBDCECE, 0x173833);
                    default: return new SeatStyle(i == 0 ? "等待" : "", "", 0x8FB6A9, 0x0E2B29);
                }
            }
        }

        // Opponents have two face-down cards at the rim until they fold or show.
        void SeatDisc(VisualElement parent, TableView view, int i, Vector2 center, float d)
        {
            // A whole-pixel diameter avoids a one-pixel oval when the panel scales.
            d = Mathf.Round(d * density) / density;
            var seat = view.Seats[i];
            spots.Centers[i] = center;
            spots.Radii[i] = d / 2;
            bool small = portrait || compact;
            bool acting = view.Actor == i && Motion == null;
            var state = SeatStyle.For(view, i, acting, Revealing);
            if (seat.InPlay && OfflineSeat(view, i))
                state = new SeatStyle("已掉线", "close", 0xFFAF8D, 0x4A3329);
            bool idle = state.Caption.Length == 0;
            bool revealed = i != 0 && !seat.Folded && seat.Visible;
            bool won = view.Settled && !Revealing && seat.Award > 0;
            float x = center.x - d * .5f, y = center.y - d * .5f;
            if (acting || (won && (winners == null || winners.InFocus(i))))
            {
                float halo = small ? 3 : 5;
                var ring = Box(parent, x - halo, y - halo, d + halo * 2, d + halo * 2, Clear, d);
                Border(ring, state.Accent, small ? 1.2f : 1.7f);
            }
            var disc = Box(parent, x, y, d, d, state.Fill, d / 2);
            disc.name = "seat-" + i;
            Border(disc, state.Accent, (acting || won ? .043f : .025f) * d);

            string nick = view.PlayerName(i);
            float nameSize = Mathf.Min(d * (nick.Length == 5 ? .18f : .199f), 21);
            if (nick.Length >= 3 && HasChinese(nick)) nameSize = Mathf.Min(nameSize, d * .64f / nick.Length);
            Color nameColor = seat.Folded ? Hex(0xA4ACA9) : White;
            Text(parent, nick, x, y + d * (revealed ? .062f : .119f), d, d * .265f,
                nameSize, nameColor, TextAnchor.MiddleCenter, true);
            string amount = seat.Chips.ToString("N0");
            var balance = Text(parent, amount, x, y + d * (revealed ? .272f : .364f), d, d * .22f,
                Mathf.Min(20, d * (amount.Length > 6 ? .155f : .183f)), seat.Folded ? Hex(0xA4ACA9) : Gold,
                TextAnchor.MiddleCenter, true);
            Paying?.Bind(i, balance, "", center);

            if (i != 0)
            {
                float width = d * .184f;
                for (int k = 0; k < 2; k++)
                {
                    float sign = k == 0 ? -1 : 1;
                    var spot = new CardSpot(center.x + (sign * .44f - .5f) * width,
                        center.y + d * .355f, width, sign * 11);
                    spots.Holes[i * 2 + k] = spot;
                    if (revealed)
                    {
                        float cw = d * .288f;
                        var face = new CardSpot(center.x + (k - 1) * cw + sign, y + d * .505f, cw);
                        int value = k == 0 ? seat.First : seat.Second;
                        if (Motion?.RevealsHands == true) Motion.BindReveal(parent, i * 2 + k, face, value);
                        else DrawCard(parent, face, value, start:spot);
                    }
                    else if (!Opening && !seat.Folded)
                        DrawCard(parent, spot, Cards.Hidden);
                }
            }
            if (!revealed && !idle)
            {
                string caption = state.Caption;
                if (i == 0 && seat.Folded)
                    caption = PrivatePocket ? (Looking ? "已弃牌" : "看底牌") : peekFolded ? "收起" : "看底牌";
                if (small && !seat.Folded && !acting && !view.Settled && seat.Round > 0 &&
                    Motion?.Bettor != i && Collecting == null)
                    caption += " " + seat.Round;
                float size = Mathf.Min(19, Mathf.Max(11, d * .176f));
                if (caption.Length > 4) size = Mathf.Min(size, d * .80f / (2.25f + .58f * (caption.Length - 3)));
                var status = Text(parent, caption, x, y + d * .58f, d, d * .257f,
                    size, state.Accent, TextAnchor.MiddleCenter, true);
                status.name = "state-" + i;
            }
            // Keep edge badges outside the name, even with a five-letter name and both markers.
            float badge = Mathf.Max(16, d * .249f);
            float badgeOffset = d * .444f;
            if (state.Icon.Length > 0)
            {
                float ix = center.x + badgeOffset - badge / 2, iy = y + d * .054f;
                var dot = Box(parent, ix, iy, badge, badge, state.Accent, badge / 2);
                Border(dot, Back, 1.25f);
                Icon(parent, state.Icon, ix + badge * .165f, iy + badge * .165f, badge * .67f, Ink);
            }
            PositionTag(parent, view, i, center.x - badgeOffset - badge / 2, y + d * .054f, badge);
            if (i == 0)
            {
                var you = Text(parent, "你", center.x - badgeOffset - badge / 2, y + d * .69f,
                    badge, badge, badge * .56f, Ink, TextAnchor.MiddleCenter, true);
                Round(you, badge / 2);
                you.style.backgroundColor = White;
            }
        }

        void Rival(VisualElement parent, TableView view, int index, Vector2 place, float w, float h)
        {
            bool small = portrait || compact;
            if (portrait && view.Seats.Length == 9 && place.y < .15f)
                place.x = place.x < .5f ? .366f : .634f;
            if (portrait && (place.x < .25f || place.x > .75f))
            {
                place.x = place.x < .5f ? .125f : .875f;
                // Leave one short result row between neighbouring circles throughout the hand.
                if (place.y < .22f) place.y = .214f;
                if (place.y > .74f) place.y = .75f;
                else if (view.Seats.Length == 7 && place.y > .60f) place.y = .72f;
            }
            if (!portrait && place.y > .63f && w < (compact ? 785 : 1080))
                place.x = place.x < .5f ? .10f : .90f;
            float d = portrait ? Mathf.Min(w * .216f, h * .175f, 92) :
                compact ? Mathf.Min(70, h * (view.Seats.Length >= 8 ? .19f : .198f), w * .15f) :
                Mathf.Min(108, h * .213f, w * .142f);
            Vector2 center = new Vector2(place.x * w, Mathf.Max(d * .5f + 4, place.y * h));
            SeatDisc(parent, view, index, center, d);
            Vector2 pos = center;
            float sign = place.x < .5f ? 1 : -1;
            // Leave the central board clear in nine-seat portrait mode.
            if (place.y < .15f && Mathf.Abs(place.x - .5f) < .01f)
            {
                // The single north seat would otherwise put its wager on top of the pot total.
                pos += new Vector2(-Mathf.Max(small ? 55 : 105, d * .94f), d * .66f);
            }
            else if ((portrait && place.y > .17f) || view.Seats.Length == 3)
            {
                pos.x += sign * d * .72f;
                float gap = small ? 13 : 20;
                Rect card = spots.Board[0].Bounds;
                if (place.y < .30f) pos.y = Mathf.Min(pos.y + d * .30f, card.yMin - gap);
                else if (place.y <= .50f) pos.y = Mathf.Min(pos.y - d * .54f, card.yMin - gap);
                else pos.y = Mathf.Max(pos.y - d * .45f, card.yMax + gap);
            }
            else if (place.y < .30f)
            {
                pos.y += d * .66f + (small ? 11 : 20);
                if (place.y > .17f) pos.x += sign * d * .43f;
            }
            else if (place.y > .60f) pos += new Vector2(sign * d * .41f, -d * .77f);
            else pos.x += sign * (d * .5f + (small ? 24 : 68));
            Wager(parent, view, index, pos, small);
        }

        void Wager(VisualElement parent, TableView view, int index, Vector2 pos, bool small)
        {
            spots.Wagers[index] = pos;
            int round = view.Seats[index].Round;
            if (round <= 0 || view.Settled) return;
            float width = 32 + 9 * round.ToString().Length;
            float chipX = small ? pos.x : pos.x - width / 2 + 13;
            spots.Bets[index] = new Vector2(chipX, pos.y);
            if (Collecting != null) return;
            // Even if a player has folded, their earlier bet is still in this round's pot.
            if (!small)
            {
                var holder = Box(parent, pos.x - width / 2, pos.y - 13, width, 26, Hex(0x104536), 13);
                Left(holder, round.ToString(), 26, 0, width - 26, 26, 15, White, true);
                Motion?.BindTag(index, holder);
            }
            if (Motion?.MovesWager(index) != true)
                Chip(parent, chipX, pos.y, spots.ChipSize, BetColor(round));
        }

        // The initial all-in flip is bound by SeatDisc. Here payout may need both faces.
        void DrawCard(VisualElement table, CardSpot spot, int value, bool dim = false, CardSpot? start = null)
        {
            var tone = winners?.Tone(value) ?? CardTone.Normal;
            if (Paying != null) Paying.BindCard(table, spot, value, dim, start, tone);
            else
            {
                var card = spot.Draw(table, value, tone);
                if (dim) card.style.opacity = .52f;
            }
        }

        void Community(VisualElement parent, TableView view, float w, float h)
        {
            float cx = w / 2, cy = h * .469f;
            float gap = portrait ? 3 : compact ? 4 : 8;
            float wide = portrait && view.Seats.Length <= 3 ? w * .77f : w * .48f;
            float limit = portrait ? Mathf.Min(h * .147f, (h * .14f - 25) / .68f) : h * .147f;
            float cw = Mathf.Min((wide - 4 * gap) / 5, limit);
            float ch = cw * 1.36f;
            float x = cx - (5 * cw + 4 * gap) / 2;
            float y = cy - ch / 2;
            float size = portrait ? 17 : compact ? 16 : 24;
            float potY = y - (portrait ? 24 : compact ? 19 : 29);
            spots.PotLabel = default;
            if (!TotalInHeader(view))
            {
                spots.PotLabel = new Rect(cx - size * 3, potY - size * .65f, size * 6, size * 1.3f);
                Text(parent, (view.Settled && !Revealing ? "派彩 " : "底池 ") + view.Pot.ToString("N0"),
                    cx - size * 4, potY - size, size * 8, size * 2, size, Gold, TextAnchor.MiddleCenter, true);
            }

            // The live total includes pending bets. Only collected chips sit beneath the board.
            int banked = view.Pot;
            if (!view.Settled) foreach (var seat in view.Seats) banked -= seat.Round;
            spots.Pot = new Vector2(cx, (y + ch + h * (portrait ? .61f : .71f)) / 2);
            if (banked > 0)
            {
                float d = spots.ChipSize;
                var pile = Box(parent, spots.Pot.x - d * 1.5f, spots.Pot.y - d * .6f, d * 3, d * 1.2f, Clear);
                Chip(pile, d * .90f, d * .65f, d, Hex(0xDE7656));
                Chip(pile, d * 2.1f, d * .65f, d, Hex(0xD6A149));
                Chip(pile, d * 1.50f, d * .47f, d, Hex(0xE8B951));
                Paying?.BindPile(pile);
            }
            for (int i = 0; i < 5; i++)
            {
                float left = x + i * (cw + gap);
                var spot = spots.Board[i] = new CardSpot(left, y, cw);
                if (i >= view.Board.Length) Slot(parent, left, y, cw);
                else if (Motion?.DrawsBoard(i) != true)
                    DrawCard(parent, spot, view.Board[i]);
            }
        }

        // Private to the local player. This flag is never sent or saved in an action.
        bool peekFolded;
        HandRecord pocketRecord;

        void Pocket(VisualElement parent, TableView view, float w, float h)
        {
            var me = view.Seats[0];
            var record = Reviewing ? replay : LiveRecord;
            if (pocketRecord != record) EndPeek();
            if (pocketRecord != record || !me.Folded) peekFolded = false;
            pocketRecord = record;
            float cx = w / 2;
            float cw = Mathf.Min(h * (portrait ? .125f : .147f), portrait ? w * .137f : w * .09f);
            float cy = h * (portrait ? .702f : .815f);
            float top = cy - cw * .68f;
            // Allow for the tilt of both cards and the gold borders, even at tablet sizes.
            float space = cw * .06f + 2;
            spots.Holes[0] = new CardSpot(cx - cw - space, top, cw, -5);
            spots.Holes[1] = new CardSpot(cx + space, top, cw, 5);
            if (!Opening && !me.Folded)
            {
                DrawCard(parent, spots.Holes[0], Covered ? Cards.Hidden : me.First);
                DrawCard(parent, spots.Holes[1], Covered ? Cards.Hidden : me.Second);
                if (Covered && !view.Settled)
                {
                    var note = Text(parent, "悬停或长按", cx - cw, cy + cw * .20f, 2 * cw,
                        cw * .42f, Mathf.Min(16, cw * .31f), White);
                    note.style.backgroundColor = Hex(0x112E3D);
                    Round(note, 5);
                }
            }
            else if (me.Folded && (PrivatePocket ? Looking : peekFolded) && Motion?.Folding != 0)
            {
                spots.Holes[0].Draw(parent, me.First, CardTone.Folded);
                spots.Holes[1].Draw(parent, me.Second, CardTone.Folded);
            }

            float d = portrait ? Mathf.Min(h * .172f, 91) :
                compact ? Mathf.Min(69, h * .209f, w * .147f) : Mathf.Min(110, h * .214f);
            var center = portrait ? new Vector2(cx, h - d / 2 - 5) :
                new Vector2(cx - cw - (compact ? 18 : 36) - d / 2, cy);
            SeatDisc(parent, view, 0, center, d);
            if (me.Folded && !PrivatePocket && Motion?.Folding != 0)
            {
                var peek = Tap(parent, "peek-folded", "", center.x - d / 2, center.y - d / 2, d, d, 12,
                    () => { peekFolded = !peekFolded; dirty = true; });
                peek.tooltip = peekFolded ? "收起我的弃牌" : "查看我的弃牌 · 仅自己可见";
                peek.style.backgroundColor = Clear;
                Border(peek, Clear, 0);
                Round(peek, d / 2);
            }
            var wager = portrait ? center + new Vector2(d * .79f, -d * .36f) :
                new Vector2(center.x, center.y - d * .5f - (compact ? 15 : 25));
            Wager(parent, view, 0, wager, portrait || compact);
            spots.HandLabel = default;
            if (!portrait && (winners == null || !winners.HasLabel(0)))
            {
                float rx = cx + cw + (compact ? 12 : 21);
                float rw = w * .28f - cw - (compact ? 12 : 21);
                spots.HandLabel = new Rect(rx, cy - d * .36f, rw, d * .72f);
                string action = Opening ? "正在发牌" : me.Folded ? "已弃牌" : Revealing ? "摊牌" :
                    view.Settled ? "本手 " + Delta(me.Net) :
                    Motion?.Bettor == 0 ? "下注中" :
                    me.Chips == 0 ? "已全下" : "本轮 " + me.Round;
                Left(parent, action, rx, cy - d * .36f, rw, d * .36f, compact ? 14 : 19, White, true);
                if (!me.Folded && !Covered && !Dealing && ((!OnlineTable && Options.Hints) || view.Settled))
                {
                    string hand = view.MadeHand(0);
                    Left(parent, hand, rx, cy, rw, d * .36f, Mathf.Min(compact ? 13 : 17,
                        rw / Mathf.Max(1, hand.Length) * 1.15f), Muted);
                }
            }
        }
    }
}
