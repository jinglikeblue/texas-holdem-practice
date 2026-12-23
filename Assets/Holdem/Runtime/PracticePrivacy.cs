using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // These controls only affect the local view. The replay, room and decision clock
    // keep the original cards and never receive hover or press messages.
    public sealed partial class PracticeGame
    {
        const double PeekDelay = .35;
        bool lookingAtPocket, pressingPocket;
        double pressSince;
        Vector2 tableOrigin;
        enum PeekInput { None, Mouse, Press, Hold }

        // Keep the saved preference across both modes. Recorded hands and public reveals stay visible.
        bool HasLivePocket => !Reviewing && View != null && !Watching;
        bool PrivatePocket => HasLivePocket && !Options.ShowOnlineCards &&
            (View.Seats[0].Folded || !(View.AllInRevealed || (View.Settled && View.Showdown)));
        bool Looking => lookingAtPocket && modal == Window.None && !retrying;
        readonly PocketCurl[] curls = new PocketCurl[2];
        float peel;
        Label peekHint;
        VisualElement peekFocus;
        bool mustReenter, previousRead;

        void OnApplicationPause(bool paused)
        {
            ResetLatencyOnVisibility(!paused);
            if (paused) InterruptPeek();
        }

        void InterruptPeek()
        {
            if (PrivatePocket) mustReenter = true;
            EndPeek();
        }

        void EndPeek()
        {
            lookingAtPocket = pressingPocket = false;
            peel = 0;
            PosePocket();
        }

        void ReleasePocketBindings()
        {
            curls[0] = curls[1] = null;
            peekFocus = peekHint = null;
            previousRead = false;
        }

        void PosePocket()
        {
            if (curls[0] == null && curls[1] == null) return;
            foreach (var curl in curls) curl?.Pose(peel, Looking);
            if (peekHint == null) return;
            bool read = Looking && peel >= .74f && !Dealing;
            if (previousRead == read) return;
            previousRead = read;
            peekHint.name = read ? "current-hand" : "pocket-help";
            peekHint.text = read ? View.CurrentHand() : "悬停或长按";
            peekHint.style.color = read ? Gold : Muted;
        }

        void AnimatePocket(float dt)
        {
            if (curls[0] == null && curls[1] == null) return;
            float goal = Looking ? 1 : 0;
            peel = MotionOff ? goal : Mathf.MoveTowards(peel, goal, dt / (Looking ? .30f : .16f));
            PosePocket();
        }

        void BindPrivatePocket(VisualElement table, TableView view)
        {
            var me = view.Seats[0];
            int shown = ShownMask(0);
            if (shown == 3) return;
            for (int k = 0; k < 2; k++)
                if ((shown & (1 << k)) == 0)
                    curls[k] = new PocketCurl(table, spots.Holes[k], k == 0 ? me.First : me.Second, k, me.Folded);
            float w = layout.Pocket, x = layout.Hand.x, y = layout.Hand.y;
            if (!view.Settled && !me.Folded)
            {
                peekHint = Text(table, "悬停或长按", x - w * 1.105f, y + w * .73f + 2, w * 2.21f,
                    layout.RankHeight, Mathf.Min(16, layout.RankHeight * .70f), Muted);
                peekHint.name = "pocket-help";
                peekHint.style.backgroundColor = Hex(0x092F27);
                Round(peekHint, layout.RankHeight / 2);
            }
            // A focusable target provides keyboard peek without turning a
            // click or a brief tap into a persistent reveal.
            peekFocus = Box(table, x - w * 1.11f, y - w * .70f, w * 2.22f, w * 1.4f, Clear, 6);
            peekFocus.name = "peek-pocket";
            peekFocus.focusable = true;
            peekFocus.tabIndex = 0;
            peekFocus.pickingMode = PickingMode.Position;
            peekFocus.tooltip = "按住空格看牌";
            var focus = peekFocus;
            focus.RegisterCallback<FocusInEvent>(_ => Border(focus, Mint));
            focus.RegisterCallback<FocusOutEvent>(_ => Border(focus, Clear, 0));
            PosePocket();
        }

        void TogglePrivacy()
        {
            EndPeek();
            peekFolded = false;
            SetOptions(() => Options.ShowOnlineCards = !Options.ShowOnlineCards);
            // The rail and text show the new state immediately, without covering the header with a toast.
        }

        // Spectators and replays have no private pocket of their own.
        void TableSettings()
        {
            bool privacy = HasLivePocket;
            float row = compact ? 54 : 70;
            float permissionRow = 0;
#if UNITY_WEBGL && !UNITY_EDITOR
            // Desktop notification permission is a one-time action, never a prompt on loading.
            if (!Options.DisableTurnAlerts && HoldemCanAskNotifications() != 0) permissionRow = 51;
#endif
            Dialog(434, TitleH + (privacy ? 3 : 2) * row + permissionRow + (compact ? 75 : 93), "设置", Close);
            float y = TitleH + 3, w = pw - 2 * Pad;
            void Setting(string id, string icon, string name, bool on, System.Action toggle)
            {
                var button = SwitchRow(panel, id, name, on, Pad, y, w, row - 2, Font, toggle, 37);
                Icon(button, icon, 2, (row - 25) / 2, 23, Muted);
                Box(panel, Pad, y + row - 1, w, 1, Line);
                y += row;
            }
            if (privacy) Setting("pocket-privacy", "privacy", "防窥", !Options.ShowOnlineCards, TogglePrivacy);
            Setting("table-sound", Options.Sound ? "sound" : "mute", "声音", Options.Sound, ToggleSound);
            Setting("turn-alerts", "bell", "后台提醒", !Options.DisableTurnAlerts,
                () => SetOptions(() => Options.DisableTurnAlerts = !Options.DisableTurnAlerts));
            string help = privacy ? (Options.ShowOnlineCards ? "防窥已关，自己的未弃底牌保持可见。" :
                "悬停或长按本人头像、牌背查看底牌。") : "声音和提醒设置只影响本机。";
#if UNITY_WEBGL && !UNITY_EDITOR
            if (permissionRow > 0)
            {
                Tap(panel, "allow-notifications", "允许桌面通知", Pad, y + 7, w, permissionRow - 8, Font - 1, HoldemAskNotifications);
                y += permissionRow;
            }
            if (!Options.DisableTurnAlerts) help += "\n切到后台后，轮到你时会在标签页提示。";
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (!Options.DisableTurnAlerts) help += "\n切到后台后，轮到你时任务栏图标会闪烁。";
#endif
            var tip = Left(panel, help, Pad, y + 4, w, ph - y - 12, Font - 3, Muted);
            tip.style.whiteSpace = UnityEngine.UIElements.WhiteSpace.Normal;
        }

        bool OnPocket(Vector2 screenPoint)
        {
            Vector2 p = screenPoint - tableOrigin;
            float r = spots.Radii[0];
            if ((p - spots.Centers[0]).sqrMagnitude <= r * r) return true;
            if (View.Seats[0].Folded && !lookingAtPocket) return false;
            for (int k = 0; k < 2; k++)
            {
                var card = spots.Holes[k];
                var d = p - card.Center;
                float angle = -card.Angle * Mathf.Deg2Rad;
                float x = d.x * Mathf.Cos(angle) - d.y * Mathf.Sin(angle);
                float y = d.x * Mathf.Sin(angle) + d.y * Mathf.Cos(angle);
                if (Mathf.Abs(x) <= card.Width * .5f && Mathf.Abs(y) <= card.Width * .68f) return true;
            }
            return false;
        }

        // Require a continuous hold that began on a valid target. Dragging from
        // another control, a second finger or a cancelled gesture must never reveal.
        void SamplePocket(PeekInput kind, Vector2 point, double now)
        {
            if (kind == PeekInput.Press) mustReenter = false;
            if (kind == PeekInput.Mouse && !OnPocket(point)) mustReenter = false;
            if (kind == PeekInput.None || mustReenter || !OnPocket(point))
            {
                lookingAtPocket = pressingPocket = false;
                PosePocket();
                return;
            }
            if (kind == PeekInput.Press) { pressingPocket = true; pressSince = now; }
            if (kind == PeekInput.Mouse) pressingPocket = false;
            bool show = kind == PeekInput.Mouse || (pressingPocket && now - pressSince >= PeekDelay);
            if (show == lookingAtPocket) return;
            lookingAtPocket = show;
            PosePocket();
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int HoldemPocketPointer(out float x, out float y);
#else
        int pocketFinger = -1;
        Vector2 lastTouchPoint;
        bool ignoreTouchMouse;
#endif
        void UpdatePocketInput()
        {
            if (!PrivatePocket || !Application.isFocused || pocketRecord != LiveRecord ||
                retrying || modal != Window.None || Opening || Motion?.Folding == 0 ||
                (payout != null && !payout.ReceivingReactions))
            {
                EndPeek();
                return;
            }
            if (!mustReenter && peekFocus != null && root.focusController?.focusedElement == peekFocus &&
                Input.GetKey(KeyCode.Space) && Input.touchCount == 0)
            {
                lookingAtPocket = true;
                return;
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            var kind = (PeekInput)HoldemPocketPointer(out float x, out float y);
            var point = new Vector2(x * Screen.width, y * Screen.height);
#else
            var kind = PeekInput.Mouse;
            Vector2 point = Input.mousePosition;
            if (Input.touchCount > 1) { EndPeek(); return; }
            if (Input.touchCount == 1)
            {
                var touch = Input.GetTouch(0);
                lastTouchPoint = point = touch.position;
                ignoreTouchMouse = true;
                if (touch.phase == TouchPhase.Began) { pocketFinger = touch.fingerId; kind = PeekInput.Press; }
                else if (touch.fingerId == pocketFinger && (touch.phase == TouchPhase.Stationary || touch.phase == TouchPhase.Moved))
                    kind = PeekInput.Hold;
                else kind = PeekInput.None;
            }
            else
            {
                pocketFinger = -1;
                if (ignoreTouchMouse && (point - lastTouchPoint).sqrMagnitude < 16) kind = PeekInput.None;
                else ignoreTouchMouse = false;
            }
            point.y = Screen.height - point.y;
#endif
            SamplePocket(kind, point / density, Now);
        }
    }
}
