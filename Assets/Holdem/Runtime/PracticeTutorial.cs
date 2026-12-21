using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // This lesson is a separate set of public snapshots. It never opens a live
        // session, contributes to the archive or changes the player's preferences.
        TableView[] lesson;
        int lessonIndex;
        string lessonFeedback;

        void StartTutorial()
        {
            lesson = GuidedHand.Deal();
            LessonStep(0);
        }

        void LessonStep(int page)
        {
            lessonIndex = page;
            lessonFeedback = null;
            Open(Window.Tutorial);
        }

        void TutorialPanel()
        {
            var view = lesson[lessonIndex];
            var me = view.Seats[0];
            string title, explanation, question, answer, other = null, correction = null;
            switch (lessonIndex)
            {
                case 0:
                    title = "用最好的五张牌赢底池";
                    explanation = "你有两张底牌，只有自己能看。\n桌上会发五张大家都能用的公共牌。\n从七张中任选最强的五张来比大小。";
                    question = "大家投入的筹码叫底池。\n若其他人都弃牌，你就直接赢得底池。";
                    answer = "试一手";
                    break;
                case 1:
                    title = "翻牌前 · 补齐盲注";
                    explanation = "你是庄家，左边两人先下盲注。\n小盲投 5，大盲投 10。跟注要补差额。\n弃牌会放弃本手，已投的筹码不退。";
                    question = "你还没投入筹码。\n想花最少的筹码继续，该怎么做？";
                    answer = "跟注 " + view.CallCost;
                    other = "过牌";
                    correction = "桌上已有大盲 10，不能过牌。\n跟注 10 就能继续。";
                    break;
                case 2:
                    title = "翻牌 · 不花筹码也能继续";
                    explanation = "小盲弃牌，大盲过牌。翻出三张公共牌。\n你手里的 A 和桌上的 A 组成一对。\n翻牌后，庄家左边没弃牌的人先行动。";
                    question = "对手过牌，这轮还没人下注。\n怎样不花筹码看下一张牌？";
                    answer = "过牌";
                    other = "跟注";
                    correction = "没有要补的差额，点过牌即可。\n有人下注后才需要跟注。";
                    break;
                case 3:
                    title = "转牌 · 试一次加注";
                    explanation = "第四张公共牌是 K，你有了两对。\n对手下注 20，跟注就是补到 20。\n加注会提高本轮其他人要跟的金额。";
                    question = "想把本轮总额加到 40，该选哪个？";
                    answer = "加注到 40";
                    other = "跟注 20";
                    correction = "跟注只能补到 20。\n选加注到 40，本轮一共投入 40。";
                    break;
                case 4:
                    title = "河牌 · 最后一轮行动";
                    explanation = "对手补了 20，翻出第五张公共牌。\n这是河牌，之后不再发牌。\n对手过牌，你也过牌就能摊牌比大小。";
                    question = "你也可以下注。全下会投入剩余筹码，\n只能争夺自己有份的底池。";
                    answer = "过牌并摊牌";
                    break;
                case 5:
                    title = "摊牌 · 谁的牌更大";
                    explanation = "你和对手都有一对 A。\n你还有一对 K，对手的 Q 没配成对子。\n牌型不同，先比较牌型大小。";
                    question = "谁的五张牌更强，能赢下底池？";
                    answer = "我 · 两对";
                    other = "对手 · 一对";
                    correction = "两对大于一对。\n你的 A 和 K 都配成了对子。";
                    break;
                default:
                    title = "两对获胜，净赢 " + me.Net;
                    explanation = "金边标出了你的最佳五张牌。\n你投入 " + me.Paid + "，拿到 " + me.Award +
                        "，净赢 " + me.Net + "。\n牌型相同再比点数，花色不分大小。";
                    question = "实战时，点牌桌右上角的双牌图标，\n可以查看牌型大小。";
                    answer = "开始练习";
                    break;
            }

            Dialog(portrait ? 540 : compact ? 798 : 1050, portrait ? 736 : compact ? 404 : 580,
                "新手引导  ·  " + (lessonIndex + 1) + " / " + lesson.Length, Close);
            float w = pw - Pad * 2, buttonH = compact ? 46 : portrait ? 51 : 58;
            float buttonY = ph - buttonH - (compact ? 12 : portrait ? 16 : 24);
            float y = TitleH + (compact ? 11 : 17);
            float h = buttonY - y - (compact ? 10 : 16);
            float tableW = portrait ? w : w * .48f;
            float tableH = portrait ? Mathf.Min(284, h * .5f) : h;
            for (int i = 0; i < lesson.Length; i++)
                Box(panel, Pad + i * w / lesson.Length, TitleH, w / lesson.Length - 3, 3, i <= lessonIndex ? Gold : Line, 1);
            LessonTable(Box(panel, Pad, y, tableW, tableH, Hex(0x0E5342), 14), view, tableW, tableH);

            float x = portrait ? Pad : Pad + tableW + (compact ? 14 : 28);
            float textY = portrait ? y + tableH + 7 : y;
            float textW = pw - x - Pad, textH = h - (textY - y);
            float fs = compact ? 15 : portrait ? 16 : 21;
            Left(panel, title, x, textY, textW, textH * .22f, compact ? 19 : portrait ? 21 : 28, Gold, true);
            var body = Left(panel, explanation, x, textY + textH * .22f, textW, textH * .47f, fs, White);
            body.style.whiteSpace = WhiteSpace.Normal;
            var prompt = Left(panel, lessonFeedback ?? question, x, textY + textH * .7f, textW, textH * .3f,
                fs, lessonFeedback == null ? Mint : Gold, true);
            prompt.name = "tutorial-prompt";
            prompt.style.whiteSpace = WhiteSpace.Normal;

            float gap = compact || portrait ? 7 : 12;
            float back = portrait ? 76 : compact ? 110 : 151;
            float primaryW = w - back - gap;
            if (other != null) primaryW = (primaryW - gap) * .5f;
            Tap(panel, "tutorial-prev", lessonIndex == 0 ? "退出" : "上一步", Pad, buttonY, back, buttonH, fs,
                () => { if (lessonIndex == 0) Close(); else LessonStep(lessonIndex - 1); });
            bool swap = other != null && lessonIndex % 2 == 0;
            float first = Pad + back + gap, last = pw - Pad - primaryW;
            if (other != null)
                Tap(panel, "tutorial-other", other, swap ? last : first, buttonY, primaryW, buttonH, fs, () => {
                    lessonFeedback = correction;
                    dirty = true;
                }, "accent");
            Tap(panel, "tutorial-next", answer, swap ? first : last, buttonY, primaryW, buttonH, fs, () => {
                if (lessonIndex == lesson.Length - 1) StartPractice();
                else LessonStep(lessonIndex + 1);
            }, other == null ? "primary" : "accent");
        }

        void LessonTable(VisualElement field, TableView view, float w, float h)
        {
            field.name = "tutorial-table";
            float font = compact ? 14 : portrait ? 15 : 18;
            float gap = compact ? 4 : 6;
            float cw = Mathf.Min((w - 30 - 4 * gap) / 5, h * .20f);
            float left = (w - 5 * cw - 4 * gap) / 2;
            Left(field, "公共牌", left, 0, w * .45f, h * .18f, font, White, true);
            Right(field, "底池 " + view.Pot, w / 2, 0, w / 2 - left, h * .18f, font, Gold, true);
            var me = view.Seats[0];
            int[] best = lessonIndex == lesson.Length - 1 ? Evaluator.BestFive(me.First, me.Second, view.Board) : null;
            Func<int, CardTone> tone = card => best == null ? CardTone.Normal : Array.IndexOf(best, card) >= 0 ? CardTone.Best : CardTone.Gray;
            for (int i = 0; i < 5; i++)
            {
                float x = left + (cw + gap) * i;
                if (i < view.Board.Length) Card(field, view.Board[i], x, h * .18f, cw, tone:tone(view.Board[i]));
                else Slot(field, x, h * .18f, cw);
            }
            Box(field, left, h * .51f, w - 2 * left, 1, Hex(0x448672));
            for (int i = 0; i < 2; i++)
            {
                var seat = view.Seats[i == 0 ? 0 : 2];
                float center = w * (i == 0 ? .26f : .74f);
                Text(field, i == 0 ? "你的底牌" : "大盲的底牌", center - w / 4, h * .52f, w / 2,
                    h * .15f, font, i == 0 ? Gold : White, TextAnchor.MiddleCenter, true);
                Card(field, seat.First, center - gap / 2 - cw, h * .68f, cw, tone:tone(seat.First));
                Card(field, seat.Second, center + gap / 2, h * .68f, cw, tone:tone(seat.Second));
            }
        }
    }
}
