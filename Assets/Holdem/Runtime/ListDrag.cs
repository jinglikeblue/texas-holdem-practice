using UnityEngine;
using UnityEngine.UIElements;

namespace Holdem
{
    // Let a press reach its normal row control. Only take ownership once
    // the user drags, so a stationary press, keyboard activation and wheel
    // scrolling retain the standard UI Toolkit behavior.
    internal sealed class ListDrag
    {
        const float Slop = 8f;
        const float Friction = 10f;
        readonly ScrollView scroll;
        readonly VisualElement viewport;
        readonly bool inertia;
        VisualElement pressed;
        IVisualElementScheduledItem coast;
        int pointer = -1;
        // ClickEvent can arrive after the original pointer has been released.
        int dragged = -1;
        Vector2 origin;
        float lastY, speed;
        double lastMove;

        public ListDrag(ScrollView scroll, bool inertia)
        {
            this.scroll = scroll;
            this.inertia = inertia;
            viewport = scroll.contentViewport;
            viewport.pickingMode = PickingMode.Position;
            viewport.RegisterCallback<PointerDownEvent>(Down, TrickleDown.TrickleDown);
            Listen(viewport);
            viewport.RegisterCallback<ClickEvent>(e => {
                if (e.pointerId == dragged && dragged >= 0) e.StopImmediatePropagation();
            }, TrickleDown.TrickleDown);
            scroll.RegisterCallback<WheelEvent>(_ => StopCoasting(), TrickleDown.TrickleDown);
            scroll.verticalScroller.RegisterCallback<PointerDownEvent>(_ => StopCoasting(), TrickleDown.TrickleDown);
            scroll.RegisterCallback<DetachFromPanelEvent>(_ => Cancel());
        }

        // A Button captures on press. Captured pointer events are delivered
        // directly to it, bypassing its ancestors even in the trickle phase.
        void Listen(VisualElement target)
        {
            target.RegisterCallback<PointerMoveEvent>(Move, TrickleDown.TrickleDown);
            target.RegisterCallback<PointerUpEvent>(Up, TrickleDown.TrickleDown);
            target.RegisterCallback<PointerCancelEvent>(Lost, TrickleDown.TrickleDown);
            target.RegisterCallback<PointerCaptureOutEvent>(CaptureLost);
        }

        void ForgetPress()
        {
            if (pressed == null) return;
            pressed.UnregisterCallback<PointerMoveEvent>(Move, TrickleDown.TrickleDown);
            pressed.UnregisterCallback<PointerUpEvent>(Up, TrickleDown.TrickleDown);
            pressed.UnregisterCallback<PointerCancelEvent>(Lost, TrickleDown.TrickleDown);
            pressed.UnregisterCallback<PointerCaptureOutEvent>(CaptureLost);
            pressed = null;
        }

        void Down(PointerDownEvent e)
        {
            if (!e.isPrimary || e.button != 0) return;
            bool braking = coast != null;
            Cancel();
            Application.focusChanged += FocusChanged;
            pointer = e.pointerId;
            origin = e.position;
            lastY = origin.y;
            lastMove = Time.realtimeSinceStartupAsDouble;
            dragged = braking ? pointer : -1;
            var hit = (VisualElement)e.target;
            if (braking || hit == viewport || hit == scroll.contentContainer)
            {
                // A tap stops momentum. For blank space, capture on the
                // viewport since ScrollView releases its content on touch down.
                viewport.CapturePointer(pointer);
                e.StopImmediatePropagation();
                e.PreventDefault();
                return;
            }
            pressed = hit as Button ?? hit.GetFirstAncestorOfType<Button>() ?? hit;
            Listen(pressed);
            // A label needs its own capture to keep taps and fast swipes
            // even when the first move takes the pointer outside the list.
            if (!(pressed is Button)) pressed.CapturePointer(pointer);
        }

        void Move(PointerMoveEvent e)
        {
            if (e.pointerId != pointer) return;
            if ((e.pressedButtons & 1) == 0 && e.pointerId == PointerId.mousePointerId) { Cancel(); return; }
            float y = e.position.y;
            if (dragged != pointer)
            {
                if (((Vector2)e.position - origin).sqrMagnitude < Slop * Slop) return;
                // Capture on the stable viewport before the scroll offset
                // recycles any visible row (including the original button).
                dragged = pointer;
                ForgetPress();
                viewport.CapturePointer(pointer);
            }
            e.StopImmediatePropagation();
            e.PreventDefault();
            double now = Time.realtimeSinceStartupAsDouble;
            float dt = Mathf.Max(1f / 120f, (float)(now - lastMove));
            float moved = ScrollBy(lastY - y);
            lastY = y;
            lastMove = now;
            speed = Mathf.Lerp(speed, Mathf.Clamp(moved / dt, -2600, 2600), 1 - Mathf.Exp(-24 * dt));
        }

        float ScrollBy(float delta)
        {
            if (scroll.verticalScroller.highValue <= 0) return 0;
            float old = scroll.scrollOffset.y;
            float y = Mathf.Clamp(old + delta, 0, scroll.verticalScroller.highValue);
            if (y != old) scroll.scrollOffset = new Vector2(0, y);
            return y - old;
        }

        void Up(PointerUpEvent e)
        {
            if (e.pointerId != pointer || e.button != 0) return;
            EndPress();
            if (dragged != e.pointerId) return;
            e.StopImmediatePropagation();
            e.PreventDefault();
            double now = Time.realtimeSinceStartupAsDouble;
            if (inertia && now - lastMove < .09 && Mathf.Abs(speed) > 80)
            {
                lastMove = now;
                coast = viewport.schedule.Execute(Glide).Every(16);
            }
        }

        void Glide()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            float dt = (float)(now - lastMove);
            lastMove = now;
            if (dt <= 0) return;
            float decay = Mathf.Exp(-Friction * dt);
            if (dt > .15f || Mathf.Abs(speed) < 18 || ScrollBy(speed * (1 - decay) / Friction) == 0)
                StopCoasting();
            else speed *= decay;
        }

        void StopCoasting()
        {
            coast?.Pause();
            coast = null;
            speed = 0;
        }

        void Lost(PointerCancelEvent e)
        {
            if (e.pointerId == pointer) Cancel();
        }

        void CaptureLost(PointerCaptureOutEvent e)
        {
            if (e.pointerId == pointer && (e.target == pressed || e.target == viewport)) EndPress();
        }

        void EndPress(bool cancel = false)
        {
            if (pointer < 0) return;
            Application.focusChanged -= FocusChanged;
            var owner = pressed ?? viewport;
            int id = pointer;
            pointer = -1;
            ForgetPress();
            // On a tap, Clickable must see the button's normal release.
            if ((cancel || !(owner is Button)) && owner.HasPointerCapture(id)) owner.ReleasePointer(id);
        }

        void FocusChanged(bool focused)
        {
            if (!focused) Cancel();
        }

        void Cancel()
        {
            StopCoasting();
            EndPress(true);
        }
    }
}
