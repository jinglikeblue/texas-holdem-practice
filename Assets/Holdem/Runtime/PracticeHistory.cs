using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // Records contain only settled hands. The player can enter a marked pre-action frame directly.
        void HistoryPanel()
        {
            Dialog(745, 678, "历史牌局  ·  " + storage.History.Count + " 手", LeaveHistory);
            var matches = new List<HandSummary>();
            foreach (var log in storage.History)
                if (!markedFilter || log.MarkCount > 0) matches.Add(log);

            float inner = pw - Pad * 2;
            float tabH = compact ? 48 : 52;
            Tap(panel, "all-hands", "全部", Pad, TitleH + 4, 82, tabH, Font - 1, () => {
                markedFilter = false; historyPage = 0; dirty = true;
            }, markedFilter ? "bare" : "selected");
            Tap(panel, "marked-hands", "有标记", Pad + 88, TitleH + 4, 92, tabH, Font - 1, () => {
                markedFilter = true; historyPage = 0; dirty = true;
            }, markedFilter ? "selected" : "bare");
            Tap(panel, "clear-hands", "清空", pw - Pad - 72, TitleH + 4, 72, tabH, Font - 1,
                () => Open(Window.Erase), "bare").SetEnabled(storage.History.Count > 0);
            if (matches.Count == 0)
            {
                Text(panel, markedFilter ? "还没有标记过决策" : "完成第一手后，牌谱会出现在这里",
                    Pad, ph * .43f, inner, 78, Font, Muted);
                return;
            }

            float start = TitleH + tabH + 16;
            int pageSize = Mathf.Max(1, Mathf.FloorToInt((ph - start - 73) / (compact ? 63 : 80)));
            int pages = (matches.Count + pageSize - 1) / pageSize;
            historyPage = Mathf.Clamp(historyPage, 0, pages - 1);
            float rowH = (ph - start - 73) / pageSize;
            for (int i = 0; i < pageSize && i + pageSize * historyPage < matches.Count; i++)
            {
                var log = matches[i + pageSize * historyPage];
                var button = Tap(panel, "hand-" + i, "", Pad, start + i * rowH, inner, rowH - 5, Font, () => StartReplay(log));
                float cw = Mathf.Min(36, rowH * .44f);
                float y = (rowH - 5 - cw * 1.36f) / 2;
                Card(button, log.First, 10, y, cw);
                Card(button, log.Second, 13 + cw, y, cw);
                float left = cw * 2 + 25;
                string title = (string.IsNullOrEmpty(log.RoomHand) ? "第 " : "联机 ") + log.Number + " 手 · " + log.Count + " 人";
                Left(button, title, left, y - 1, inner - left - 70, cw * .7f, Font, White, true);
                string date = log.Time.Length >= 16 ? log.Time.Substring(5) : log.Time;
                if (portrait && date.Length > 11) date = date.Substring(0, 11);
                Left(button, date, left, y + cw * .67f, inner - left - 65, cw * .69f, Font - 3, Muted);
                Right(button, Delta(log.Net), inner - 94, 0, 78, rowH - 5, Font, DeltaColor(log.Net), true);
                if (log.MarkCount > 0) Icon(button, "mark", inner - (portrait ? 98 : 130), rowH * .5f - 12, 19, Gold);
            }
            float footer = ph - 63;
            Tap(panel, "previous-page", "上一页", Pad, footer, 87, 48, Font - 1,
                () => { historyPage--; dirty = true; }, "bare").SetEnabled(historyPage > 0);
            Text(panel, (historyPage + 1) + " / " + pages, pw / 2 - 54, footer, 108, 48, Font, Muted);
            Tap(panel, "next-page", "下一页", pw - Pad - 87, footer, 87, 48, Font - 1,
                () => { historyPage++; dirty = true; }, "bare").SetEnabled(historyPage + 1 < pages);
        }

        void ActionsPanel()
        {
            Dialog(650, 655, Reviewing ? "选择复盘步骤" : "本手记录", Close);
            var log = Reviewing ? replay : LiveRecord;
            float inner = pw - 2 * Pad, itemW = inner - 18;
            float step = portrait || compact ? 51 : 55;
            var scroller = Scroll(TitleH + 9, ph - TitleH - 27, inner, out var list);
            int pointer = Reviewing ? frame : log.Frames.Count - 1;
            for (int i = 0; i < log.Frames.Count; i++)
            {
                var state = log.Frames[i];
                int selected = i;
                VisualElement row = Reviewing ?
                    (VisualElement)Tap(list, "frame-" + i, "", 0, step * i, itemW, step - 2, Font, () => Jump(selected),
                        i == pointer ? "selected" : "bare") :
                    Box(list, 0, step * i, itemW, step - 2, i == pointer ? Hex(0x26574A) : Clear, 7);
                Left(row, state.Stage, 6, 0, 72, step - 2, Font - 2, Muted);
                float detail = portrait ? 63 : 86;
                float reserve = state.ActionMs > 0 ? 85 : 25;
                var desc = Left(row, state.Event, detail, 0, itemW - detail - reserve, step - 2, Font - 1, White);
                desc.style.whiteSpace = WhiteSpace.Normal;
                if (state.ActionMs > 0)
                {
                    string time = state.ActionMs < 1000 ? "<1 秒" : DecisionClock.Format(state.ActionMs);
                    Right(row, time, itemW - 87, 0, 60, step - 2, Font - 3, Muted);
                }
                if (log.Marks.Contains(i)) Icon(row, "mark", itemW - 24, (step - 22) / 2, 20, Gold);
            }
            list.style.height = log.Frames.Count * step;
            scroller.schedule.Execute(() => scroller.scrollOffset = new Vector2(0, Mathf.Max(0, pointer * step - ph * .35f)));
        }

        // Only an explicit request in a settled replay opens the detailed breakdown.
        void ResultsPanel()
        {
            var view = replay.Last;
            var me = view.Seats[0];
            var main = view.Pots[0];
            var best = view.Seats[main.Winners[0]];
            string heading = "第 " + replay.Number + " 手 · 结算";
            float desired = 356 + view.Seats.Length * 47 + (view.Showdown ? 46 : 0);
            if (portrait || view.Pots.Length > 1 || main.Winners.Length > 1) desired += 46;
            Dialog(792, Mathf.Min(685, desired), heading, Close);
            Right(panel, "本手 " + Delta(me.Net), pw * .43f, 0, pw * .57f - 65, TitleH, Font + 2, DeltaColor(me.Net), true);
            float footer = compact ? 73 : 91;
            float inner = pw - Pad * 2;
            float bodyH = ph - TitleH - footer - 5;
            // On short screens the summary stays visible while the player list scrolls beside it.
            float width = compact ? inner * .5f - 10 : inner - 18;
            float listWidth = compact ? inner - width - 20 : inner;
            var scroll = Scroll(TitleH + 5, bodyH, listWidth, out var list);
            var summary = list;
            if (compact)
            {
                summary = Box(panel, Pad, TitleH + 5, width, bodyH, Clear);
                scroll.style.left = Pad + width + 20;
                Box(panel, Pad + width + 9, TitleH + 10, 1, bodyH - 10, Line);
            }
            float y = 0;
            string winners = view.PlayerName(main.Winners[0]) + " ";
            string win = main.Winners.Length == 1 ? winners + "赢得" : "平分";
            string headline = win + (view.Pots.Length > 1 ? "主池 " : "底池 ") + main.Amount.ToString("N0");
            Left(summary, headline, 0, y, width, compact ? 34 : 46, Font + 4, Gold, true);
            y += compact ? 35 : 47;
            if (view.Showdown)
            {
                var five = Evaluator.BestFive(best.First, best.Second, view.Board);
                float cw = compact ? 33 : portrait ? Mathf.Min(48, (width - 28) / 5) : 55;
                for (int i = 0; i < five.Length; i++) Card(summary, five[i], i * (cw + 6), y, cw);
                float tx = portrait ? 0 : (cw + 6) * 5 + (compact ? 2 : 10);
                float ty = portrait ? y + cw * 1.36f + 2 : y;
                string reason = view.ShowdownReason();
                float textH = compact ? 45 : 72;
                if (!portrait && reason.Length > 0) textH /= 2;
                Left(summary, view.MadeHand(main.Winners[0]), tx, ty, width - tx, portrait ? 33 : textH,
                    compact ? 14 : Font + 1, White, true);
                if (portrait) Right(summary, reason, width * .44f, ty, width * .56f, 33, 14, Mint);
                else if (reason.Length > 0)
                    Left(summary, reason, tx, ty + textH, width - tx, textH, compact ? 12 : 17, Mint);
                y += cw * 1.36f + (portrait ? 40 : 14);
            }
            else
            {
                Left(summary, "其他人已弃牌，获胜者无需亮牌。", 0, y, width, 34, Font - 1, Muted);
                y += 43;
            }
            var account = Box(summary, 0, y, width, 71, Hex(0x0F2D28), 9);
            string[] labels = { "投入", "派彩", "退回", "剩余" };
            int[] amounts = { me.Paid, me.Award, me.Refund, me.Chips };
            for (int i = 0; i < 4; i++)
            {
                Text(account, labels[i], width / 4 * i, 4, width / 4, 28, Font - 2, Muted);
                Text(account, amounts[i].ToString("N0"), width / 4 * i, 31, width / 4, 33, Font + 1, White, TextAnchor.MiddleCenter, true);
            }
            y = compact ? 0 : y + 82;
            width = listWidth - 18;
            for (int pot = 0; pot < view.Pots.Length; pot++)
            {
                var prize = view.Pots[pot];
                if (view.Pots.Length == 1 && prize.Winners.Length == 1) break;
                for (int i = 0; i < prize.Winners.Length; i++)
                {
                    int winner = prize.Winners[i];
                    string potName = view.Pots.Length == 1 ? "平分" : pot == 0 ? "主池" : "边池 " + pot;
                    Left(list, potName + "  ·  " + view.PlayerName(winner), 0, y, width * .6f, 35, Font - 1, Gold);
                    Right(list, "+" + prize.Shares[i], width * .59f, y, width * .41f, 35, Font - 1, Gold);
                    y += 35;
                }
            }

            for (int i = 0; i < view.Seats.Length; i++)
            {
                var p = view.Seats[i];
                Box(list, 0, y, width, 1, Line);
                string name = view.PlayerName(i);
                Left(list, name, 0, y, 52, 47, Mathf.Min(Font - 1, 67f / name.Length), i == 0 ? Gold : p.Folded ? Muted : White);
                if (p.Visible)
                {
                    Card(list, p.First, 54, y + 6, 25);
                    Card(list, p.Second, 82, y + 6, 25);
                }
                string hand = p.Folded ? "弃牌" : view.Showdown ? view.MadeHand(i) : "未摊牌";
                Left(list, hand, 118, y, width - 177, 47, Font - 2, p.Folded ? Muted : White);
                Right(list, Delta(p.Net), width - 72, y, 72, 47, Font - 1, DeltaColor(p.Net));
                y += 47;
            }
            list.style.height = y + 2;
            float bw = (inner - 16) / 3;
            float by = ph - footer + 8, bh = compact ? 50 : 60;
            Tap(panel, "see-table", "看牌桌", Pad, by, bw, bh, Font, Close);
            Tap(panel, "review", replay.Marks.Count > 0 ? "回看标记" : "回到开局", Pad + bw + 8, by, bw, bh,
                Font, () => Jump(replay.NextMark(-1)), "accent");
            Tap(panel, "end-review", "退出复盘", pw - Pad - bw, by, bw, bh, Font, EndReplay, "primary");
        }
    }
}
