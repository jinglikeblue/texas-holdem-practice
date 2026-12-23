using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        PotLayer[] poolTargets, poolVisible;
        VisualElement poolDetail;
        int detailIndex = -1;

        // The sweep needs the future destinations before the static chip counts
        // change. A redraw between its last frame and the next deal must not show
        // the previous wager a second time.
        void PreparePools(TableView view)
        {
            bool arrived = OnlineTable && remoteSwept;
            var alreadyIn = hasReleasedBets && !view.Settled && !arrived ?
                PotLayer.From(view, released:spots.Absent) : view.Layers;
            poolTargets = spots.Layers = (Collecting != null || arrived) && !view.Settled ?
                PotLayer.From(view, true) : alreadyIn;
            poolVisible = arrived ? poolTargets : alreadyIn;
            spots.PoolBounds = default;
        }

        static string PoolName(int index) => index == 0 ? "主池" : "边池 " + index;

        // The plaque is visual only. Pot inspection continues to use the chip
        // stacks, and each wager is positioned after these bounds are reserved.
        void DrawPotTotal(VisualElement table, TableView view)
        {
            string amount = view.TableTotal.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
            string title = view.Settled && !Revealing ? "派彩" : "底池";
            var badge = new TableLayout.PotBadge(layout, portrait, amount);
            var bounds = spots.PotLabel = badge.Bounds;
            float w = bounds.width, h = bounds.height, split = badge.Split;
            var box = Box(table, bounds.x, bounds.y, w, h, Clear);
            box.name = "pot-total";
            if (badge.Framed)
            {
                float thickness = Mathf.Max(1f / density, badge.Size * .047f);
                box.generateVisualContent += ctx => {
                    var p = ctx.painter2D;
                    float inset = thickness * .5f, cut = h * .17f;
                    p.lineWidth = thickness;
                    p.strokeColor = Hex(0xE1BA6B);
                    p.fillColor = Hex(0x092F28);
                    p.BeginPath();
                    p.MoveTo(new Vector2(cut, inset)); p.LineTo(new Vector2(w - cut, inset));
                    p.LineTo(new Vector2(w - inset, cut)); p.LineTo(new Vector2(w - inset, h - cut));
                    p.LineTo(new Vector2(w - cut, h - inset)); p.LineTo(new Vector2(cut, h - inset));
                    p.LineTo(new Vector2(inset, h - cut)); p.LineTo(new Vector2(inset, cut));
                    p.ClosePath(); p.Fill(); p.Stroke();
                    p.strokeColor = Hex(0xB89C60);
                    p.BeginPath(); p.MoveTo(new Vector2(split, h * .25f));
                    p.LineTo(new Vector2(split, h * .75f)); p.Stroke();
                };
            }
            var label = Text(box, title, 0, 0, split, h, badge.Size * .74f, Hex(0xF3D899), bold:true);
            var number = Text(box, amount, split, -.025f * h, w - split, h, badge.Size, Hex(0xFFE19A), bold:true);
            number.name = "pot-amount";
            if (!badge.Framed)
            {
                label.style.unityTextOutlineWidth = number.style.unityTextOutlineWidth = 1.2f;
                label.style.unityTextOutlineColor = number.style.unityTextOutlineColor = Hex(0x07372E);
            }
        }

        void DrawPools(VisualElement parent, TableView view)
        {
            bool small = compact || portrait;
            bool finished = view.Settled && (Paying == null || Paying.FullyPaid);
            spots.Pot = layout.PoolBounds.center;
            if (!finished && poolTargets.Length != 0) spots.PoolBounds = layout.PoolBounds;
            // A single collected pool needs only its chips. Keep its hit area
            // and payout origin centred even when the chips have no caption.
            if (poolTargets.Length == 1) spots.Pools[0] = spots.Pot;
            if (!finished && poolVisible.Length == 1 && poolVisible[0].Amount > 0)
            {
                var layer = poolVisible[0];
                float h = layout.PoolBounds.height;
                float w = Mathf.Min(layout.PoolBounds.width, h * 2.2f);
                spots.PoolBounds = new Rect(spots.Pot.x - w / 2, spots.Pot.y - h / 2, w, h);
                var main = Box(parent, spots.PoolBounds.x, spots.PoolBounds.y, w, h, Clear);
                main.name = "pot-pile-0";
                DrawChips(main, layer.Amount, w / 2, h / 2, w * .90f, h * .89f);
                var hit = Tap(main, "pot-info-0", "", 0, 0, w, h, 1, () => ShowPoolDetail(view, layer, 0), "face-hit");
                hit.AddToClassList("result-interaction");
                hit.AddToClassList("pool-target");
                hit.tooltip = "查看争池玩家";
                Paying?.BindPile(0, main);
            }
            for (int i = 0; i < poolTargets.Length; i++)
            {
                var box = layout.PoolAt(i);
                float width = box.width, height = box.height, x = box.x, y = box.y;
                bool tight = width < 84;
                var graphic = layout.SidePotGraphic(box);
                if (poolTargets.Length > 1) spots.Pools[i] = box.position + graphic.center;
                if (finished || poolVisible.Length <= 1 || i >= poolVisible.Length) continue;
                PotLayer layer = poolVisible[i];
                if (layer.Amount <= 0) continue;
                bool own = !view.Spectating && layer.Includes(0);
                Color accent = own ? Gold : view.Spectating ? Mint : Muted;
                var group = Box(parent, x, y, width, height, own ? Hex(0x33432B) : Hex(0x0B4136), Mathf.Min(10, height * .25f));
                group.name = "pot-pile-" + i;
                Border(group, own ? Gold : Hex(0x56887B), own ? 1.3f : 1);
                DrawChips(group, layer.Amount, graphic.center.x - 1, graphic.center.y - 1, graphic.width, graphic.height);
                string title = PoolName(i);
                string amount = layer.Amount.ToString("N0");
                string status = view.Spectating ? "" : own ? "你可争" : "仅对手";
                float textX = graphic.xMax, usable = width - textX - 4;
                if (tight)
                {
                    float fs = Mathf.Min(height * .36f, usable / (i == 0 ? 2.2f : 3.1f), small ? 10.8f : 13);
                    float topRow = graphic.yMax - 1, amountHeight = height - topRow - 2;
                    Text(group, title, textX, 0, usable, topRow, fs, accent, TextAnchor.MiddleCenter, true);
                    if (width < 70) amount = layer.Amount.ToString();
                    string second = amount + (status.Length == 0 ? "" : " " + status);
                    float f = Mathf.Min(fs, amountHeight, (width - 4) / (.58f * amount.Length + (status.Length == 0 ? 0 : 3.3f)));
                    Text(group, second, 1, topRow, width - 4, amountHeight, f,
                        White, TextAnchor.MiddleCenter, true);
                }
                else
                {
                    float fs = Mathf.Min(small ? 12 : 15, height * .38f,
                        usable / ((i == 0 ? 2.4f : 3.3f) + .58f * amount.Length));
                    bool neutral = status.Length == 0;
                    Text(group, title + " " + amount, textX, 0, usable, (height - 2) * (neutral ? 1 : .55f),
                        fs, White, TextAnchor.MiddleCenter, true);
                    if (!neutral) Text(group, status, textX, height * .5f - 1, usable, height * .45f, fs * .9f, accent);
                }
                int index = i;
                var hit = Tap(group, "pot-info-" + i, "", -1, -1, width, height, 1,
                    () => ShowPoolDetail(view, layer, index), "face-hit");
                hit.AddToClassList("result-interaction");
                hit.AddToClassList("pool-target");
                hit.tooltip = title + " " + amount + " · 查看争池玩家";
                Paying?.BindPile(i, group);
            }
        }

        // Each token remains a separate top-down chip. Stack in overlapping rows
        // so the last tier still fits when eight pools share a phone screen.
        void DrawChips(VisualElement parent, int amount, float cx, float cy, float width, float height)
        {
            var pile = new TableLayout.ChipPile(amount, spots.ChipSize, width, height);
            for (int j = 0; j < pile.Count; j++)
            {
                int row = j / pile.Columns, col = j % pile.Columns;
                var offset = pile.Offset(j);
                Chip(parent, cx + offset.x, cy + offset.y, pile.Diameter,
                    (row + col) % 3 == 0 ? Hex(0xD97151) : col % 2 == 0 ? Hex(0xDA9E3B) : Hex(0xF0C45F));
            }
        }

        void HidePoolDetail()
        {
            poolDetail?.RemoveFromHierarchy();
            poolDetail = null;
            detailIndex = -1;
        }

        // Read-only details never pause the turn or restart an animation.
        void ShowPoolDetail(TableView view, PotLayer layer, int index)
        {
            bool same = detailIndex == index;
            HidePoolDetail();
            if (view != View || same || modal != Window.None) return;
            CloseReactionPicker();
            var names = new List<string>();
            for (int i = 0; i < view.Seats.Length; i++)
                if (layer.Includes(i)) names.Add(view.PlayerName(i) + (i == 0 && !view.Spectating ? "（你）" : ""));
            // Use wider columns for long names. Eligibility always refers
            // to the unabridged nickname, even on a narrow display.
            int columns = portrait || names.Exists(n => n.Length > 7) && compact ? 2 : 3;
            float width = Mathf.Min(tableWidth - 20, columns == 2 ? 396 : 548);
            float height = 52 + ((names.Count + columns - 1) / columns) * 34;
            var detail = poolDetail = Box(canvas, tableOrigin.x - safeArea.x / density + (tableWidth - width) / 2,
                Header + Mathf.Max(6, spots.PoolBounds.y - height - 6), width, height, Hex(0x0A2924), 12);
            detail.name = "pool-detail";
            detail.pickingMode = PickingMode.Position;
            detailIndex = index;
            Border(detail, Gold);
            Left(detail, PoolName(index) + " " + layer.Amount.ToString("N0") + " · " + names.Count + " 人可争",
                14, 0, width - 60, 43, 16, Gold, true);
            Symbol(detail, "pool-close", "close", width - 46, 0, 44, HidePoolDetail);
            float item = (width - 16) / columns;
            for (int i = 0; i < names.Count; i++)
            {
                var label = Text(detail, names[i], 7 + item * (i % columns), 42 + i / columns * 34,
                    item - 2, 32, 13, White);
                FitNickname(label, names[i], item - 2, 13, true, inspect:true);
            }
        }
    }
}
