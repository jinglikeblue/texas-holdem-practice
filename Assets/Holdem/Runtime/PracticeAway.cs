using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // These are projections of the service's two independent clocks. Only a
    // server state can fold a hand, change a visit, or release a seat.
    public sealed partial class PracticeGame
    {
        Label awayDetail, turnWarning;
        int awayLabelSecond = -1, expiredVisit;
        float expiredNoticeLeft;
        bool reachedDeadline, warningPainted, awayRetry;
        const string AwayNotice = "本次暂离超过 5 分钟，已自动离座";
        int ActionLimitMs => OnlineTable && QuickRoom && room.Table.SupportsAwayTimer ? room.Table.TurnLimitMs : 0;
        bool ActionExpired => ActionLimitMs > 0 && View.Actor >= 0 && CurrentTurnMs >= ActionLimitMs;
        bool WarnAutoAway => ActionLimitMs > 0 && CanActNow && ActionLimitMs - CurrentTurnMs <= 10000;
        bool ShowExpiredNotice => expiredNoticeLeft > 0 && QuickRoom && room.Watching && !room.Reserved &&
            room.YouVisit == expiredVisit && !retrying;
        static string QuickTimeNote(QuickTable table) => table.AwayLabel + " · 单次暂离超过 5 分钟转观战";

        void ClearAwayDisplay()
        {
            expiredVisit = 0;
            expiredNoticeLeft = 0;
            reachedDeadline = awayRetry = false;
        }

        void SyncAwayDisplay(RoomMember self)
        {
            if (!self.Away) awayRetry = false;
            if (room.Watching || self.Away)
            {
                if (modal == Window.Keypad || modal == Window.AllIn) modal = Window.None;
                digits = null;
                if (pickedVisit != 0) CloseReactionPicker();
            }
            if (!QuickRoom || !room.Watching || room.Reserved) expiredNoticeLeft = 0;
            else if (room.AwayExpired && expiredVisit != room.YouVisit)
            {
                expiredVisit = room.YouVisit;
                expiredNoticeLeft = 3;
            }
        }

        void UpdateAwayDisplay()
        {
            if (ShowExpiredNotice && Application.isFocused && modal == Window.None && !ExitOverlay)
            {
                expiredNoticeLeft -= Time.unscaledDeltaTime;
                if (expiredNoticeLeft <= 0) dirty = true;
            }
            bool expired = ActionExpired;
            if (expired != reachedDeadline)
            {
                reachedDeadline = expired;
                if (expired && View.YourTurn)
                {
                    showRaise = false;
                    if (modal == Window.Keypad || modal == Window.AllIn) modal = Window.None;
                }
                dirty = true;
            }
            // Do not rebuild the raise slider while a pointer is dragging it.
            if (turnWarning != null && !warningPainted && WarnAutoAway) PaintTurnWarning();
            if (awayDetail != null && AwayNow) RefreshAwayDetail();
        }

        void PaintTurnWarning()
        {
            warningPainted = true;
            turnWarning.text = ShowRaise ? "超时将\n进入暂离" : "超时将进入暂离";
            if (ShowRaise) turnWarning.style.fontSize = 13;
            turnWarning.style.color = Hex(0xFFB779);
            turnWarning.name = "turn-warning";
        }

        void RefreshAwayDetail()
        {
            // The per-visit clock also applies to manual away with no turn limit.
            int second = DecisionClock.RemainingSeconds(room.AwayRemainingMs - ElapsedSinceRoom);
            if (second == awayLabelSecond) return;
            awayLabelSecond = second;
            awayDetail.style.color = second <= 60 ? Hex(0xFFAC6C) : Hex(0xFFDC91);
            awayDetail.text = DecisionClock.MinutesAndSeconds(second);
        }

        void DrawAwayPrompt()
        {
            if ((room.Watching && !OwnAwaySeat) || Reviewing) return;
            float width = portrait ? Mathf.Min(548, W * .87f) : Mathf.Max(320, W * (compact ? .45f : .46f));
            float height = Mathf.Min(H * .46f, Mathf.Max(140, H * (compact ? .38f : portrait ? .24f : .33f)));
            float scale = Mathf.Min(height / 183, width / 387);
            float title = 29 * scale, size = 17 * scale;
            string button = Returning ? (awaySent ? "正在回来…" : "已记下，重连后恢复") :
                awayRetry ? "请重试 · 点击退出暂离" : "点击退出暂离";
            int visit = room.YouVisit, sequence = room.AwaySequence;
            // A new button owns the pointer-down. No click from a previous
            // decision or an expired visit may become a return command.
            var area = Tap(canvas, "away-return", "", (W-width)/2, (H-height)/2, width, height, 1, () => {
                if (!AwayNow || room.YouVisit != visit || room.AwaySequence != sequence ||
                    Returning || modal != Window.None) return;
                awayRetry = false;
                ToggleAway();
            }, "bare");
            area.focusable = false;
            area.style.backgroundColor = new Color(.024f,.125f,.114f,.81f);
            Border(area,new Color(.97f,.85f,.61f,.76f),1.5f);
            Round(area,17*scale);
            float icon = title*.98f;
            var ring = Box(area, width*.5f - 2.15f*title,height*.29f-icon*.5f,icon,icon,Clear,icon*.5f);
            Border(ring,Gold,2);
            Icon(ring,"pause",icon*.12f-2,icon*.12f-2,icon*.76f,Gold);
            Text(area,"暂离中",title*.62f,height*.29f-title*.8f,width-title*.29f,title*1.55f,title,
                White,TextAnchor.MiddleCenter,true);
            if (QuickRoom && room.Table.SupportsAwayTimer && room.AwaySequence > 0)
            {
                // Fixed-width tabular digits keep the caption stationary at minute boundaries.
                const string suffix = "后自动离座转观战";
                float font = size * 1.55f, digits = font * 2.78f, gap = size * .45f;
                float line = size * (suffix.Length + .25f), left = (width - 2 - digits - gap - line) / 2;
                float top = height * .51f - font;
                awayDetail = Text(area, "", left, top, digits, 2 * font, font, Gold, TextAnchor.MiddleCenter, true);
                awayDetail.name = "away-countdown";
                Left(area, suffix, left + digits + gap, top, line, 2 * font, size, Hex(0xE0F0E9)).name = "away-caption";
                awayLabelSecond = -1;
                RefreshAwayDetail();
            }
            else
                Text(area, "轮到你时自动弃牌，盲注照扣", 4, height*.51f-size, width-11, 2*size, size, Hex(0xE0F0E9));
            Text(area,button,3,height*.74f-size,width-9,2*size,size*1.22f,Gold,TextAnchor.MiddleCenter,true)
                .name="away-return-text";
        }
    }
}
