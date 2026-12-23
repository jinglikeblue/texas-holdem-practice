using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // The chart uses real card IDs. Names and comparisons come from the same
        // evaluator as settlement. The royal flush is the highest straight flush.
        static readonly int[][] RankExamples = {
            new[] { 12, 11, 10, 9, 8 }, new[] { 20, 19, 18, 17, 16 },
            new[] { 7, 20, 33, 46, 1 }, new[] { 11, 24, 50, 6, 19 },
            new[] { 51, 48, 45, 43, 40 }, new[] { 29, 41, 14, 0, 12 },
            new[] { 6, 19, 45, 10, 28 }, new[] { 10, 23, 31, 44, 33 },
            new[] { 10, 23, 12, 50, 32 }, new[] { 12, 50, 44, 15, 26 }
        };
        static readonly string[] RankNotes = {
            "最高的同花顺", "同花色且连续", "四张同点数", "三条加一对", "五张同花色",
            "五张连续的牌", "三张同点数", "两个不同对子", "两张同点数", "按点数逐张比"
        };

        // Use a whole number of physical pixels on both sides. Separate
        // rounding of the left and right edges can otherwise differ by a pixel.
        float TableToolSize => Mathf.Ceil((compact || portrait ? TableLayout.SmallTool : 48) * density) / density;

        // Mirror the two existing right-hand tools. A spectator may read the
        // public leaderboard without gaining access to private room reports.
        void RoomTableTools(float left, float top)
        {
            float size = TableToolSize;
            void Tool(string id, string kind, string title, float y, System.Action show)
            {
                var button = Tap(canvas, id, "", left, y, size, size, 1, show);
                Icon(button, kind, size * .19f - 1, size * .19f - 1, size * .62f, Gold);
                button.tooltip = title;
                button.SetEnabled(!retrying);
            }
            if (room.CanScore) Tool("room-scores", "scores", "房间积分与导出", top, OpenScores);
            if (QuickRoom) Tool("room-leaders", "cup", "入座即玩盈利榜", top + size + 6, OpenLeaders);
        }

        void TableTools(float right, float top)
        {
            float size = TableToolSize;
            var parent = canvas;
            var b = Tap(parent, "hand-ranks", "", right - size, top, size, size, 1, () => Open(Window.HandRanks));
            b.tooltip = "查看牌型大小";
            float w = size * .4f, h = size * .53f;
            var back = Box(b, .18f * size, .21f * size, w, h, Panel, 2);
            Border(back, Gold, 1.5f);
            back.style.rotate = new Rotate(new Angle(-13, AngleUnit.Degree));
            var face = Box(b, .39f * size, .23f * size, w, h, Gold, 2);
            face.style.rotate = new Rotate(new Angle(9, AngleUnit.Degree));
            Text(face, "♠", 0, 0, w, h, w * .8f, Ink);

            // A single log entry, directly below the hand rankings on every orientation.
            var log = Tap(parent, Reviewing ? "timeline" : "log", "", right - size, top + size + 6,
                size, size, 1, () => Open(Window.Actions));
            Icon(log, "history", size * .21f - 1, size * .21f - 1, size * .58f, Gold);
            log.tooltip = Reviewing ? "选择复盘步骤" : "本手记录";
        }

        // This label exists only while actual faces are drawn. Never precompute it
        // for a covered pocket, including when a board card is still turning over.
        void PocketRank(VisualElement parent, TableView view, float cx, float y, float cardW, float height)
        {
            string hand = view.CurrentHand();
            if (hand.Length == 0) return;
            float width = cardW * 2.21f;
            var label = Text(parent, hand, cx - width / 2, y, width, height,
                Mathf.Min(height * .72f, width / hand.Length), Gold, TextAnchor.MiddleCenter, true);
            label.name = "current-hand";
            label.style.backgroundColor = Hex(0x092F27);
            Round(label, height / 2);
        }

        void HandRanksPanel()
        {
            Dialog(portrait ? 470 : compact ? 790 : 1010, portrait ? 780 : compact ? 424 : 650,
                "牌型大小  ·  从强到弱", Close);
            float gap = compact ? 12 : 24;
            float width = pw - 2 * Pad, colW = portrait ? width : (width - gap) * .5f;
            float noteH = compact ? 48 : portrait ? 72 : 68;
            float rowH = (ph - TitleH - noteH) / (portrait ? 10 : 5);
            for (int i = 0; i < RankExamples.Length; i++)
            {
                int col = portrait ? 0 : i / 5, row = portrait ? i : i % 5;
                RankRow(panel, i, Pad + col * (colW + gap), TitleH + row * rowH, colW, rowH);
            }
            Box(panel, Pad, ph - noteH, width, 1, Line);
            string rule = "只比最佳五张，先比牌型，再比点数。" + (portrait ? "\n" : "") + "花色不分高低，五张一样大就平分底池。";
            var tie = Text(panel, rule, Pad, ph - noteH, width, noteH, compact ? 13 : portrait ? 14 : 18, Muted);
            tie.style.whiteSpace = WhiteSpace.Normal;
        }

        void RankRow(VisualElement parent, int index, float x, float y, float w, float h)
        {
            var cards = RankExamples[index];
            float gap = w < 370 ? 3 : 5;
            float cw = Mathf.Min(h * .60f, (w * .55f - 4 * gap) / 5);
            float no = w < 370 ? 23 : 36;
            float font = w < 370 ? 15 : 19;
            float tx = x + no + 5, tw = w - no - 5 - 5 * (cw + gap);
            string name = Evaluator.CategoryName(Evaluator.Score(cards, cards.Length));
            Text(parent, (index + 1).ToString(), x, y, no, h, font - 1, Gold, TextAnchor.MiddleCenter, true);
            Left(parent, name, tx, y + h * .06f, tw, h * .48f, font, White, true);
            Left(parent, RankNotes[index], tx, y + h * .5f, tw, h * .41f, font - 3, Muted);
            for (int i = 0; i < 5; i++)
                Card(parent, cards[i], x + w - cw - (4 - i) * (cw + gap), y + h * .5f - cw * .68f, cw).name = "rank-example";
            Box(parent, x, y + h - 1, w, 1, Line);
        }
    }
}
