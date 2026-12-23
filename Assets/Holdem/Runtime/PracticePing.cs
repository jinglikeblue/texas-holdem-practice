using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Local display for the active room only. Header measurements are in safe-area units.
    public sealed partial class PracticeGame
    {
        readonly VisualElement[] pingBars = new VisualElement[3];
        Label pingValue;
        int pingShown;
        Rect roomNotice;
        bool ShowRoomPing => !Reviewing && (room != null || awaitingApproval || retrying);
        bool HeaderNotice => noticeLife > 0 && modal == Window.None && !JoinRequestVisible;
        bool ShortHeader => (portrait || compact) && (JoinRequestVisible || HeaderNotice);

        void ResetPingHeader()
        {
            pingValue = null;
            pingShown = int.MinValue;
            roomNotice = default;
            System.Array.Clear(pingBars, 0, pingBars.Length);
        }

        // The reserved widths include "999+ ms". Connection changes only repaint
        // the existing label and bars, never the other controls or private cards.
        void PingReadout(float x, float centerY, bool omitWord = false, bool numberOnly = false)
        {
            float fs = numberOnly ? 12 : portrait ? 13 : compact ? (omitWord ? 13 : 15) : 18;
            float width = numberOnly ? 55 : omitWord ? 82 : portrait ? 112 : compact ? 130 : 151;
            float h = numberOnly ? 18 : portrait ? 22 : 28;
            var area = Box(canvas, x, centerY - h / 2, width, h, Clear);
            area.name = "room-ping";
            float start = 0;
            if (!numberOnly)
            {
                float span = portrait ? 14 : compact ? 16 : 19;
                for (int i = 0; i < pingBars.Length; i++)
                {
                    float height = span * (.32f + .30f * i);
                    var bar = Box(area, span * i * .36f, (h + span) * .5f - height,
                        span * .25f, height, Clear, 1.2f);
                    bar.name = "ping-bar-" + i;
                    pingBars[i] = bar;
                }
                if (retrying)
                {
                    var slash = Box(area, -1, h / 2 - 1, span + 2, 2, Gold, 1);
                    slash.name = "ping-reconnect";
                    slash.style.rotate = new Rotate(new Angle(43, AngleUnit.Degree));
                }
                start = span + (portrait ? 5 : 7);
                if (!omitWord)
                {
                    float labelW = portrait ? 33 : compact ? 38 : 45;
                    Left(area, "Ping", start, 0, labelW, h, fs * .9f, Hex(0xD8EAE1), true);
                    start += labelW;
                }
            }
            pingValue = Text(area, "", start, 0, width - start, h, fs, Muted,
                numberOnly ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft, true);
            pingValue.name = "ping-value";
            RefreshPing();
        }

        void RefreshPing()
        {
            if (pingValue == null) return;
            int value = retrying || wire == null || wire.Closed ? RoomLatency.Unknown : RoomLatency.Display(wire.PingMs);
            if (value == pingShown) return;
            pingShown = value;
            int count = RoomLatency.Bars(value);
            Color color = count == 3 ? Hex(0x7EE4BC) : count == 2 ? Hex(0xFFDA88) :
                count == 1 ? Hex(0xFF9487) : retrying ? Gold : Hex(0xB4C9C2);
            pingValue.text = RoomLatency.Label(value);
            pingValue.style.color = color;
            for (int i = 0; i < pingBars.Length; i++)
                if (pingBars[i] != null) pingBars[i].style.backgroundColor = i < count ? color : Hex(0x45665C);
        }

        void RoomHeading(string title, string name, float left, float right, float fs)
        {
            float y = 0, height = Header;
            if (ShortHeader)
            {
                // A portrait approval keeps both buttons. Its number sits
                // entirely below the independent 44-unit back hit box.
                if (portrait) PingReadout(.5f, 55, numberOnly:true);
                else PingReadout(left, Header / 2, omitWord:true);
                if (HeaderNotice)
                {
                    float start = portrait ? 57 : 151;
                    roomNotice = new Rect(start, 2, right - start - 5, Header - 4);
                }
                return;
            }
            if (portrait)
            {
                // In a narrow quick table the invite button takes the last
                // header slot. Use the second row below Back for the full RTT.
                bool twoRows = CanInviteDesk && right - left < 112;
                if (twoRows) fs = Mathf.Min(15, (right - left - 6) / Mathf.Max(1,title.Length));
                PingReadout(twoRows ? 4 : left, twoRows ? 54 : 46);
                y = 7;
                height = 26;
            }
            else
            {
                PingReadout(left, Header / 2);
                float separator = left + (compact ? 133 : 153);
                float half = compact ? 10 : 13;
                Box(canvas, separator, Header / 2 - half, 1, half * 2, Hex(0x3E6359));
                left = separator + (compact ? 14 : 17);
            }

            if (HeaderNotice)
            {
                roomNotice = new Rect(left, 2, right - left - 5, Header - 4);
                return;
            }
            if (JoinRequestVisible) right = Mathf.Min(right, W / 2 - 238);
            Left(canvas, title, left, y, right - left - 5, height, fs, White, true).name = name;
        }
    }
}
