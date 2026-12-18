using System.Runtime.InteropServices;
using UnityEngine;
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

        bool PrivatePocket => OnlineTable && !Options.ShowOnlineCards &&
            (View.Seats[0].Folded || !(View.AllInRevealed || (View.Settled && View.Showdown)));
        bool Looking => lookingAtPocket && modal == Window.None && !retrying;
        bool Covered => PrivatePocket && !Looking;

        void OnApplicationPause(bool paused)
        {
            if (paused) EndPeek();
        }

        void EndPeek()
        {
            pressingPocket = false;
            if (lookingAtPocket) dirty = true;
            lookingAtPocket = false;
        }

        void TogglePrivacy()
        {
            EndPeek();
            peekFolded = false;
            SetOptions(() => Options.ShowOnlineCards = !Options.ShowOnlineCards);
            Notify(Options.ShowOnlineCards ? "防窥已关 · 底牌常显" : "防窥已开 · 悬停或长按看牌");
        }

        void PrivacySwitch(float right, float y, float height)
        {
            float w = portrait ? 58 : compact ? 72 : 92;
            var button = Tap(canvas, "pocket-privacy", Options.ShowOnlineCards ? "防窥关" : "防窥开",
                right - w, y + 3, w, height - 6, portrait ? 13 : compact ? 15 : 17, TogglePrivacy,
                Options.ShowOnlineCards ? "bare" : "selected");
            button.tooltip = "联机防窥 · 鼠标悬停或长按自己的座位、牌背查看";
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
            if (kind == PeekInput.None || !OnPocket(point)) { EndPeek(); return; }
            if (kind == PeekInput.Press) { pressingPocket = true; pressSince = now; }
            if (kind == PeekInput.Mouse) pressingPocket = false;
            bool show = kind == PeekInput.Mouse || (pressingPocket && now - pressSince >= PeekDelay);
            if (show == lookingAtPocket) return;
            lookingAtPocket = show;
            dirty = true;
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
            if (!PrivatePocket || !Application.isFocused || pocketRecord != remoteHand ||
                retrying || modal != Window.None || Opening || Motion?.Folding == 0)
            {
                EndPeek();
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
