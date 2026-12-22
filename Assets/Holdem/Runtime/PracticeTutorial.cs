using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // All lesson screens are read-only views of a separate demonstration.
        // They never touch a room, a live session, the archive or the profit list.
        TableView[] lesson;
        int lessonIndex, tripsIndex;
        static readonly string[] LessonSteps = { "翻牌前", "翻牌圈", "转牌圈", "摊牌" };
        static readonly string[] TripSteps = { "比三条", "比第一张", "比第二张", "平分" };

        void StartTutorial()
        {
            lesson = GuidedHand.Deal();
            LessonStep(0);
        }

        void LessonStep(int page)
        {
            lessonIndex = page;
            Open(Window.Tutorial);
        }

        void TripsStep(int page)
        {
            tripsIndex = page;
            Open(Window.Trips);
        }

        void TutorialPanel() => DrawLesson(false);
        void TripsPanel() => DrawLesson(true);

        void DrawLesson(bool trips)
        {
            int step = trips ? tripsIndex : lessonIndex;
            bool last = !trips && step == 3;
            string title = trips ? "三条比大小" : "新手引导  ·  " + (step + 1) + " / 4";
            Dialog(portrait ? 552 : 1030, portrait ? 746 : compact ? 468 : 606, title, Close);
            float w = pw - Pad * 2, gap = compact || portrait ? 6 : 11;
            float tabH = compact ? 40 : 44, tabsY = TitleH + (compact ? 5 : 10);
            float tabW = (w - 3 * gap) / 4;
            for (int k = 0; k < 4; k++)
            {
                int target = k;
                Tap(panel, "lesson-tab-" + k, (trips ? TripSteps : LessonSteps)[k],
                    Pad + k * (tabW + gap), tabsY, tabW, tabH, portrait ? 14 : Font - 1,
                    () => { if (trips) TripsStep(target); else LessonStep(target); },
                    k == step ? "selected" : "bare");
            }
            float by = ph - (compact ? 58 : portrait ? 72 : 79), bh = compact ? 46 : 55;
            float y = tabsY + tabH + gap, room = by - y - gap;
            float fw = portrait ? w : w * .565f;
            float fh = portrait ? Mathf.Min(341, room * .62f) : room;
            var field = Box(panel, Pad, y, fw, fh, Hex(0x0E5342), 14);
            field.name = trips ? "trips-table" : "tutorial-table";
            string headline, body;
            if (trips)
            {
                DrawTrips(field, fw, fh, GuidedHand.Trips(step));
                headline = new[] { "三条 8 胜过三条 7", "第一张踢脚牌，A 胜过 K",
                    "第二张踢脚牌，K 胜过 Q", "最佳五张一样，平分底池" }[step];
                body = new[] {
                    "双方都组成了三条。先比三张相同牌的点数。你的 8 大于对手的 7，到这里就能判定你赢。",
                    "双方都是三条 8。其余两张叫踢脚牌，按点数从大到小比。你的 A 胜过对手的 K，不用再比 9 和 Q。",
                    "三条之外的两张牌叫踢脚牌。双方都有三条 8，第一张踢脚牌都是公共牌 A。最后比 K 和 Q，你的 K 更大，所以你赢。",
                    "两人都用桌上的 8、8、8、A、K。其余底牌不参与比较，花色也不分大小。双方平分共同争夺的底池。"
                }[step];
            }
            else
            {
                DrawGuidedCards(field, lesson[step], fw, fh);
                headline = new[] { "跟注 10，补齐差额", "一对 A，可以过牌", "两对，加注到 40", "两对胜过一对，净赢 55" }[step];
                body = new[] {
                    "你的底牌是 A 和 K。大盲已下 10，你还没有投入筹码。点跟注补 10，底池就从 15 变为 25。",
                    "小盲已弃牌。翻出的 A 和你手中的 A 组成一对。对手已经过牌，这轮你也可以过牌，不用再投筹码。",
                    "转牌 K 让你又多了一对。对手下注 20。加注到 40 指本轮总投入 40，对手再补 20 就能跟注。",
                    "河牌双方过牌。金边标出你的最佳五张 A、A、K、K、7。你拿到 105，扣除投入的 50，净赢 55。"
                }[step];
            }
            float tx = portrait ? Pad : Pad + fw + (compact ? 14 : 24);
            float ty = portrait ? y + fh + gap : y;
            float tw = pw - Pad - tx, th = by - ty - 6;
            float titleH = Mathf.Min(59, th * .24f);
            float textSize = compact ? 14 : portrait ? 15 : 20;
            var name = Left(panel, headline, tx, ty, tw, titleH, Mathf.Min(tw / headline.Length,
                compact ? 18 : portrait ? 20 : 26), Gold, true);
            name.name = "tutorial-title";
            var explanation = Left(panel, body, tx, ty + titleH + 1, tw, th - titleH - 2, textSize, White);
            explanation.name = "tutorial-prompt";
            explanation.style.whiteSpace = WhiteSpace.Normal;
            explanation.style.unityTextAlign = TextAnchor.UpperLeft;

            float back = portrait ? 77 : compact ? 109 : 152;
            float left = Pad;
            Tap(panel, "tutorial-prev", trips ? "上一手" : step == 0 ? "退出" : "上一步", left, by,
                back, bh, Font, () => { if (trips) LessonStep(3); else if (step == 0) Close(); else LessonStep(step - 1); });
            left += back + gap;
            if (trips || last)
            {
                float extra = portrait ? 106 : compact ? 135 : 195;
                Tap(panel, "tutorial-extra", trips ? "重看" : "三条比大小", left, by, extra, bh,
                    portrait ? 14 : Font, () => TripsStep(2), "learn");
                left += extra + gap;
            }
            string action = trips ? "开始练习" : new[] { "跟注 10", "过牌", "加注到 40", "开始练习" }[step];
            Tap(panel, "tutorial-next", action, left, by, pw - Pad - left, bh, Font + 1, () => {
                if (last || trips) StartPractice();
                else LessonStep(step + 1);
            }, "primary");
            float resetW = compact || portrait ? 74 : 105;
            Tap(panel, "tutorial-restart", "从头看", pw - resetW - 59, (TitleH - 43) / 2, resetW, 43,
                Font - 2, () => LessonStep(0), "bare");
        }

        void DrawGuidedCards(VisualElement field, TableView view, float w, float h)
        {
            int step = lessonIndex;
            bool final = step == 3;
            var me = view.Seats[0];
            int[] best = final ? Evaluator.BestFive(me.First, me.Second, view.Board) : null;
            CardTone Tone(int value)
            {
                if (final) return Array.IndexOf(best, value) >= 0 ? CardTone.Best : CardTone.Gray;
                int rank = Cards.Rank(value);
                return step == 0 || rank == 14 || (step == 2 && rank == 13) ? CardTone.Best : CardTone.Normal;
            }
            float fs = compact ? 13 : portrait ? 15 : 18;
            float gap = compact ? 5 : 7, cw = Mathf.Min((w - 7 * gap) / 5, h * .204f);
            float left = (w - 5 * cw - 4 * gap) / 2, y = h * .17f;
            Left(field, "公共牌", 14, 0, w * .39f, h * .16f, fs, Muted);
            Right(field, (final ? "赢得 " : "底池 ") + view.Pot, w * .42f, 0, w * .58f - 14, h * .16f, fs + 2, Gold, true);
            for (int i = 0; i < 5; i++)
            {
                float x = left + i * (cw + gap);
                if (i < view.Board.Length) Card(field, view.Board[i], x, y, cw, tone:Tone(view.Board[i]));
                else Slot(field, x, y, cw);
            }
            Box(field, 12, h * .492f, w - 24, 1, Hex(0x568B75));
            for (int side = 0; side < 2; side++)
            {
                var seat = view.Seats[side * 2];
                float x = side * w / 2;
                float pwid = Mathf.Min(w * .117f, h * .194f);
                float start = x + (w / 2 - 2 * pwid - gap) / 2;
                Text(field, side == 0 ? "你的底牌" : "对手底牌", x, h * .50f, w / 2, h * .113f, fs, side == 0 ? Gold : Muted);
                for (int i = 0; i < 2; i++)
                {
                    int value = i == 0 ? seat.First : seat.Second;
                    Card(field, value, start + i * (pwid + gap), h * .618f, pwid,
                        tone:side == 0 ? Tone(value) : final ? CardTone.Gray : CardTone.Normal);
                }
                string caption = side == 0 ? new[] { "本轮 0 → 10", "一对 A", "本轮 0 → 40", "两对 · 净赢 55" }[step] :
                    new[] { "大盲 10", "已过牌", "下注 20", "一对 A" }[step];
                Text(field, caption, x, h * .88f, w / 2, h * .12f, fs, side == 0 ? Gold : Muted, bold:true);
                float d = Mathf.Min(30, pwid * .64f);
                if (step == 0 || step == 2) Chip(field, start - d * .8f, h * .745f, d, side == 0 ? Gold : Hex(0xD97954));
                else if (final && side == 0) Trophy(field, start - d * 1.38f, h * .744f - d * .57f, d * 1.14f);
                else if (!final) Icon(field, "check", start - d * 1.25f, h * .744f - d * .5f, d, Mint);
            }
        }

        // Equal ranks line up vertically. Grey cards are left out of BestFive.
        void DrawTrips(VisualElement field, float w, float h, GuidedHand.TripsExample demo)
        {
            float fs = compact ? 12 : portrait ? 13 : 17;
            float cw = Mathf.Min(w * .097f, h * .16f), gap = cw * .14f;
            float start = (w - 5 * cw - 4 * gap) * .5f;
            Text(field, "公共牌", 0, 0, w, h * .11f, fs, Muted);
            for (int i = 0; i < 5; i++)
                Card(field, demo.Board[i], start + (cw + gap) * i, h * .12f, cw);
            Box(field, 10, h * .368f, w - 20, 1, Hex(0x568B75));
            float size = Mathf.Min(w * .093f, h * .166f);
            float pitch = size * 1.105f;
            float first = w * .376f, left = w * .102f;
            float[] xs = { first, first + pitch, first + pitch * 2, first + pitch * 3.35f, first + pitch * 4.58f };
            void HeaderLabel(string title, float x, bool active)
            {
                Text(field, title, x - w * .066f, h * .377f, w * .132f, h * .093f,
                    Mathf.Min(fs, w * .039f), active ? Gold : Muted, bold:true);
            }
            HeaderLabel("底牌", left + pitch, false);
            HeaderLabel("三条", xs[1] + size / 2, demo.Highlight(0));
            HeaderLabel("第1张", xs[3] + size / 2, demo.Highlight(3));
            HeaderLabel("第2张", xs[4] + size / 2, demo.Highlight(4));
            for (int row = 0; row < 2; row++)
            {
                float y = h * (.49f + row * .258f);
                var hand = row == 0 ? demo.Mine : demo.Other;
                var five = row == 0 ? demo.MyFive : demo.TheirFive;
                Text(field, row == 0 ? "你" : "对手", 0, y, left, size * 1.36f, fs, row == 0 ? Gold : White, bold:true);
                for (int j = 0; j < 2; j++)
                    Card(field, hand[j], left + j * pitch, y, size,
                        tone:Array.IndexOf(five, hand[j]) >= 0 ? CardTone.Normal : CardTone.Gray);
                Icon(field, "forward", w * .317f, y + size * .44f, size * .42f, Muted);
                for (int j = 0; j < 5; j++)
                    Card(field, five[j], xs[j], y, size, tone:demo.Highlight(j) ? CardTone.Best : CardTone.Normal);
            }
        }
    }
}
