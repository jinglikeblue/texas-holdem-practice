using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        void ActionBar(VisualElement bar, TableView view, float w, float h)
        {
            bool turn = CanActNow;
            int cost = view.CallCost;
            string main = turn ? "轮到你行动" : view.Actor < 0 ? "本轮结束" : view.PlayerName(view.Actor) + " 正在行动";
            string hint = view.Event;
            if (turn && Options.Hints && !OnlineTable)
            {
                hint = cost == 0 ? "可免费过牌" : "需跟 " + cost;
                if (view.CanRaise) hint += "  ·  " + (view.MinTo == view.MaxTo ? "可全下" :
                    view.Price == 0 ? "最低下注 " + view.MinTo : "最低加到 " + view.MinTo);
                string river = view.RiverPrice();
                if (river.Length > 0)
                    hint = (portrait || compact) ? river : hint + "  ·  " + river;
            }
            if (view.Seats[0].Folded) main = "你已弃牌";
            if (view.Seats[0].Chips == 0) main = "你已全下";
            if (Collecting != null) main = "筹码归池";
            else if (Dealing)
            {
                main = Opening ? "发底牌" : view.Stage;
                hint = view.AllInRevealed ? "全下摊牌" :
                    "盲注 " + (view.BigBlind / 2) + " / " + view.BigBlind + "   ·   " + view.Seats.Length + " 人桌";
            }
            else if (view.AllInRevealed)
            {
                main = "全下摊牌";
                hint = view.Board.Length < 5 ? "亮出底牌后继续发公共牌" : "河牌已发出，准备结算";
            }
            else if (Motion != null)
            {
                main = view.Event;
                hint = "底池 " + view.Pot.ToString("N0");
            }
            if (view.AllInRevealed && view.Pot > view.TableTotal)
            {
                int owner = 0;
                for (int i = 1; i < view.Seats.Length; i++)
                    if (view.Seats[i].Paid > view.Seats[owner].Paid) owner = i;
                hint = "多投 " + (view.Pot - view.TableTotal) + " 退回" + (owner == 0 ? "给你" : "给 " + view.PlayerName(owner));
            }
            if (OnlineTable && view.Actor >= 0 && OfflineSeat(view, view.Actor))
            {
                main = "等待 " + view.PlayerName(view.Actor) + " 重连";
                hint = QuickRoom ? "掉线保座 30 秒，到期释放座位" : "保留 30 秒，超时自动过牌或弃牌";
            }
            if (AwayNow)
            {
                main = "暂离中";
                hint = "轮到你时自动弃牌，盲注照扣";
            }
            if (OnlineTable && !CanSendMove)
            {
                main = retrying ? "正在重连" : "正在确认行动";
                hint = retrying ? "连接恢复后将同步牌局" : "等待服务器响应";
            }
            Label detailLine;
            if (compact)
            {
                float titleSize = main.Length >= 10 ? 14 : 16;
                var title = Text(bar, main, 6, 9, w - 12, 40, titleSize, White, TextAnchor.MiddleCenter, true);
                if (main.Length >= 10) FitNickname(title, main, w - 12, titleSize, true);
                detailLine = Text(bar, hint, 8, 43, w - 16, 54, 14, Muted);
                detailLine.style.whiteSpace = WhiteSpace.Normal;
            }
            else if (portrait)
            {
                Left(bar, main, 16, 17, w - 32, 36, 19, White, true);
                detailLine = Left(bar, hint, 16, 55, w - 32, 34, 15, Muted);
            }
            else
            {
                Left(bar, main, 42, 19, w * .43f, 42, 23, White, true);
                detailLine = Left(bar, hint, 42, 61, w * .43f, 36, 18, Muted);
            }
            if (turn && ActionLimitMs > 0)
            {
                turnWarning = detailLine;
                if (WarnAutoAway) PaintTurnWarning();
            }

            if (!turn)
            {
                if (OnlineTable)
                {
                    OnlineWaiting(bar, w, h);
                    return;
                }
                bool skip = view.Seats[0].Folded || view.Seats[0].Chips == 0;
                float width = compact ? w - 28 : portrait ? (w - 42) / 2 : 178;
                float x = compact ? 14 : w - width - (portrait ? 16 : 42);
                float height = compact ? 54 : 60;
                float y = compact ? h - height - 22 : portrait ? h - height - 18 : (h - height) / 2;
                Tap(bar, "speed", "速度  " + Speeds[Options.Pace], x, y, width, height, compact ? 16 : portrait ? 17 : 19,
                    () => { SetOptions(() => Options.Pace = (Options.Pace + 1) % 3); untilNext = .12f; });
                if (skip && !fastForward)
                    Tap(bar, "skip", "快进到结算", compact ? x : x - width - 10, compact ? y - 65 : y,
                        width, height, compact ? 16 : portrait ? 17 : 19, FastForward, "accent");
                return;
            }

            int count = (cost > 0 ? 1 : 0) + 1 + (view.CanRaise ? 1 : 0);
            float gap = compact || portrait ? 9 : 15;
            float total = compact ? w - 24 : portrait ? w - 28 : Mathf.Min(645, w * .54f);
            float bw = compact ? total : (total - gap * (count - 1)) / count;
            float bh = compact ? Mathf.Min(62, (h - 126) / 3) : portrait ? 62 : 66;
            float bx = compact ? 12 : portrait ? 14 : w - total - 40;
            float by = compact ? h - 16 - count * bh - (count - 1) * gap : portrait ? h - bh - 17 : (h - bh) / 2;
            float fs = compact || portrait ? 17 : 22;
            if (cost > 0)
            {
                Tap(bar, "fold", "弃牌", bx, by, bw, bh, fs, () => Submit(new Decision(Move.Fold)), "fold");
                if (compact) by += bh + gap; else bx += bw + gap;
            }
            string label = cost == 0 ? "过牌" : (view.AllInCall ? "全下 " : "跟注 ") + cost;
            Tap(bar, "call", label, bx, by, bw, bh, portrait && label.Length > 6 ? fs - 2 : fs,
                () => Submit(Decision.Passive(view)), "primary");
            if (view.CanRaise)
            {
                if (compact) by += bh + gap; else bx += bw + gap;
                Tap(bar, "raise", view.MinTo == view.MaxTo ? "全下" : view.RaiseVerb, bx, by, bw, bh, fs, () => {
                    if (view.MinTo == view.MaxTo) Submit(Decision.Aggressive(view, view.MaxTo));
                    else
                    {
                        selectedPreset = RaisePreset.Minimum;
                        target = view.MinTo;
                        showRaise = true;
                        dirty = true;
                    }
                }, "accent");
            }
        }

        // Amount edits are local until the final confirmation. Frame/turn is unchanged during editing.
        // Labels are paired with an enum, so button, hotkey and displayed total
        // always refer to the same operation. Endpoints are independent controls.
        static readonly string[] PresetNames = { "", "最小", "2× 大盲", "3× 大盲", "1/3 底池", "1/2 底池", "底池", "2× 底池", "全下", "3× 底池" };
        static readonly string[] PresetIds = { "", "preset-0", "raise-2x", "raise-3x", "raise-third", "preset-1", "raise-pot", "raise-double-pot", "preset-2", "raise-triple-pot" };

        void RaiseBar(VisualElement bar, TableView view, float w, float h)
        {
            bool wide = !portrait && !compact;
            float edge = compact ? 10 : portrait ? 14 : 40, inner = w - 2 * edge;
            float fs = compact ? 16 : portrait ? 17 : 20;
            float editY = wide ? 58 : portrait ? 6 : 41;
            float step = wide ? 53 : 46;
            float numberW = wide ? 270 : inner, labelW = portrait ? 72 : 0;
            float buttonsW = wide ? 328 : inner;
            float quickX = wide ? edge + numberW + 36 : edge;
            float quickW = wide ? inner - numberW - buttonsW - 72 : inner;
            float finalH = compact ? 51 : portrait ? 46 : 61;
            float finalY = h - finalH - (compact ? 10 : portrait ? 6 : 19);
            float finalX = w - edge - buttonsW;
            float cancelW = buttonsW * (compact ? .33f : .29f);
            float costX = compact ? edge + 68 : finalX;
            string verb = view.Price == 0 ? "下注金额" : "加注到";
            turnWarning = Left(bar, verb, edge, portrait ? editY : 4, portrait ? labelW - 3 : compact ? 69 : 110,
                portrait ? step : 35, portrait ? 15 : fs, White, true);
            if (WarnAutoAway) PaintTurnWarning();
            if (wide) Right(bar, "本轮已投 " + view.Seats[0].Round, edge + 108, 6, numberW - 108, 35, 16, Muted);
            var cost = portrait ? null : Text(bar, "", costX, compact ? 4 : 6, compact ? inner - 68 : buttonsW,
                35, compact ? 15 : fs - 1, Gold, compact ? TextAnchor.MiddleRight : TextAnchor.MiddleCenter, true);
            var number = Tap(bar, "input", "", edge + labelW + step + 5, editY,
                numberW - labelW - 2 * step - 10, step, fs + 4, () => Open(Window.Keypad));
            number.tooltip = "输入本轮总额，回车应用金额";
            Tap(bar, "cancel-raise", "取消", finalX, finalY, cancelW, finalH, fs,
                () => { showRaise = false; dirty = true; });
            var confirm = Tap(bar, "confirm-raise", "", finalX + cancelW + 8, finalY, buttonsW - cancelW - 8, finalH,
                fs, () => {
                    if (ShowRaise && View == view && modal == Window.None)
                        Submit(Decision.Aggressive(view, target));
                }, "primary");

            float railY = compact ? 94 : portrait ? 54 : 7;
            float capW = compact ? 48 : portrait ? 86 : 96;
            float railInset = capW + (wide ? 10 : 4);
            var slider = At(bar, new SliderInt(view.MinTo, view.MaxTo) { name = "amount" },
                quickX + railInset, railY, quickW - railInset * 2, 44);
            var track = slider.Q(className:"unity-base-slider__tracker");
            var progress = track == null ? null : Box(track, 0, 0, 0, 6, Gold, 3);
            var presets = view.RaiseChoices();
            var buttons = new Button[PresetNames.Length];

            void Change(int desired, RaisePreset source)
            {
                if (View != view) return;
                selectedPreset = source;
                target = view.ClampTo(desired);
                number.text = target.ToString();
                number.style.fontSize = Mathf.Min(fs+4,(numberW-labelW-2*step-18)/(.64f*number.text.Length));
                slider.SetValueWithoutNotify(target);
                if (progress != null) progress.style.width = Length.Percent(100f * (target - view.MinTo) /
                    Mathf.Max(1, view.MaxTo - view.MinTo));
                string verbText = target == view.MaxTo ? "全下" : "确认" + view.RaiseVerb;
                string payment = "支付 " + view.PayTo(target);
                if (cost != null)
                {
                    cost.text = compact ? payment : "本次" + payment;
                    if (compact) cost.style.fontSize = Mathf.Min(15,(inner-68)/(cost.text.Length*.65f+1));
                }
                confirm.text = portrait ? verbText + " · " + payment : verbText;
                if (portrait) confirm.style.fontSize = confirm.text.Length > 13 ? 14 : 16;
                for (int i = 1; i < buttons.Length; ++i)
                    buttons[i]?.EnableInClassList("raise-selected", i == (int)source);
            }

            slider.RegisterValueChangedCallback(e => Change(e.newValue, RaisePreset.None));
            Tap(bar, "less", "−", edge + labelW, editY, step, step, fs + 7, () => Change(target - 1, RaisePreset.None));
            Tap(bar, "more", "+", edge + numberW - step, editY, step, step, fs + 6, () => Change(target + 1, RaisePreset.None));
            foreach (var key in new[] { RaisePreset.Minimum, RaisePreset.AllIn })
            {
                bool min = key == RaisePreset.Minimum;
                int i = (int)key, amount = min ? view.MinTo : view.MaxTo;
                float x = min ? quickX : quickX + quickW - capW;
                string label = PresetNames[i] + (compact ? "\n" : " ") + amount;
                float size = Mathf.Min(compact ? 13 : portrait ? 14 : 15, (capW-5) /
                    (amount.ToString().Length*.62f+(compact ? 0 : 2.4f)));
                var cap = Tap(bar, PresetIds[i], label, x, railY, capW, 44, size,
                    () => Change(amount, key), min ? "raise-min" : "raise-max");
                buttons[i] = cap;
            }

            // On a short landscape display the same lane can fit two rows of
            // percentages. The two preflop buttons share the row above Confirm.
            int cols = compact ? 2 : Mathf.Max(1, presets.Length);
            float gap = portrait ? 5 : 7;
            float quickY = wide ? editY : portrait ? 100 : 145;
            float quickH = wide ? step : portrait ? 46 : Mathf.Min(53, (finalY - quickY - 14) / 2);
            float presetW = (quickW - gap * (cols - 1)) / cols;
            if (compact && presets.Length == 2) quickY += (quickH + gap) * .5f;
            for (int k = 0; k < presets.Length; k++)
            {
                RaisePreset key = presets[k];
                int i = (int)key;
                var state = view.RaisePresetTotal(key, out int amount);
                bool valid = state == PresetState.Ready;
                string value = valid ? amount + (amount == view.MaxTo ? " 全下" : "") :
                    state == PresetState.TooSmall ? "低于最小" : "超上限";
                float x = quickX + k % cols * (presetW + gap), y = quickY + k / cols * (quickH + gap);
                // An unpaired last slot on short landscape owns the whole row.
                float width = compact && k == presets.Length - 1 && k % 2 == 0 ? quickW : presetW;
                var button = Tap(bar, PresetIds[i], PresetNames[i], x, y, width, quickH,
                    wide ? 17 : 14, () => { if (valid) Change(amount, key); }, "raise-choice");
                buttons[i] = button;
                button.style.paddingBottom = wide ? 22 : 18;
                if (wide)
                {
                    button.style.paddingLeft = 10;
                    string shortcut = (view.BlindPresets ? "23" : "QWER")[k].ToString();
                    Left(button, shortcut, 6, 1, 16, 18, 11, Muted).style.color = StyleKeyword.Null;
                }
                float amountFont = Mathf.Min(wide ? 16 : 13, (width - 5) / Mathf.Max(1f, value.Length * .62f + (amount == view.MaxTo ? 1 : 0)));
                var caption = Text(button, value, 0, quickH * .48f, width - 2, quickH * .45f, amountFont, Gold);
                if (!valid || amount != view.MaxTo) caption.style.color = StyleKeyword.Null;
                button.tooltip = PresetNames[i] + " · " + value + (valid ? " · 支付 " + view.PayTo(amount) : "");
                button.SetEnabled(valid);
            }
            Change(target, selectedPreset);
        }

        // Watching is a public view. There is no implicit local seat, balance or bet action.
        void WatchBar(VisualElement bar, TableView view, float w, float h)
        {
            bool small = compact || portrait;
            bool end = TableOver || (OnlineTable && room.BetweenHands);
            // A submitted buy-in is still public until the server actually assigns a seat.
            bool queued = OnlineTable && (room.Applying || room.Reserved || (!QuickRoom && applyingSeat));
            string title = TableOver ? "本桌结束" : queued ? "等待下一把" : "仅观战";
            string info = view.Settled ? view.Event : view.Actor >= 0 ?
                view.PlayerName(view.Actor) + " 正在行动" : view.Stage;
            if (room?.AllAway == true) info = "全员暂离，等待回来";
            if (queued) info = QuickRoom ? (compact ? "已留座\n首次发牌时计入筹码" : "已留座，首次发牌时计入筹码") :
                room.Reserved ? "房主已同意，下一把自动入座" : "已申请入座，等待房主同意";
            if (QuickRoom && applyingSeat && !queued) info = "正在确认入座";
            if (retrying) info = "正在恢复观战";
            else if (ShowExpiredNotice) info = AwayNotice;
            float textW = small ? w - 16 : w * .48f;
            float tx = small ? 8 : 38;
            var align = small ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft;
            Text(bar, title, tx, compact ? 14 : 9, textW, 39, compact ? 18 : 23,
                queued || TableOver ? Gold : Mint, align, true).name = "observing";
            var detail = Text(bar, info, tx, compact ? 53 : 48, textW, 47, compact ? 14 : 17, White, align);
            detail.style.whiteSpace = WhiteSpace.Normal;
            if (DealLocked && !OnlineTable)
            {
                dealLabel = Text(bar, "", 0, small ? h - 66 : (h - 40) / 2, w, 40, 16, Muted);
                dealLabel.name = "next-deal";
                return;
            }
            bool apply = OnlineTable && (room.CanApply || QuickRoom) && !queued && !retrying;
            float bw = compact ? w - 24 : portrait ? (w - 38) / 2 : 175;
            float by = compact || portrait ? h - 73 : (h - 55) / 2;
            float x = compact ? 12 : portrait ? 14 : w - 2 * bw - 52;
            if (OnlineTable)
            {
                float right = compact ? x : portrait ? w - bw - 14 : w - bw - 42;
                Tap(bar, "watch-exit", QuickRoom ? "退出房间" : "退出观战", portrait && !apply ? (w - bw) / 2 : right, by,
                    bw, 54, 17, ExitOnline);
                if (apply) Tap(bar, "watch-apply", room.CanApply ? "入座" : !string.IsNullOrEmpty(room.EntryBlock) ? "暂停入座" : "已满座", x, compact ? by - 62 : by, bw, 54, 18, RequestSeat, "primary")
                    .SetEnabled(room.CanApply && !applyingSeat);
                return;
            }
            Tap(bar, "watch-exit", "退出观战", x, compact ? by - 62 : by, bw, 54, 17,
                () => { if (end) ToMenu(); else Open(Window.Leave); });
            Tap(bar, "watch-extra", "再开一桌", compact ? x : x + bw + 10,
                by, bw, 54, 17, () => { ToMenu(); StartPractice(); }, "accent");
        }

        // The last hand stays on the table. Restarting is always a deliberate new buy-in.
        void FinishedBar(VisualElement bar, TableView view, float w, float h)
        {
            bool won = view.Seats[0].Chips > 0;
            string title = won ? "你赢下了整桌" : "你的筹码已用完";
            string detail = "本桌 " + session.Record.Number + " 手  ·  剩余筹码 " + view.Seats[0].Chips.ToString("N0");
            float bw = compact ? w - 28 : portrait ? (w - 42) / 2 : 212;
            float x = compact || portrait ? 14 : w - bw * 2 - 54;
            float y = compact ? h - 150 : portrait ? h - 79 : (h - 64) / 2;
            float bh = compact ? 57 : portrait ? 60 : 64;
            if (compact || portrait)
            {
                Text(bar, title, 4, compact ? 25 : 14, w - 8, 41, compact ? 19 : 22, won ? Gold : White, TextAnchor.MiddleCenter, true);
                Text(bar, detail, 4, compact ? 72 : 59, w - 8, 36, compact ? 13 : 16, Muted);
            }
            else
            {
                Left(bar, title, 42, 16, w / 2, 45, 24, won ? Gold : White, true);
                Left(bar, detail, 42, 63, w / 2, 34, 18, Muted);
            }
            float fs = compact || portrait ? 17 : 21;
            Tap(bar, "history", "历史牌局", x, y, bw, bh, fs, OpenHistory);
            Tap(bar, "new-table", "再开一桌", compact ? x : x + bw + 14, compact ? y + bh + 11 : y,
                bw, bh, fs, StartPractice, "primary");
        }

        // The countdown only appears once all routes, including refunds, have landed.
        void EndBar(VisualElement bar, TableView view, float w, float h)
        {
            if (Revealing)
            {
                Text(bar, "摊牌", 0, 0, w, h, compact ? 17 : 22, White, TextAnchor.MiddleCenter, true);
                return;
            }
            int net = view.Seats[0].Net;
            var pot = view.Pots[0];
            string result = pot.Winners.Length == 1 ? (pot.Winners[0] == 0 ? "你" : view.PlayerName(pot.Winners[0]) + " ") + "赢得" : pot.Winners.Length + " 人平分";
            result += (view.Pots.Length > 1 ? "主池 " : "底池 ") + pot.Amount.ToString("N0");
            string hand = view.Showdown ? view.MadeHand(pot.Winners[0]) : "其余玩家弃牌";
            string subtitle = view.ShowdownReason();
            if (view.Pots.Length > 1) subtitle = "另有 " + (view.Pots.Length - 1) + " 个边池";
            if (winners != null && winners.Alternating)
            {
                // The footer describes the same five physical cards as the highlighted seat.
                int seat = winners.CurrentSeat;
                result = (seat == 0 ? "你" : view.PlayerName(seat) + " ") + "获派 " + view.Seats[seat].Award.ToString("N0");
                hand = view.MadeHand(seat);
                bool main = System.Array.IndexOf(pot.Winners, seat) >= 0;
                subtitle = !main ? "边池赢家" : pot.Winners.Length > 1 ? "平分主池" : "主池赢家";
            }
            string balance = "本手 " + Delta(net);
            if (CanShowPocket)
            {
                ShowEndBar(bar, w, h, result, hand + (subtitle.Length == 0 ? "" : "  ·  " + subtitle),
                    balance, DeltaColor(net));
                return;
            }
            if (compact)
            {
                var heading = Text(bar, result, 8, h * .15f, w - 16, 54, 17, Gold, TextAnchor.MiddleCenter, true);
                heading.style.whiteSpace = WhiteSpace.Normal;
                Text(bar, hand, 0, h * .36f, w, 32, 16, White);
                Text(bar, subtitle, 0, h * .48f, w, 34, 14, Muted);
                Text(bar, balance, 0, h * .65f, w, 42, 19, DeltaColor(net), TextAnchor.MiddleCenter, true);
            }
            else if (portrait)
            {
                Text(bar, result, 0, 9, w, 39, Mathf.Min(21, (w - 4) / result.Length), Gold, TextAnchor.MiddleCenter, true);
                var rank = Text(bar, hand + (subtitle.Length == 0 ? "" : "  ·  " + subtitle), 6, 45, w - 12, 43, 15, White);
                rank.style.whiteSpace = WhiteSpace.Normal;
                Text(bar, balance, 0, 88, w, 43, 21, DeltaColor(net), TextAnchor.MiddleCenter, true);
            }
            else
            {
                Left(bar, result, 42, 14, w * .6f, 49, 25, Gold, true);
                Left(bar, hand + (subtitle.Length == 0 ? "" : "  ·  " + subtitle), 42, 64, w * .6f, 35, 19, White);
                Right(bar, balance, w * .57f, 0, w * .43f - 42, h, 26, DeltaColor(net), true);
            }
            if (OnlineTable && payout.AwaitingServer)
                Text(bar, AfterPayout(true), compact || portrait ? 0 : w / 2 - 112,
                    compact || portrait ? h - 52 : (h - 40) / 2, compact || portrait ? w : 224, 40, 15, Muted);
            if (DealLocked)
            {
                float width = portrait || compact ? w : 238;
                float y = compact ? h - 55 : portrait ? h - 56 : (h - 40) / 2;
                dealLabel = Text(bar, "", (w - width) / 2, y, width, 40,
                    compact ? 15 : portrait ? 17 : 19, Muted, TextAnchor.MiddleCenter, true);
                dealLabel.name = "next-deal";
            }
        }

        void ReplayBar(VisualElement bar, TableView view, float w, float h)
        {
            string detail = view.YourTurn ? "你的决策  ·  " + (view.CallCost > 0 ? "需跟 " + view.CallCost : "可以过牌") : view.Event;
            string price = view.RiverPrice();
            if (price.Length > 0)
                detail = view.CallCost + " ÷ " + (view.Pot + view.CallCost) + "  ·  " + price;
            if (Dealing) detail = Opening ? "发底牌" : view.Stage;
            else if (Collecting != null) detail = "筹码归池";
            string title = (frame + 1) + " / " + replay.Frames.Count + "   " + detail;
            int marks = replay.Marks.Count;
            if (compact || portrait)
            {
                var label = Text(bar, title, 9, 7, w - 18, compact ? 65 : 57, compact ? 14 : 16, White);
                label.style.whiteSpace = WhiteSpace.Normal;
            }
            else
            {
                Left(bar, "第 " + (frame + 1) + " / " + replay.Frames.Count + " 步", 40, 17, 318, 35, 18, Muted);
                Left(bar, detail, 40, 53, w * .42f, 45, 21, White, true);
            }
            float bw = compact ? w - 24 : portrait ? (w - 40) / 4 : 135;
            float x = compact ? 12 : portrait ? 11 : w - 4 * bw - 76;
            float y = compact ? h - 240 : portrait ? h - 78 : 30;
            string[] titles = { "上一步", view.Settled ? "结算详情" : "下一步", "标记点", "退出复盘" };
            for (int i = 0; i < titles.Length; i++)
            {
                int option = i;
                var b = Tap(bar, "step-" + i, titles[i], x, y, bw, compact ? 49 : 59,
                    compact || portrait ? 15 : 18, () => {
                        if (option == 3) EndReplay();
                        else if (option == 1 && view.Settled) Open(Window.ReviewDetails);
                        else Jump(option == 0 ? frame - 1 : option == 1 ? frame + 1 : replay.NextMark(frame));
                    }, i == 1 ? "primary" : "");
                b.SetEnabled(i == 0 ? frame > 0 : i == 1 ? Motion == null && Collecting == null && !Revealing : i != 2 || marks > 0);
                if (portrait && bw < 69) b.style.fontSize = 13;
                if (compact) y += 58; else x += bw + (portrait ? 6 : 12);
            }
        }
    }
}
