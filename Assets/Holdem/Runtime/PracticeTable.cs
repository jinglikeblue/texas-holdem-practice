using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        readonly TableSpots spots = new TableSpots();
        TableLayout layout;
        WinnerDisplay winners;

        void Table(TableView view)
        {
            TableHeader(view);
            bool aside = compact;
            var field = TableLayout.Field(W, H, portrait, compact, out float lane);
            float fieldH = field.height, fieldW = field.width, x = field.x;
            var table = Box(canvas, x, Header, fieldW, fieldH, Clear);
            tableOrigin = new Vector2(x + safeArea.x / density, Header + (lastH - safeArea.yMax) / density);
            table.name = "table";
            bool small = compact || portrait;
            float margin = small ? TableLayout.ToolMargin : 24;
            float top = Header + (small ? 5 : 10);
            TableTools(W - lane - margin, top);
            if (OnlineTable && room.CanScore)
            {
                var scores = Tap(canvas, "room-scores", "积分", margin, top, small ? 46 : 74,
                    small ? TableLayout.SmallTool : 48, small ? 15 : 18, OpenScores, "learn");
                scores.tooltip = "查看和导出本房间积分";
                scores.SetEnabled(!retrying);
            }
            // Direct jumps in a replay have no flight. They still show the completed result.
            winners = !view.Settled ? null : Paying == null ? new WinnerDisplay(view) :
                Paying.FullyPaid ? Paying.Winners : null;
            spots.Count = view.Seats.Length;
            PrepareSeatLayout(fieldW, fieldH);
            PreparePools(view);
            layout = new TableLayout(fieldW, fieldH, portrait, compact, poolTargets.Length);
            FeltView(table, fieldW, fieldH);
            BindCelebration(table, fieldW, fieldH);
            spots.Deck = new Vector2(fieldW * .5f, fieldH * .42f);
            spots.ChipSize = compact || portrait ? 13 : 19;
            Paying?.BeginLayout();
            // Reserve the board and all chip stacks before placing wagers.
            Community(table, view);
            spots.HandLabel = default;
            for (int i = view.Spectating ? 0 : 1; i < spots.Count; i++)
                Rival(table, view, i, fieldW, fieldH);
            if (!view.Spectating) Pocket(table, view);
            DrawActionBadge(table, view);
            // Place the bets after the name plates and badge have reserved their space.
            for (int i = 0; i < spots.Count; i++)
                Wager(table, view, i, spots.Wagers[i], portrait || compact);

            // UI Toolkit draws siblings in order. Keep every moving chip above both
            // fixed cards and the cards that the opening/deal animation adds later.
            var chipLayer = Box(table, 0, 0, fieldW, fieldH, Clear);
            chipLayer.name = "flying-chips";
            Collecting?.Attach(chipLayer, view, spots);
            Motion?.Attach(table, chipLayer, spots, PrivatePocket || view.Spectating);
            Paying?.Attach(chipLayer, spots, fieldW, fieldH, portrait || compact);
            winners?.Draw(table, spots, fieldW, fieldH, portrait, compact);
            chipLayer.BringToFront();
            BindTableReactions(x, fieldW, fieldH);

            float aw = aside ? lane : W;
            float ah = aside ? H - Header : H - field.yMax;
            var bar = Box(canvas, W - aw, H - ah, aw, ah, Hex(0x0A211F));
            bar.name = "controls";
            Box(bar, 0, 0, aside ? 1 : aw, aside ? ah : 1, Line);
            if (Reviewing) ReplayBar(bar, view, aw, ah);
            else if (view.Spectating) WatchBar(bar, view, aw, ah);
            else if (TableOver) FinishedBar(bar, view, aw, ah);
            else if (view.Settled) EndBar(bar, view, aw, ah);
            else if (ShowRaise) RaiseBar(bar, view, aw, ah);
            else ActionBar(bar, view, aw, ah);
            BuildReactionPicker();
            // The timer is a sibling above every dynamic selection and reaction ring.
            turnBadge?.BringToFront();
            // The result view has no betting controls. Keep social actions, inspection,
            // admission and navigation independent from the deal timer.
            if (DealLocked && !OnlineTable) canvas.Query<Button>().ForEach(button => {
                if (button.name != "peek-folded" && !button.ClassListContains("result-interaction"))
                    button.SetEnabled(false);
            });
        }

        void TableHeader(TableView view)
        {
            bool small = compact || portrait;
            float side = portrait ? 6 : compact ? 9 : 28;
            float size = small ? 44 : 52;
            float y = (Header - size) / 2;
            Symbol(canvas, "back", "back", side, y, size, () => {
                if (OnlineTable) ExitOnline();
                else if (Reviewing) EndReplay();
                else if (TableOver) ToMenu();
                else Open(Window.Leave);
            });

            // During payout the controls may lock, but an away player can always return.
            float rx = W - side;
            if (OnlineTable)
            {
                if (!JoinRequestVisible || !small)
                {
                    rx -= size;
                    SettingsButton(rx, y, size);
                    float mw = portrait ? 52 : compact ? 63 : 85;
                    rx -= mw + 5;
                    Tap(canvas, "members", AmHost ? "管理" : "成员", rx, y, mw, size,
                        portrait ? 14 : compact ? 15 : 18, () => Open(Window.Members));
                    rx -= 5;
                }
                if (!Watching)
                {
                    rx -= AwayWidth;
                    AwayButton(rx, y, AwayWidth, size);
                }
            }
            else if (Reviewing)
            {
                if (replay.Marks.Contains(frame)) Icon(canvas, "mark", rx - 28, Header / 2 - 12, 24, Gold);
            }
            else
            {
                if (!TableOver && !Watching)
                {
                    float pauseW = small ? size : 108;
                    rx -= pauseW;
                    if (small) Symbol(canvas, "pause", "pause", rx, y, size, () => Open(Window.Pause));
                    else
                    {
                        var pause = Tap(canvas, "pause", " 暂停", rx, y, pauseW, size, 18, () => Open(Window.Pause));
                        pause.style.paddingLeft = 14;
                        Icon(pause, "pause", 13, (size - 19) / 2, 19, White);
                    }
                    rx -= (small ? size : 136) + 5;
                    var mark = small ? Symbol(canvas, "mark", "mark", rx, y, size, ToggleMark, session.Marked) :
                        Tap(canvas, "mark", session.Marked ? "已标记" : "标记决策", rx, y, 136, size,
                            18, ToggleMark, session.Marked ? "selected" : "bare");
                    mark.SetEnabled(view.YourTurn && Motion == null);
                    rx -= 5;
                }
                rx -= size;
                SettingsButton(rx, y, size);
            }
            Box(canvas, 0, Header - 1, W, 1, Line);
            if (JoinRequestVisible && small) return;
            float sx = side + size + (portrait ? 3 : 9);
            float space = rx - sx - 6;
            if (OnlineTable)
            {
                string phase = Watching ? "观战" : view.AllInRevealed && !view.Settled ? "全下亮牌" : view.Stage;
                Left(canvas, phase, sx, 0, space, Header, small ? 17 : 23, White, true).name = "table-stage";
                return;
            }
            int n = Reviewing ? replay.Number : LiveRecord.Number;
            string stage = (Reviewing ? "复盘 " + n : "第 " + n + " 手") + "  ·  " + view.Stage;
            string info = (portrait ? "盲注 5/10 · " : "盲注 5 / 10  ·  ") + view.Seats.Length + " 人桌";
            if (portrait)
            {
                Left(canvas, stage, sx, 4, space, 31, 16, White, true);
                Left(canvas, info, sx, 33, space, 24, 13, Muted);
            }
            else
            {
                float stageW = compact ? 164 : 269;
                Left(canvas, stage, sx, 0, stageW, Header, compact ? 17 : 23, White, true);
                if (!JoinRequestVisible) Left(canvas, info, sx + stageW + 8, 0, space - stageW - 8, Header,
                    compact ? 13 : 18, Muted);
            }
        }

        void SettingsButton(float x, float y, float size)
        {
            var button = Tap(canvas, "table-settings", "", x, y, size, size, 1, () => Open(Window.Settings));
            Icon(button, "settings", size * .23f - 1, size * .23f - 1, size * .54f, White);
            button.tooltip = "设置";
        }

        void FeltView(VisualElement parent, float w, float h)
        {
            float x = w * (portrait ? .102f : .077f);
            float y = h * (portrait ? .085f : .124f);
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

        // Physical order is stable for online hands, even when another seat becomes vacant.
        void Rival(VisualElement parent, TableView view, int index, float w, float h)
        {
            Vector2 center = layout.Position(view, index, OnlineTable || (Reviewing && replay.Online));
            float d = layout.Diameter;
            SeatDisc(parent, view, index, center, d);
            float sign = center.x < w * .5f ? 1 : -1;
            if (center.y < h * .29f)
                spots.Wagers[index] = center + new Vector2(sign * .52f * d, d * .74f);
            else if (center.y > h * .65f)
                spots.Wagers[index] = center + new Vector2(sign * .5f * d, -d * .78f);
            else spots.Wagers[index] = center + new Vector2(sign * (d * .55f + (portrait || compact ? 18 : 46)), 0);
        }

        void Wager(VisualElement parent, TableView view, int index, Vector2 pos, bool small)
        {
            int round = view.Seats[index].Round;
            if (round <= 0 || view.Settled || (OnlineTable && remoteSwept)) return;
            if (index == 0 && !view.Spectating)
            {
                LocalWager(parent, round, pos);
                return;
            }
            float width = 32 + 9 * round.ToString().Length;
            pos = SafeWager(index, pos, small ? 18 : width + 4, small ? 18 : 29);
            spots.Wagers[index] = pos;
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

        void Community(VisualElement parent, TableView view)
        {
            float cx = layout.Board.x, cy = layout.Board.y;
            float cw = layout.Card, gap = Mathf.Clamp(cw * .095f, 3, 12);
            float x = cx - (5 * cw + 4 * gap) / 2;
            float y = cy - cw * .68f;
            float size = Mathf.Clamp(cw * (portrait ? .51f : .344f), 14, 38);
            float potY = y - size * .87f;
            string total = (view.Settled && !Revealing ? "派彩 " : "底池 ") + view.TableTotal.ToString("N0");
            spots.PotLabel = new Rect(cx - size * 3.5f, potY - size * .65f, size * 7, size * 1.3f);
            Text(parent, total, cx - size * 4, potY - size, size * 8, size * 2, size, Gold,
                TextAnchor.MiddleCenter, true).name = "pot-total";
            DrawPools(parent, view);
            PreparePreviews();
            for (int i = 0; i < 5; i++)
            {
                float left = x + i * (cw + gap);
                var spot = spots.Board[i] = new CardSpot(left, y, cw);
                if (i >= view.Board.Length)
                {
                    if (PreviewOpen) DrawPreview(parent, spot, i + 1);
                    else if (ShowingRemainingBacks) spot.Draw(parent, Cards.Hidden);
                    else Slot(parent, left, y, cw);
                }
                else if (Motion?.DrawsBoard(i) != true)
                    DrawCard(parent, spot, view.Board[i]);
            }
        }

        // Private to the local player. This flag is never sent or saved in an action.
        bool peekFolded;
        HandRecord pocketRecord;

        void Pocket(VisualElement parent, TableView view)
        {
            var me = view.Seats[0];
            var record = Reviewing ? replay : LiveRecord;
            if (pocketRecord != record) EndPeek();
            if (pocketRecord != record || !me.Folded) peekFolded = false;
            pocketRecord = record;
            float cx = layout.Hand.x, cy = layout.Hand.y, d = layout.Hero;
            float cw = layout.Pocket, top = cy - cw * .68f, badgeH = layout.RankHeight;
            spots.Holes[0] = new CardSpot(cx - cw * 1.086f, top, cw, -4);
            spots.Holes[1] = new CardSpot(cx + cw * .086f, top, cw, 4);
            if (!Opening && !me.Folded)
            {
                DrawCard(parent, spots.Holes[0], Covered ? Cards.Hidden : me.First);
                DrawCard(parent, spots.Holes[1], Covered ? Cards.Hidden : me.Second);
                if (Covered && !view.Settled)
                {
                    var note = Text(parent, "悬停或长按", cx - cw * 1.105f, cy + cw * .73f + 2, cw * 2.21f,
                        badgeH, Mathf.Min(16, badgeH * .70f), Muted);
                    note.name = "pocket-help";
                    note.style.backgroundColor = Hex(0x092F27);
                    Round(note, badgeH / 2);
                }
            }
            else if (me.Folded && (PrivatePocket ? Looking : peekFolded) && Motion?.Folding != 0)
            {
                spots.Holes[0].Draw(parent, me.First, CardTone.Folded);
                spots.Holes[1].Draw(parent, me.Second, CardTone.Folded);
            }

            bool faceUp = !Opening && !Covered && (!me.Folded || ((PrivatePocket ? Looking : peekFolded) && Motion?.Folding != 0));
            if (faceUp && !Dealing && !view.Settled && me.Visible && me.Second != Cards.Hidden)
                PocketRank(parent, view, cx, cy + cw * .73f + 2, cw, badgeH);

            var center = layout.Points[0];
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
            spots.Wagers[0] = layout.Wager;
            if (!view.Settled && (faceUp || (Covered && !me.Folded)))
                spots.HandLabel = new Rect(cx - cw * 1.105f, cy + cw * .73f + 2, cw * 2.21f, badgeH);
            float rh = compact || portrait ? 35 : 48;
            float rw = Mathf.Min(layout.MaxWagerWidth, compact ? 98 : portrait ? 104 : 142);
            spots.HeroResult = new Rect(cx - rw / 2, top - rh - 6, rw, rh);
        }

        // Only one marker represents the total contributed on this street. It
        // supplies both the destination of a push and the origin of the sweep.
        void LocalWager(VisualElement table, int total, Vector2 center)
        {
            string amount = total.ToString("N0");
            float height = layout.WagerHeight;
            float ideal = Mathf.Clamp(layout.Hero * 1.06f, 67, 154) + Mathf.Max(0, amount.Length - 2) * height * .335f;
            float width = Mathf.Min(ideal, layout.MaxWagerWidth);
            float left = center.x - width / 2;
            var bounds = new Rect(left, center.y - height / 2, width, height);
            wagerRegions[0] = bounds;
            float token = height * .60f, pad = ideal > width ? 3 : height * .17f;
            float chipX = left + token / 2 + pad;
            spots.Bets[0] = new Vector2(chipX, center.y);
            if (Collecting != null) return;
            var label = Box(table, left, bounds.y, width, height, Hex(0x0B392F), height / 2);
            label.name = "my-wager";
            Border(label, Hex(0x6FA68C));
            float tx = token + pad + 2, tagW = height * 1.1f;
            float number = width - tx - tagW - pad - 2;
            Text(label, "本轮", tx, 0, tagW, height - 2, height * .46f, Muted);
            Text(label, amount, tx + tagW, 0, number, height - 2,
                Mathf.Min(.59f * height, number / (amount.Length * .61f)), White, TextAnchor.MiddleCenter, true).name = "my-wager-amount";
            Motion?.BindTag(0, label);
            if (Motion?.MovesWager(0) != true) Chip(table, chipX, center.y, token, BetColor(total));
        }
    }
}
