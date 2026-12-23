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
            public Vector2 Start, Destination;
            public VisualElement[] Chips;
            public float Offset;
        }

        readonly List<Stack> stacks = new List<Stack>();
        readonly float duration;
        float elapsed;
        bool sounded;

        public RoundSweep(int speed, bool fast)
        {
            duration = fast ? .20f : speed == 2 ? .30f : speed == 0 ? .58f : HandCue.SweepMs * .001f;
        }

        public void Attach(VisualElement table, TableView frame, TableSpots spots)
        {
            stacks.Clear();
            for (int i = 0; i < frame.Seats.Length; i++)
            {
                var p = frame.Seats[i];
                if (p.Round <= 0 || spots.Absent[i]) continue;
                int banked = p.Paid - p.Round;
                int remaining = p.Round;
                for (int k = 0; k < spots.Layers.Length; k++)
                {
                    var layer = spots.Layers[k];
                    int portion = layer.Contribution(p.Paid) - layer.Contribution(banked);
                    remaining -= portion;
                    if (portion > 0) Add(table, spots, i, portion, spots.Pools[k]);
                }
                // Folded surplus stays in the top pot. An uncalled bet returns
                // along its own path at payout and cannot create a one-seat pot.
                if (remaining > 0)
                {
                    Vector2 to = p.Folded && spots.Layers.Length > 0 ?
                        spots.Pools[spots.Layers.Length - 1] : spots.Pot;
                    Add(table, spots, i, remaining, to);
                }
            }
            Render();
        }

        void Add(VisualElement table, TableSpots spots, int seat, int amount, Vector2 destination)
        {
            var chips = new VisualElement[amount < Hand.BigBlind ? 1 : amount < 100 ? 2 : 3];
            for (int j = 0; j < chips.Length; j++)
                chips[j] = FlyingChip(table, spots.ChipSize, j == 0 && amount < 100 ? Hex(0xCC6854) : Hex(0xE5AD4C));
            stacks.Add(new Stack { Start = spots.Bets[seat], Destination = destination,
                Chips = chips, Offset = (seat % 3) * .023f });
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
                    Vector2 pos = Vector2.Lerp(stack.Start, stack.Destination, s);
                    pos.x += (j - 1) * 5 * Mathf.Sin(t * Mathf.PI);
                    pos.y -= (1 - s) * j * 2 + 4 * Mathf.Sin(t * Mathf.PI);
                    stack.Chips[j].style.translate = new Translate(pos.x, pos.y);
                    stack.Chips[j].style.opacity = Mathf.Clamp01((1 - t) * 8) * .50f + .5f;
                }
            }
        }
    }
}
