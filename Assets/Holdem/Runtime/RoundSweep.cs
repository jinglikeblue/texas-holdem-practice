using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // All table bets (including chips left by folded players) reach the pot before the next street.
    // Retain only the animation clock across pause or rotation. Origins are rebound on every relayout.
    internal sealed class RoundSweep
    {
        struct Stack
        {
            public Vector2 Start;
            public VisualElement[] Chips;
            public float Offset;
        }

        readonly List<Stack> stacks = new List<Stack>();
        readonly float duration;
        Vector2 center;
        float elapsed;
        bool sounded;

        public RoundSweep(int speed, bool fast)
        {
            duration = fast ? .20f : speed == 2 ? .30f : speed == 0 ? .58f : .42f;
        }

        public void Attach(VisualElement table, TableView frame, TableSpots spots)
        {
            center = spots.Pot;
            stacks.Clear();
            float diameter = spots.ChipSize;
            for (int i = 0; i < frame.Seats.Length; i++)
            {
                int amount = frame.Seats[i].Round;
                if (amount <= 0) continue;
                var chips = new VisualElement[amount < Hand.BigBlind ? 1 : amount < 100 ? 2 : 3];
                for (int j = 0; j < chips.Length; j++)
                    chips[j] = FlyingChip(table, diameter, j == 0 && amount < 100 ? Hex(0xCC6854) : Hex(0xE5AD4C));
                stacks.Add(new Stack { Start = spots.Bets[i], Chips = chips, Offset = (i % 3) * .023f });
            }
            Render();
        }

        public bool Advance(float delta, TableAudio sound)
        {
            elapsed += delta;
            if (!sounded && elapsed >= duration * .29f)
            {
                sound.Gather();
                sounded = true;
            }
            Render();
            return elapsed >= duration;
        }

        void Render()
        {
            foreach (var stack in stacks)
            {
                for (int j = 0; j < stack.Chips.Length; j++)
                {
                    float t = Mathf.Clamp01((elapsed / duration - stack.Offset - .056f * j) / .797f);
                    float s = t * t * (3 - 2 * t);
                    Vector2 pos = Vector2.Lerp(stack.Start, center, s);
                    pos.x += (j - 1) * 5 * Mathf.Sin(t * Mathf.PI);
                    pos.y -= (1 - s) * j * 2 + 4 * Mathf.Sin(t * Mathf.PI);
                    stack.Chips[j].style.translate = new Translate(pos.x, pos.y);
                    stack.Chips[j].style.opacity = Mathf.Clamp01((1 - t) * 8) * .50f + .5f;
                }
            }
        }
    }
}
