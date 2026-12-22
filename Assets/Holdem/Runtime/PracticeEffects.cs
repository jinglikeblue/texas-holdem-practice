using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Motion is visual only. An elapsed timer never forces a bet or fold.
    public sealed partial class PracticeGame
    {
        VisualElement actionHalo, partyLayer;
        int pulseActor = -1, pulseHand = -1, pulseTurn;
        float pulseAngle;
        bool systemStill = false;
#if (UNITY_WEBGL || UNITY_STANDALONE_WIN) && !UNITY_EDITOR
        double checkMotionAt;
#endif
        bool MotionOff => Options.ReduceMotion || systemStill;

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] static extern int HoldemReducedMotion();
#elif UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SystemParametersInfoW(uint action, uint param, out int value, uint flags);
        // SPI_GETCLIENTAREAANIMATION follows Windows accessibility preferences.
        static int HoldemReducedMotion() => SystemParametersInfoW(0x1042, 0, out int enabled, 0) && enabled == 0 ? 1 : 0;
#endif

        void ToggleMotion()
        {
            if (systemStill) { Notify("系统已启用减少动态效果"); return; }
            SetOptions(() => Options.ReduceMotion = !Options.ReduceMotion);
            if (actionHalo != null) actionHalo.style.opacity = .56f;
        }

        void ResetEffectBindings()
        {
            actionHalo = partyLayer = null;
            scoreTime = null;
        }

        void BindTurnHalo(VisualElement ring, int actor)
        {
            actionHalo = ring;
            actionHalo.name = "turn-halo";
            int decision = OnlineTable ? room.TurnId : LiveRecord.Frames.Count;
            if (pulseActor != actor || pulseHand != LiveRecord.Number || pulseTurn != decision)
            {
                pulseAngle = 0;
                pulseActor = actor;
                pulseHand = LiveRecord.Number;
                pulseTurn = decision;
            }
            ring.style.opacity = MotionOff ? .56f : .5f - .22f * Mathf.Cos(pulseAngle);
        }

        // Use one retained layer, below hands, public cards, seats and all amounts.
        // The seeded paths are independent of both the deal and AI random streams.
        const float PartyDuration = 1.6f;
        HandRecord lastCelebrated;
        float partyAge = PartyDuration;
        bool partyActive;

        void TryCelebrate()
        {
            if (lastCelebrated == LiveRecord || (OnlineTable && lastCelebrated != null &&
                lastCelebrated.RoomHand == LiveRecord.RoomHand)) return;
            lastCelebrated = LiveRecord;
            partyAge = 0;
            partyActive = true;
            dirty = true;
        }

        void StopCelebration()
        {
            partyActive = false;
            partyAge = PartyDuration;
            partyLayer?.RemoveFromHierarchy();
            partyLayer = null;
        }

        void BindCelebration(VisualElement parent, float width, float height)
        {
            if (!partyActive || Reviewing || Watching || !View.Settled || lastCelebrated != LiveRecord) return;
            partyLayer = Box(parent, 0, 0, width, height, Clear);
            partyLayer.name = "applause-confetti";
            partyLayer.style.overflow = Overflow.Hidden;
            partyLayer.generateVisualContent += DrawParty;
        }

        void UpdateTableEffects()
        {
#if (UNITY_WEBGL || UNITY_STANDALONE_WIN) && !UNITY_EDITOR
            if (Now >= checkMotionAt)
            {
                checkMotionAt = Now + 1;
                bool reduced = HoldemReducedMotion() != 0;
                if (reduced != systemStill) { systemStill = reduced; dirty = true; }
            }
#endif
            if (actionHalo != null && !MotionOff && Timing)
            {
                // Integrate the phase; a layout rebuild or a long hidden-tab gap must not flash.
                float period = DecisionClock.PulseSeconds(OnlineTable ? CurrentTurnMs : clock.Milliseconds);
                pulseAngle = Mathf.Repeat(pulseAngle + Mathf.Min(Time.unscaledDeltaTime, .05f) * (2 * Mathf.PI / period),
                    2 * Mathf.PI);
                actionHalo.style.opacity = .5f - .22f * Mathf.Cos(pulseAngle);
            }
            if (!partyActive || Reviewing || (!OnlineTable && modal != Window.None)) return;
            partyAge += Time.unscaledDeltaTime;
            if (partyAge >= PartyDuration) StopCelebration();
            else if (!MotionOff) partyLayer?.MarkDirtyRepaint();
        }

        static float Scatter(int i, int seed)
        {
            return Mathf.Repeat(Mathf.Sin((i + 1) * 17.31f + seed * 23.49f) * 8731.9f, 1f);
        }

        void DrawParty(MeshGenerationContext context)
        {
            if (partyLayer == null || !partyActive) return;
            var pen = context.painter2D;
            float w = partyLayer.contentRect.width, h = partyLayer.contentRect.height;
            if (w < 2 || h < 2) return;
            int sides = portrait || compact ? 14 : 24, middle = portrait || compact ? 10 : 16;
            for (int i = 0; i < sides + middle; ++i)
            {
                int j = i - sides;
                bool center = j >= 0, core = j == 0 || j == 1;
                float sign = (i & 1) == 0 ? -1 : 1;
                float t = partyAge - .15f * Scatter(i, 2);
                bool still = MotionOff;
                if (!still && t < 0) continue;
                float x, y;
                if (center)
                {
                    float lane = Mathf.Max(0, (j / 2 - 1) / (middle / 2f - 2));
                    float spread = core ? .028f + .13f * t : .112f + lane * .103f + (.055f + .13f * lane) * t;
                    x = .5f + sign * (still ? .06f + lane * .21f : spread);
                    float vy = core ? .68f : .79f + lane * .48f;
                    y = still ? .25f + .4f * Scatter(i, 3) : (core ? .40f : .705f) - vy * t + .84f * t * t;
                }
                else
                {
                    x = .5f + sign * (.456f - .083f * Scatter(i, 4) - .083f * t);
                    y = still ? .19f + .6f * Scatter(i, 6) : .87f - (1.03f + .60f * Scatter(i, 6)) * t + .91f * t * t;
                }
                if (y < .02f || y > .98f) continue;
                float angle = Scatter(i, 5) * 6.28f + (still ? 0 : t * sign * 4);
                float size = (portrait || compact ? 5.8f : 9.6f) * (.79f + Scatter(i, 0) * .42f);
                Color color = !center && i % 3 == 1 ? Mint : i % 3 == 0 ? Hex(0xFFF2B8) : Hex(0xFFD06B);
                color.a = still ? .74f : Mathf.Clamp01(Mathf.Min(t * 10, (PartyDuration - partyAge) * 2.5f));
                var point = new Vector2(x * w, y * h);
                pen.fillColor = color;
                pen.BeginPath();
                bool star = i % 5 == 0 || core;
                int count = star ? 8 : 4;
                for (int corner = 0; corner < count; corner++)
                {
                    float a = angle + (star ? corner * Mathf.PI / 4 :
                        (corner < 2 ? 0 : Mathf.PI) + ((corner & 1) == 0 ? -.37f : .37f));
                    float r = star && (corner & 1) == 1 ? size * .27f : size;
                    var vertex = point + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
                    if (corner == 0) pen.MoveTo(vertex); else pen.LineTo(vertex);
                }
                pen.ClosePath();
                pen.Fill();
            }
        }
    }
}
