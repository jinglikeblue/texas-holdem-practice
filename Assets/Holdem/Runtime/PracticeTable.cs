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
        VisualElement resultLayer;
        bool shiftedResults;

        // Reflow only result labels when a compact reaction menu needs their
        // space. Seat positions, cards, action area and payout times stay fixed.
        void LayoutResults(Rect menu = default)
        {
            shiftedResults = menu.width > 0;
            resultLayer.Clear();
            winners.Draw(resultLayer, spots, tableWidth, tableHeight, portrait, compact, menu);
        }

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
            if (OnlineTable) RoomTableTools(margin, top);
            // Direct jumps in a replay have no flight. They still show the completed result.
            winners = !view.Settled ? null : Paying == null ? new WinnerDisplay(view) :
                Paying.FullyPaid ? Paying.Winners : null;
            spots.Count = view.Seats.Length;
            PrepareSeatLayout(fieldW, fieldH);
            PrepareOccupancy(view);
            PreparePools(view);
            layout = new TableLayout(fieldW, fieldH, portrait, compact, poolTargets.Length, density);
            FeltView(table, fieldW, fieldH);
            BindCelebration(table, fieldW, fieldH);
            spots.Deck = new Vector2(fieldW * .5f, fieldH * .42f);
            spots.ChipSize = layout.ChipDiameter;
            Paying?.BeginLayout();
            // Reserve the board and all chip stacks before placing wagers.
            Community(table, view);
            spots.HandLabel = default;
            DrawQuickOccupancy(table);
            for (int i = view.Spectating ? 0 : 1; i < spots.Count; i++)
                if (!spots.Absent[i]) Rival(table, view, i, fieldW, fieldH);
            if (!view.Spectating && !spots.Absent[0]) Pocket(table, view);
            DrawActionBadge(table, view);
            // Place the bets after the name plates and badge have reserved their space.
            for (int i = 0; i < spots.Count; i++)
                if (!spots.Absent[i]) Wager(table, view, i, spots.Wagers[i], portrait || compact);

            // UI Toolkit draws siblings in order. Keep every moving chip above both
            // fixed cards and the cards that the opening/deal animation adds later.
            var chipLayer = Box(table, 0, 0, fieldW, fieldH, Clear);
            chipLayer.name = "flying-chips";
            Collecting?.Attach(chipLayer, view, spots);
            Motion?.Attach(table, chipLayer, spots, PrivatePocket || view.Spectating);
            Paying?.Attach(chipLayer, spots, fieldW, fieldH, portrait || compact);
            shiftedResults = false;
            resultLayer = null;
            if (winners != null)
            {
                resultLayer = Box(table, 0, 0, fieldW, fieldH, Clear);
                LayoutResults();
            }
            BindShownCards(table);
            resultLayer?.BringToFront();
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
            float backY = OnlineTable && portrait && (ShortHeader || CanInviteDesk) ? 0 : y;
            Symbol(canvas, "back", "back", side, backY, size, () => {
                if (OnlineTable) ExitOnline();
                else if (Reviewing) EndReplay();
                else if (TableOver) ToMenu();
                else Open(Window.Leave);
            });

            // Keep mode-specific actions in the same two slots. The gear
            // stays on the right even when there are no other table controls.
            float rx = W - side;
            if (Reviewing)
            {
                if (replay.Marks.Contains(frame)) Icon(canvas, "mark", rx - 28, Header / 2 - 12, 24, Gold);
            }
            else
            {
                bool solo = !OnlineTable && !TableOver && !Watching;
                if (!JoinRequestVisible || !small)
                {
                    rx -= size;
                    SettingsButton(rx, y, size);
                    if (OnlineTable || solo)
                    {
                        float mw = portrait ? 52 : compact ? 63 : 85;
                        rx -= mw + 5;
                        Tap(canvas, solo ? "pause" : "members", solo ? "暂停" : AmHost ? "管理" : "成员",
                            rx, y, mw, size, portrait ? 14 : compact ? 15 : 18,
                            () => Open(solo ? Window.Pause : Window.Members));
                        rx -= 5;
                    }
                }
                if (CanInviteDesk && !HeaderNotice)
                {
                    float inviteW = portrait ? 48 : compact ? 62 : 86;
                    rx -= inviteW;
                    Tap(canvas, "desk-invite", "邀请", rx, y, inviteW, size, portrait ? 14 : compact ? 15 : 18,
                        () => CopyRoomValue(inviteUrl), "learn").tooltip = "复制本桌观战邀请链接";
                    rx -= 5;
                }
                if ((!Watching || OwnAwaySeat) && (OnlineTable || solo))
                {
                    rx -= AwayWidth;
                    if (OnlineTable) AwayButton(rx, y, AwayWidth, size);
                    else
                    {
                        var mark = Tap(canvas, "mark", session.Marked ? "已标记" : "标记决策", rx, y,
                            AwayWidth, size, small ? 15 : 18, ToggleMark, session.Marked ? "selected" : "learn");
                        mark.SetEnabled(view.YourTurn && Motion == null);
                    }
                }
            }
            Box(canvas, 0, Header - 1, W, 1, Line);
            float sx = side + size + (portrait ? 3 : 9);
            float space = rx - sx - 6;
            if (!Reviewing)
            {
                string phase = Watching && !(QuickRoom && room.Reserved) ? "观战" :
                    view.AllInRevealed && !view.Settled ? "全下亮牌" : view.Stage;
                if (OnlineTable) RoomHeading(phase, "table-stage", sx, rx, small ? 17 : 23);
                else Left(canvas, phase, sx, 0, space, Header, small ? 17 : 23, White, true).name = "table-stage";
                return;
            }
            string stage = "复盘 " + replay.Number + "  ·  " + view.Stage;
            string info = "盲注 " + (view.BigBlind / 2) + (portrait ? "/" : " / ") + view.BigBlind + " · " + view.Seats.Length + " 人桌";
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

        Texture2D tableWeave;

        // A fine, repeatable cloth tile lives for the whole game. A separate
        // vertex tint follows the desk shape, so rotation never stretches fibres.
        static Texture2D CreateWeave()
        {
            const int side = 256;
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, false) {
                name = "Table felt", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat
            };
            var rng = new System.Random(1223);
            var noise = new byte[side * side];
            var pixels = new Color32[noise.Length];
            rng.NextBytes(noise);
            for (int i = 0; i < pixels.Length; i++)
            {
                int adjacent = (i + side + 1) % noise.Length;
                int previous = (i + noise.Length - side - 1) % noise.Length;
                byte shade = (byte)(180 + (noise[i] * 3 + noise[adjacent] + noise[previous]) / 18);
                pixels[i] = new Color32(shade, shade, shade, 255);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        // Draw clipped, independent tile UVs. A modest grid controls lighting
        // without a new texture per resolution or a per-frame update.
        void DrawWeave(MeshGenerationContext ctx)
        {
            var area = ctx.visualElement.contentRect;
            if (area.width <= 0 || area.height <= 0) return;
            const float cell = 48;
            int cols = Mathf.CeilToInt(area.width / cell), rows = Mathf.CeilToInt(area.height / cell);
            var mesh = ctx.Allocate(4 * cols * rows, 6 * cols * rows, tableWeave);
            var uv = mesh.uvRegion;
            Color edge = Hex(0x0E453B), centre = Hex(0x1A644D);
            for (int row = 0; row < rows; row++)
            for (int col = 0; col < cols; col++)
            {
                for (int k = 0; k < 4; k++)
                {
                    float dx = k == 1 || k == 2 ? Mathf.Min(1, area.width / cell - col) : 0;
                    float dy = k >= 2 ? Mathf.Min(1, area.height / cell - row) : 0;
                    float x = (col + dx) * cell, y = (row + dy) * cell;
                    float rx = x * 2 / area.width - .95f, ry = y * 2 / area.height - 1;
                    float light = Mathf.Clamp01(1 - .72f * (rx * rx + ry * ry));
                    mesh.SetNextVertex(new Vertex {
                        position = new Vector3(area.x + x, area.y + y, Vertex.nearZ),
                        uv = new Vector2(uv.x + ((col % 4) + dx) * .25f * uv.width,
                            uv.yMax - ((row % 4) + dy) * .25f * uv.height),
                        tint = Color.Lerp(edge, centre, light)
                    });
                }
                int start = (row * cols + col) * 4;
                mesh.SetNextIndex((ushort)start); mesh.SetNextIndex((ushort)(start + 1)); mesh.SetNextIndex((ushort)(start + 2));
                mesh.SetNextIndex((ushort)start); mesh.SetNextIndex((ushort)(start + 2)); mesh.SetNextIndex((ushort)(start + 3));
            }
        }

        void FeltView(VisualElement parent, float w, float h)
        {
            float x = w * (portrait ? .102f : .077f);
            float y = h * (portrait ? .085f : .124f);
            float width = w - 2 * x, height = h - 2 * y;
            float radius = Mathf.Min(width, height) * .49f;
            float inset = compact || portrait ? 6 : 12;
            if (tableWeave == null) tableWeave = CreateWeave();
            var felt = Box(parent, x, y, width, height, Hex(0x0F493B), radius);
            felt.name = "table-felt";
            felt.style.overflow = Overflow.Hidden;
            var weave = Box(felt, 0, 0, width, height, Clear);
            weave.generateVisualContent += DrawWeave;
            // Paint the rails after the clipped weave so the outer stroke
            // keeps exactly its original width even at fractional UI scale.
            Border(Box(parent, x, y, width, height, Clear, radius), Hex(0x478F78), 1.3f);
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
            Vector2 center = OnlineTable && QuickRoom && view.Spectating
                ? QuickCenter(view.StartingSeat(index)) : layout.Position(view, index);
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
            DrawPotTotal(parent, view);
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
            // A disclosed card replaces its original pocket visual, including
            // the private folded preview. The other position keeps its privacy.
            int publicMask = ShownMask(0);
            bool privatePair = PrivatePocket && !Opening && Motion?.Folding != 0 &&
                (payout == null || payout.ReceivingReactions);
            bool faceUp = !Opening && !PrivatePocket && (!me.Folded || (peekFolded && Motion?.Folding != 0));
            if (privatePair) BindPrivatePocket(parent, view);
            else if (!Opening && !me.Folded)
            {
                if ((publicMask & 1) == 0) DrawCard(parent, spots.Holes[0], PrivatePocket ? Cards.Hidden : me.First);
                if ((publicMask & 2) == 0) DrawCard(parent, spots.Holes[1], PrivatePocket ? Cards.Hidden : me.Second);
            }
            else if (faceUp && me.Folded)
            {
                if ((publicMask & 1) == 0) spots.Holes[0].Draw(parent, me.First, CardTone.Folded);
                if ((publicMask & 2) == 0) spots.Holes[1].Draw(parent, me.Second, CardTone.Folded);
            }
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
            if (!view.Settled && (faceUp || (privatePair && !me.Folded)))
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
