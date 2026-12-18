using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // Modal panels share an input shield and the same safe-area bounds as the table.
        VisualElement panel;
        float pw, ph;
        float Pad => portrait || compact ? 17 : 28;
        float TitleH => compact ? 52 : portrait ? 64 : 78;
        float Font => portrait || compact ? 16 : 19;

        void Overlay()
        {
            var shield = Box(canvas, 0, 0, W, H, new Color(.014f, .065f, .057f, .79f));
            shield.pickingMode = PickingMode.Position;
            shield.name = "modal";
            switch (modal)
            {
                case Window.Pause: PausePanel(); break;
                case Window.Leave: LeavePanel(); break;
                case Window.ReviewDetails: ResultsPanel(); break;
                case Window.Audio: AudioPanel(); break;
                case Window.Actions: ActionsPanel(); break;
                case Window.Ranks: RulesPanel(); break;
                case Window.History: HistoryPanel(); break;
                case Window.Keypad: NumberPad(); break;
                case Window.Invite: InvitePanel(); break;
                case Window.RoomPin: JoinPinPanel(); break;
                case Window.RoomLeave:
                    bool folding = OnlineTable && !View.Settled && !View.Seats[0].Folded;
                    Confirm(quitAfterLeave ? "离开房间并退出游戏" : "离开房间", retrying ? "正在重连。离开后将按掉线规则处理。" : folding ?
                        "离开会立即弃牌，放弃本手争池资格。\n已投入的筹码留在底池。" : "确定离开当前房间？",
                        folding && !retrying ? "弃牌并离开" : "确认离开", LeaveRoom, Close, true);
                    break;
                case Window.Credits: CreditsPanel(); break;
                case Window.Erase:
                    Confirm("清空牌谱", "清除本机保存的所有练习记录和标记？\n清除后无法恢复。", "清空记录", () => {
                        bool ok = storage.Clear();
                        historyPage = 0;
                        Open(Window.History);
                        Notify(ok ? "牌谱已清空" : "清空失败，请检查存储空间");
                    }, () => Open(Window.History), true);
                    break;
                case Window.AllIn:
                    int chips = View.Seats[0].Chips;
                    Confirm("确认全下", "本次将投入剩余的 " + chips.ToString("N0") + " 筹码。\n全下后，本手不能再行动。",
                        "确认全下", () => Submit(pending, true), Close);
                    break;
            }
        }

        void Dialog(float width, float height, string title, Action onClose)
        {
            pw = Mathf.Min(W - 24, width);
            ph = Mathf.Min(H - 22, height);
            panel = Box(canvas, (W - pw) / 2, (H - ph) / 2, pw, ph, Panel, 19);
            panel.name = "dialog";
            panel.pickingMode = PickingMode.Position;
            Border(panel, Line);
            Left(panel, title, Pad, 0, pw - Pad - 60, TitleH, Font + 5, White, true);
            float closeSize = compact ? 48 : 50;
            Symbol(panel, "dialog-close", "close", pw - closeSize - 7, (TitleH - closeSize) / 2, closeSize, onClose);
            Box(panel, Pad, TitleH, pw - 2 * Pad, 1, Line);
        }

        ScrollView Scroll(float y, float height, float width, out VisualElement list)
        {
            var scroll = At(panel, new ScrollView(ScrollViewMode.Vertical), Pad, y, width, height);
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            scroll.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;
            // Keep the scroll rail independent of the horizontal bet slider.
            var rail = scroll.verticalScroller;
            rail.AddToClassList("practice-scroll");
            rail.lowButton.style.display = rail.highButton.style.display = DisplayStyle.None;
            rail.style.width = rail.slider.style.width = 10;
            rail.style.minWidth = rail.slider.style.minWidth = 10;
            rail.style.marginLeft = rail.slider.style.marginLeft = 0f;
            rail.style.marginRight = rail.slider.style.marginRight = 0f;
            rail.slider.style.backgroundImage = StyleKeyword.None;
            scroll.contentContainer.style.width = width - 18;
            list = scroll.contentContainer;
            return scroll;
        }

        void Confirm(string title, string message, string yes, Action confirm, Action cancel, bool destructive = false)
        {
            Dialog(500, compact ? 258 : 309, title, cancel);
            float bw = (pw - Pad * 2 - 12) / 2;
            var t = Text(panel, message, Pad, TitleH, pw - 2 * Pad, ph - TitleH - 92, Font, White);
            t.style.whiteSpace = WhiteSpace.Normal;
            Tap(panel, "cancel", "取消", Pad, ph - 80, bw, 55, Font, cancel);
            Tap(panel, "confirm", yes, Pad + bw + 12, ph - 80, bw, 55, Font, confirm, destructive ? "danger" : "primary");
        }

        void LeavePanel()
        {
            bool ended = View.Settled;
            Confirm("结束练习", ended ? "本手已保存，返回开桌页？" : "当前手牌尚未结算，离开后将放弃这手牌。\n已结算的牌谱会保留。",
                "返回开桌", ToMenu, Close, true);
        }

        void PausePanel()
        {
            Dialog(compact ? 640 : 524, compact ? 325 : 501, "已暂停", Close);
            float width = pw - 2 * Pad;
            float step = compact ? 57 : 61;
            float start = TitleH + 10;
            float column = compact ? (width - 12) / 2 : width;
            float x = compact ? Pad + column + 12 : Pad;
            float y = compact ? start : start + step * 2;
            PaceRow(panel, Pad, start, column, step - 6, Font);
            SwitchRow(panel, "hints", "练习提示", Options.Hints, Pad, start + step, column, step - 6, Font, ToggleHints);
            if (compact) Left(panel, "筹码用完即出局", Pad, start + 2 * step, column, step - 6, 14, Muted);
            Tap(panel, "history", "历史牌局  ·  复盘", x, y, column, step - 7, Font, OpenHistory, "accent");
            Tap(panel, "audio-settings", "语音与音效" + (Options.Sound ? "" : "  ·  已静音"),
                x, y + step, column, step - 7, Font, () => Open(Window.Audio));
            Tap(panel, "rules", "玩法与牌型", x, y + step * 2, column, step - 7, Font, () => Open(Window.Ranks), "bare");
            float bw = (width - 12) / 2;
            float h = compact ? 50 : 59;
            float bottom = ph - h - (compact ? 14 : 24);
            Tap(panel, "leave", "结束练习", Pad, bottom, bw, h, Font, () => Open(Window.Leave));
            Tap(panel, "resume", "继续练习", Pad + bw + 12, bottom, bw, h, Font, Close, "primary");
        }

        void AudioPanel()
        {
            Dialog(510, compact ? 332 : 429, "语音与音效", () => Open(Window.Pause));
            float w = pw - 2 * Pad;
            float y = TitleH + 6, step = compact ? 57 : 70;
            SwitchRow(panel, "sound", "游戏声音", Options.Sound, Pad, y, w, step - 6, Font, ToggleSound);
            LevelRow(true, y + step, w, step - 7);
            LevelRow(false, y + step * 2, w, step - 7);
            float bw = (w - 10) / 2, bh = compact ? 49 : 54;
            float bottom = ph - bh - (compact ? 15 : 23);
            Tap(panel, "sample-call", "试听跟注", Pad, bottom, bw, bh, Font, () => audioCues.Preview(false),
                "accent").SetEnabled(Options.Sound);
            Tap(panel, "sample-shove", "试听 All in", Pad + bw + 10, bottom, bw, bh, Font,
                () => audioCues.Preview(true), "accent").SetEnabled(Options.Sound);
        }

        void LevelRow(bool speech, float y, float w, float h)
        {
            string id = speech ? "speech" : "fx";
            int level = speech ? Options.VoiceLevel : Options.EffectLevel;
            Left(panel, speech ? "行动语音" : "牌桌音效", Pad, y, w - 186, h, Font, White);
            Right(panel, level == 0 ? "关闭" : level + "%", pw - Pad - 130, y, 75, h, Font, Mint);
            for (int i = 0; i < 2; i++)
            {
                bool up = i == 1;
                int next = Mathf.Clamp(level + (up ? 10 : -10), 0, 100);
                Tap(panel, id + (up ? "-up" : "-down"), up ? "+" : "−", pw - Pad - (up ? 48 : 167),
                    y + (h - 48) / 2, 48, 48, Font + 6, () => {
                        SetOptions(() => {
                            if (speech) Options.VoiceLevel = next;
                            else Options.EffectLevel = next;
                        });
                        audioCues.Stop();
                    }).SetEnabled(level != next && Options.Sound);
            }
        }

        void NumberPad()
        {
            Dialog(420, compact ? 355 : 523, "输入总额", Close);
            var view = View;
            float width = pw - 2 * Pad;
            float entryH = compact ? 46 : 72;
            float start = TitleH + entryH;
            float bh = (ph - start - (compact ? 9 : 19)) / 5 - 5;
            float bw = (width - 12) / 3;
            Left(panel, view.MinTo + " ～ " + view.MaxTo, Pad, TitleH, width * .60f, entryH, Font, Muted);
            Right(panel, digits.Length == 0 ? target.ToString() : digits, Pad + width * .53f, TitleH, width * .47f, entryH,
                Font + 7, digits.Length == 0 ? Muted : Gold, true);
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "清空", "0", "退格" };
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                Tap(panel, "key-" + i, key, Pad + (i % 3) * (bw + 6), start + (i / 3) * (bh + 5), bw, bh,
                    key.Length == 1 ? Font + 3 : Font, () => {
                        if (key == "清空") digits = "";
                        else if (key == "退格") digits = digits.Length == 0 ? "" : digits.Substring(0, digits.Length - 1);
                        else if (digits.Length < 7) digits = digits == "0" ? key : digits + key;
                        dirty = true;
                    });
            }
            int input = digits.Length == 0 ? target : int.Parse(digits);
            bool legal = view.ClampTo(input) == input;
            Tap(panel, "enter-amount", legal ? "使用金额" : "金额超出范围", Pad, start + (bh + 5) * 4, width, bh,
                Font, () => { target = input; Close(); }, "primary").SetEnabled(legal);
        }

        void RulesPanel()
        {
            Dialog(655, 666, "玩法与牌型", () => Open(session != null ? Window.Pause : Window.None));
            float width = pw - 2 * Pad - 18;
            Scroll(TitleH + 8, ph - TitleH - 69, width + 18, out var list);
            float y = 0;
            string[] guide = {
                "盲注 5 / 10，每人两张底牌。D 是庄家，庄家左侧依次是小盲和大盲。",
                "每手结算后按余额继续，筹码用完即出局。剩两人时庄家下小盲。你出局或赢下整桌后，可以手动再开一桌。",
                "联机默认开启防窥，鼠标悬停或手指长按自己的圆形座位、牌背即可看牌，移开或松手后收起。可在牌桌顶部切换防窥。",
                "弃牌后底牌用灰蓝色显示。防窥开启时悬停或长按自己的座位查看，单机或关闭防窥时点击座位查看，再点收起。",
                "派彩后保留桌面 5 秒，期间不能操作。轮到你行动时只记录用时，没有时限。",
                "翻牌前由大盲左侧先行动。翻牌、转牌、河牌分别发 3、1、1 张公共牌，从庄家左侧开始行动。",
                "无人下注可过牌，有差额可跟注或弃牌。加注到指本轮累计金额。全下后只争夺有资格的底池。",
                "全下后如果无人能继续下注，先归池，再亮出仍在争池者的底牌，最后依次发完公共牌。弃牌者不亮牌。",
                "点 2×、3× 或按数字键 2、3，按本轮最高下注额的相应倍数预填总额。无人下注时以大盲为基准。确认后才出手。",
                "摊牌后金边标出赢家的最佳五张。每个亮牌座位旁都显示牌型及本手净额，绿色为赢，红色为亏，白色为持平。",
                "从底牌与公共牌中任选最强五张。牌型相同再比点数，花色不分高低。完全相同则平分。",
                "河牌只剩一名对手且能跟足时，持平所需的平均底池份额等于跟注额除以跟注后的底池。这个比例不预测胜率。"
            };
            foreach (string paragraph in guide)
            {
                float height = (Mathf.Ceil(paragraph.Length * Font / width) + .28f) * Font * 1.5f;
                var t = Left(list, paragraph, 0, y, width, height, Font - 1, White);
                t.style.whiteSpace = WhiteSpace.Normal;
                y += height + 5;
            }
            Left(list, "牌型从强到弱", 0, y, width, 49, Font, Gold, true);
            y += 48;
            string[] names = { "同花顺", "四条", "葫芦", "同花", "顺子", "三条", "两对", "一对", "高牌" };
            string[] examples = { "A♠ K♠ Q♠ J♠ 10♠", "9♠ 9♥ 9♣ 9♦ 3♠", "K♠ K♥ K♦ 8♣ 8♥",
                "A♦ J♦ 8♦ 6♦ 2♦", "5♣ 4♥ 3♦ 2♣ A♠", "8♠ 8♥ 8♦ Q♥ 4♣", "Q♠ Q♦ 6♠ 6♣ 9♦",
                "Q♠ Q♥ A♠ 9♥ 8♣", "A♠ K♦ 7♥ 4♣ 2♠" };
            for (int i = 0; i < names.Length; i++)
            {
                Box(list, 0, y, width, 1, Line);
                Left(list, (i + 1) + "  " + names[i], 0, y, width * .39f, 46, Font, White);
                Right(list, SuitExample(examples[i]), width * .29f, y, width * .71f, 46, Font, Mint).enableRichText = true;
                y += 46;
            }
            list.style.height = y + 8;
            Tap(panel, "credits", "字体许可", pw / 2 - 77, ph - 55, 154, 49, Font - 2, () => Open(Window.Credits), "bare");
        }

        void CreditsPanel()
        {
            Dialog(710, 670, "字体许可", () => Open(Window.Ranks));
            float width = pw - 2 * Pad - 18;
            Scroll(TitleH + 8, ph - TitleH - 27, width + 18, out var list);
            var license = Resources.Load<TextAsset>("FontLicense");
            var text = new Label(license.text);
            list.Add(text);
            text.style.whiteSpace = WhiteSpace.Normal;
            text.style.width = width;
            text.style.unityTextAlign = TextAnchor.UpperLeft;
            text.style.color = White;
            text.style.fontSize = 15;
        }
    }
}
