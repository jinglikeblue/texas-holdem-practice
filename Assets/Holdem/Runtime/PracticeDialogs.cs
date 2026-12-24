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
            // The panel and shield are siblings. Only a completed tap on the dimmed area
            // closes a reference panel, so touches inside it cannot reach the table.
            if (modal == Window.Scores || modal == Window.HandRanks || modal == Window.Ranks ||
                modal == Window.ReleaseNotes || modal == Window.Members || modal == Window.Applications || modal == Window.Settings ||
                modal == Window.Actions || modal == Window.Keypad || modal == Window.Leaders)
                shield.RegisterCallback<ClickEvent>(evt =>
                {
                    if (evt.button != 0 || evt.target != shield) return;
                    evt.StopPropagation();
                    if (modal == Window.Ranks) CloseRules();
                    else Close();
                });
            switch (modal)
            {
                case Window.ReleaseNotes: ReleaseNotesPanel(); break;
                case Window.Settings: TableSettings(); break;
                case Window.Members: MemberPanel(); break;
                case Window.Applications: ApplicationsPanel(); break;
                case Window.KickMember:
                case Window.ForceAway: ConfirmManagement(); break;
                case Window.Pause: PausePanel(); break;
                case Window.Leave: LeavePanel(); break;
                case Window.ReviewDetails: ResultsPanel(); break;
                case Window.Audio: AudioPanel(); break;
                case Window.Actions: ActionsPanel(); break;
                case Window.Ranks: RulesPanel(); break;
                case Window.HandRanks: HandRanksPanel(); break;
                case Window.Tutorial: TutorialPanel(); break;
                case Window.Trips: TripsPanel(); break;
                case Window.Nickname: NameDialog(); break;
                case Window.Leaders: LeaderPanel(); break;
                case Window.History: HistoryPanel(); break;
                case Window.Keypad: NumberPad(); break;
                case Window.Invite: InvitePanel(); break;
                case Window.WebShare: WebSharePanel(); break;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                case Window.LocalServices: LocalPanel(); break;
                case Window.LocalConfirm: LocalConfirmation(); break;
                case Window.QuickManage: TableManagerPanel(); break;
                case Window.QuickEdit: TableEditPanel(); break;
                case Window.QuickClose: TableClosePanel(); break;
                case Window.QuickReport: ScorePanel(); break;
#endif
                case Window.Scores: ScorePanel(); break;
                case Window.Announcement: AnnouncementPanel(); break;
                case Window.QuickBuy: BuyPanel(); break;
                case Window.QuickFilter: QuickFilter(); break;
                case Window.FriendCreate: FriendCreatePanel(); break;
                case Window.RoomPin: FriendJoinPanel(); break;
                case Window.FriendList: FriendListPanel(); break;
                case Window.RoomLeave:
                    if (QuickRoom && !retrying) { QuickLeavePanel(); break; }
                    bool folding = OnlineTable && !Watching && !View.Settled && !View.Seats[0].Folded;
                    string watchNote = room?.Reserved == true ? "退出后将释放为你保留的座位。" :
                        room?.Applying == true || applyingSeat ? "退出后将撤回本次入座申请。" : "确定结束观战并离开房间？";
                    Confirm(room?.Watching == true ? "退出观战" : "离开房间", room?.Watching == true ? watchNote : retrying ? "正在重连。离开后将按掉线规则处理。" : folding ?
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
                    Confirm("确认全下", "本次支付 " + chips.ToString("N0") + "，支付后剩余 0。\n全下后，本手不能再行动。",
                        "确认全下", () => Submit(pending, true), Close);
                    break;
            }
        }

        void Dialog(float width, float height, string title, Action onClose, float titleInset = 0)
        {
            pw = Mathf.Min(W - 24, width);
            ph = Mathf.Min(H - 22, height);
            panel = Box(canvas, (W - pw) / 2, (H - ph) / 2, pw, ph, Panel, 19);
            panel.name = "dialog";
            panel.pickingMode = PickingMode.Position;
            Border(panel, Line);
            var heading = Left(panel, title, Pad + titleInset, 0, pw - Pad - 60 - titleInset, TitleH, Font + 5, White, true);
            if (title.Length > 11) FitNickname(heading, title, pw - Pad - 60 - titleInset, Font + 5, true, inspect:true);
            float closeSize = compact ? 48 : 50;
            Symbol(panel, "dialog-close", "close", pw - closeSize - 7, (TitleH - closeSize) / 2, closeSize, onClose);
            Box(panel, Pad, TitleH, pw - 2 * Pad, 1, Line);
        }

        ScrollView Scroll(float y, float height, float width, out VisualElement list, VisualElement parent = null)
        {
            var scroll = At(parent ?? panel, new ScrollView(ScrollViewMode.Vertical), parent == null ? Pad : 0, y, width, height);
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
            new ListDrag(scroll, !MotionOff);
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
            if (Watching) { Confirm("退出观战", "确定结束本桌观战并返回练习设置？", "退出观战", ToMenu, Close); return; }
            bool ended = View.Settled;
            Confirm("结束练习", ended ? "本手已保存，返回开桌页？" : "当前手牌尚未结算，离开后将放弃这手牌。\n已结算的牌谱会保留。",
                "返回开桌", ToMenu, Close, true);
        }

        void PausePanel()
        {
            Dialog(compact ? 640 : 524, compact ? 325 : 553, "已暂停", Close);
            float width = pw - 2 * Pad;
            float step = compact ? 57 : 61;
            float start = TitleH + 10;
            float column = compact ? (width - 12) / 2 : width;
            float x = compact ? Pad + column + 12 : Pad;
            float y = compact ? start : start + step * 2;
            PaceRow(panel, Pad, start, column, step - 6, Font);
            SwitchRow(panel, "hints", "练习提示", Options.Hints, Pad, start + step, column, step - 6, Font, ToggleHints);
            SwitchRow(panel, "motion-options", "动态提示", !MotionOff, Pad, start + (compact ? 2 : 5) * step,
                column, step - 7, Font, ToggleMotion);
            Tap(panel, "history", "历史牌局  ·  复盘", x, y, column, step - 7, Font, OpenHistory, "accent");
            Tap(panel, "audio-settings", "语音与音效" + (Options.Sound ? "" : "  ·  已静音"),
                x, y + step, column, step - 7, Font, () => Open(Window.Audio));
            Tap(panel, "rules", "玩法与牌型", x, y + step * 2, column, step - 7, Font, () => Open(Window.Ranks), "reference");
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
                        audioCues.ApplySettings();
                    }).SetEnabled(level != next && Options.Sound);
            }
        }

        int amountUsedFrame = -1;
        // Larger configurable blinds can exceed seven digits. Keep an
        // overflowing edit visible and invalid until corrected.
        int EditedTotal => string.IsNullOrEmpty(digits) ? target :
            int.TryParse(digits, out int amount) ? amount : -1;
        bool ValidAmount => View != null && View.CanRaise && View.ClampTo(EditedTotal) == EditedTotal;

        // The first digit replaces the prefilled amount. Backspace and clear
        // can return to that original value without touching the raise slider.
        void AmountKey(char key)
        {
            if (modal != Window.Keypad || !CanActNow || !ShowRaise || !View.CanRaise) return;
            if (key == '\r' || key == '\n')
            {
                if (!ValidAmount) return;
                target = EditedTotal;
                selectedPreset = RaisePreset.None;
                amountUsedFrame = Time.frameCount;
                Close();
                return;
            }
            if (key == '\u007f') digits = "";
            else if (key == '\b') digits = digits.Length == 0 ? "" : digits.Substring(0, digits.Length - 1);
            else if (key >= '0' && key <= '9' && digits.Length < 10)
                digits = digits == "0" ? key.ToString() : digits + key;
            else return;
            dirty = true;
        }

        void ReadAmountKeyboard()
        {
            if (!CanActNow || !ShowRaise || !View.CanRaise)
            {
                showRaise = false;
                Close();
                return;
            }
            if (!Application.isFocused) return;
            if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) ||
                Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) ||
                Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand)) return;

            // Keep fast keystrokes ordered within a frame. Some keyboard layouts
            // report only a key code for the numeric keypad and editing keys.
            bool changed = false;
            foreach (char key in Input.inputString)
            {
                if (key == '\r' || key == '\n') continue;
                if ((key >= '0' && key <= '9') || key == '\b' || key == '\u007f')
                {
                    AmountKey(key);
                    changed = true;
                }
            }
            if (!changed)
            {
                if (Input.GetKeyDown(KeyCode.Delete)) AmountKey('\u007f');
                else if (Input.GetKeyDown(KeyCode.Backspace)) AmountKey('\b');
                else for (int i = 0; i <= 9; i++)
                    if (Input.GetKeyDown(KeyCode.Keypad0 + i) || Input.GetKeyDown(KeyCode.Alpha0 + i))
                        AmountKey((char)('0' + i));
            }
            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter)) AmountKey('\r');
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
            string range = view.MinTo + " ～ " + view.MaxTo;
            string inputText = digits.Length == 0 ? target.ToString() : digits;
            Left(panel, range, Pad, TitleH, width * .55f, entryH,
                Mathf.Min(Font, width * .54f / (range.Length * .64f)), Muted);
            Right(panel, inputText, Pad + width * .56f, TitleH, width * .44f, entryH,
                Mathf.Min(Font + 7,width * .43f / (inputText.Length * .64f)),
                digits.Length == 0 ? Muted : ValidAmount ? Gold : Loss, true).name = "amount-digits";
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "清空", "0", "退格" };
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                char input = i == 9 ? '\u007f' : i == 11 ? '\b' : key[0];
                Tap(panel, "key-" + i, key, Pad + (i % 3) * (bw + 6), start + (i / 3) * (bh + 5), bw, bh,
                    key.Length == 1 ? Font + 3 : Font, () => AmountKey(input)).focusable = false;
            }
            var accept = Tap(panel, "enter-amount", ValidAmount ? "使用金额" : "金额超出范围",
                Pad, start + (bh + 5) * 4, width, bh, Font, () => AmountKey('\r'), "primary");
            accept.tooltip = "回车使用金额，不会直接下注";
            accept.SetEnabled(ValidAmount);
        }

        void CloseRules() => Open(session != null ? Window.Pause : Window.None);

        void RulesPanel()
        {
            Dialog(655, 666, "玩法与牌型", CloseRules);
            float width = pw - 2 * Pad - 18;
            Scroll(TitleH + 8, ph - TitleH - 69, width + 18, out var list);
            float y = 0;
            string[] guide = {
                "单机和好友房盲注 5 / 10，入座即玩按牌桌设置。每人两张底牌。D 是庄家，庄家左侧依次是小盲和大盲。",
                "每手结算后按余额继续，筹码用完即出局。剩两人时庄家下小盲。出局后可继续观战，观战不占座、不补充筹码。",
                "入座即玩可先观战，带入 40–100 个大盲入座。两人在线自动发牌，首次发牌才记账。持牌确认退出会弃牌，全下也会放弃争池。",
                "好友房由房主发牌。掉线保座 30 秒。局中打开邀请会直接观战，有空位时自动申请入座。",
                "满座后空出位置或出局后，可点「入座」。获批后继续观战，下一次在线发牌时入座并记带入。",
                "进入暂离时正在行动会立即弃牌。期间轮到你仍会自动弃牌，盲注照扣。单次行动超过 1 分钟，房主可强制暂离。",
                "手机默认关闭防窥，其他设备默认开启。单机和联机共用本机设置。开启后悬停或长按自己的头像、牌背看牌，移开或松手收起。可在牌桌右上角的设置中切换。",
                "弃牌后底牌用灰蓝色显示。防窥开启时悬停或长按自己的座位查看，关闭防窥时点击座位查看，再点收起。",
                "派彩后保留 5 秒。联机可点一次秀牌，全桌可见。暂离时盲注照扣，点中央提示回来。",
                "入座即玩默认限时 60 秒。超时暂离，单次暂离超过 5 分钟转观战。盈利榜只计入座即玩。",
                "点在线对手的头像或亮牌可发表情，派彩和结算时也可以。观战者只能接收。",
                "提前结束时，结算的 5 秒内可点未发公牌的牌背逐张预览。只有自己可见，结果和牌谱不变。",
                "点加注金额后可直接用键盘输入。回车只回填金额，确认加注后才出手。",
                "翻牌前由大盲左侧先行动。翻牌、转牌、河牌分别发 3、1、1 张公共牌，从庄家左侧开始行动。",
                "无人下注可过牌，有差额可跟注或弃牌。加注到指本轮累计金额。全下后只争夺有资格的底池。",
                "全下后如果无人能继续下注，先归池，再亮出仍在争池者的底牌，最后依次发完公共牌。弃牌者不亮牌。",
                "公共牌上方的总额含本轮下注。下方主池、边池分别显示已归池筹码，金边表示你可争，点选可查看争池玩家。",
                "翻牌前未加注时，按 2、3 选大盲倍数。按底池计算时，Q、W、E、R 对应当前快选顺序。低于最小的档位隐藏，允许时末尾补 3 倍底池。确认才出手。",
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
            // Use the table's illustrated reference here too, with the same ranking order.
            float rowH = portrait || compact ? 56 : 72;
            for (int i = 0; i < RankExamples.Length; i++)
            {
                RankRow(list, i, 0, y, width, rowH);
                y += rowH;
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
