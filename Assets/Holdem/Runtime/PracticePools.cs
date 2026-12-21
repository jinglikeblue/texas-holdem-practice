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
            poolTargets = spots.Layers = (Collecting != null || arrived) && !view.Settled ?
                PotLayer.From(view, true) : view.Layers;
            poolVisible = arrived ? poolTargets : view.Layers;
            spots.PoolBounds = default;
        }

        static string PoolName(int index) => index == 0 ? "主池" : "边池 " + index;

        void DrawPools(VisualElement parent, TableView view)
        {
            bool small = compact || portrait;
            bool finished = view.Settled && (Paying == null || Paying.FullyPaid);
            spots.Pot = layout.PoolBounds.center;
            if (!finished && poolTargets.Length != 0) spots.PoolBounds = layout.PoolBounds;
            for (int i = 0; i < poolTargets.Length; i++)
            {
                var box = layout.PoolAt(i);
                float width = box.width, height = box.height, x = box.x, y = box.y;
                bool tight = width < 84;
                float graphic = Mathf.Min(width * (tight ? .36f : .39f), height * 1.48f);
                float tokenX = graphic / 2 + 2, tokenY = tight ? height * .27f : height / 2;
                spots.Pools[i] = new Vector2(x + tokenX, y + tokenY);
                if (finished || i >= poolVisible.Length) continue;
                PotLayer layer = poolVisible[i];
                if (layer.Amount <= 0) continue;
                bool own = !view.Spectating && layer.Includes(0);
                Color accent = own ? Gold : view.Spectating ? Mint : Muted;
                var group = Box(parent, x, y, width, height, own ? Hex(0x33432B) : Hex(0x0B4136), Mathf.Min(10, height * .25f));
                group.name = "pot-pile-" + i;
                Border(group, own ? Gold : Hex(0x56887B), own ? 1.3f : 1);
                DrawChips(group, layer.Amount, tokenX - 1, tokenY - 1, graphic, height * (tight ? .44f : .85f));
                string title = PoolName(i);
                string amount = layer.Amount.ToString("N0");
                string status = view.Spectating ? "" : own ? "你可争" : "仅对手";
                float textX = graphic + 2, usable = width - textX - 4;
                if (tight)
                {
                    float fs = Mathf.Min(height * .36f, usable / (i == 0 ? 2.2f : 3.1f), small ? 10.8f : 13);
                    Text(group, title, textX, 0, usable, height * .49f, fs, accent, TextAnchor.MiddleCenter, true);
                    if (width < 70) amount = layer.Amount.ToString();
                    string second = amount + (status.Length == 0 ? "" : " " + status);
                    float f = Mathf.Min(fs, (width - 4) / (.58f * amount.Length + (status.Length == 0 ? 0 : 3.3f)));
                    Text(group, second, 1, height * .46f - 1, width - 4, height * .52f, f,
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
        static void DrawChips(VisualElement parent, int amount, float cx, float cy, float width, float height)
        {
            int count = PotLayer.ChipCount(amount);
            int cols = count <= 1 ? 1 : count <= 5 ? 3 : count < 20 ? 4 : 5;
            int rows = (count + cols - 1) / cols;
            float d = Mathf.Min(width / (1 + (cols - 1) * .65f), height / (1 + (rows - 1) * .34f));
            for (int j = 0; j < count; j++)
            {
                int row = j / cols, col = j % cols, across = Mathf.Min(cols, count - row * cols);
                float x = cx + (col - (across - 1) * .5f) * .65f * d;
                float y = cy + (row - (rows - 1) * .5f) * .34f * d;
                Chip(parent, x, y, d, (row + col) % 3 == 0 ? Hex(0xD97151) : col % 2 == 0 ? Hex(0xDA9E3B) : Hex(0xF0C45F));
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
            float width = Mathf.Min(tableWidth - 20, 348);
            float height = 52 + ((names.Count + 2) / 3) * 34;
            var detail = poolDetail = Box(canvas, tableOrigin.x - safeArea.x / density + (tableWidth - width) / 2,
                Header + Mathf.Max(6, spots.PoolBounds.y - height - 6), width, height, Hex(0x0A2924), 12);
            detail.name = "pool-detail";
            detail.pickingMode = PickingMode.Position;
            detailIndex = index;
            Border(detail, Gold);
            Left(detail, PoolName(index) + " " + layer.Amount.ToString("N0") + " · " + names.Count + " 人可争",
                14, 0, width - 60, 43, 16, Gold, true);
            Symbol(detail, "pool-close", "close", width - 46, 0, 44, HidePoolDetail);
            float item = (width - 16) / 3;
            for (int i = 0; i < names.Count; i++)
                Text(detail, names[i], 7 + item * (i % 3), 42 + i / 3 * 34, item, 32, 13, White);
        }
    }
}
