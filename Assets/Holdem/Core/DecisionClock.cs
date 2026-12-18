using System;

namespace Holdem
{
    // Monotonic elapsed time, independent of frame rate, AI pace and any pause or replay.
    // Reaching a duration never triggers an action or changes the set of legal moves.
    public sealed class DecisionClock
    {
        double previous, elapsed;
        public int Milliseconds => (int)Math.Min(int.MaxValue, Math.Round(elapsed * 1000));

        public void Reset(double now, int alreadyElapsedMs = 0)
        {
            elapsed = Math.Max(0, alreadyElapsedMs) / 1000d;
            previous = now;
        }

        public void Sample(double now, bool running)
        {
            if (running) elapsed += Math.Max(0, now - previous);
            previous = now;
        }

        public static string Format(int milliseconds)
        {
            // Keep accurate samples in old and new records. Only whole seconds reach the UI.
            return Math.Max(0, milliseconds) / 1000 + " 秒";
        }
    }
}
