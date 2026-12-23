using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Presentation only. The immutable settled frame already owns every award and refund.
    // Time survives pause, replay and orientation changes, while Attach rebuilds only the visuals.
    internal sealed class PayoutFlight
    {
        sealed class Route
        {
            public int Seat, Amount, Pool;
            public Vector2 Origin;
            public bool Refund, Arrived;
            public float Start;
            public VisualElement[] Tokens;
            public VisualElement Tag;
        }

        struct OutgoingCard
        {
            public Paper Card;
            public CardSpot? Start;
            public bool HasFace, Dim;
        }

        readonly List<OutgoingCard> cards = new List<OutgoingCard>();
        readonly List<Route> routes = new List<Route>();
        readonly List<Rect> receipts = new List<Rect>();
        readonly int[] displayed;
        readonly Vector2[] targets;
        readonly Label[] balances;
        readonly string[] prefixes;
        // The five-second result hold is real time, independent of AI speed and fast-forward.
        const float HoldSeconds = RoomProtocol.HoldMs / 1000f;
        readonly float duration, travel, stagger, revealTime, closeTime, paidAt;
        readonly WinSound winSound;
        readonly bool showdown, replay, terminal, network;
        bool exposed, clearing;
        readonly VisualElement[] piles = new VisualElement[Practice.Maximum];
        readonly float[] poolArrival = new float[Practice.Maximum];
        bool winnerHeard;
        Vector2 source;
        float elapsed;
        VisualElement table;

        public bool Revealing => showdown && elapsed < revealTime;
        public WinnerDisplay Winners { get; }
        public bool FullyPaid => elapsed >= paidAt;
        public bool ReceivingReactions => !FullyPaid || SecondsLeft > 0;
        public bool Celebrate { get; private set; }
        public bool TableOver => terminal && FullyPaid;
        public bool Locked => !replay && !terminal && FullyPaid && !AwaitingServer;
        public bool AwaitingServer => network && elapsed >= duration;
        // Use the unrounded hold for late previews. The visible countdown is rounded up.
        public float HoldRemaining => Locked ? Mathf.Max(0, HoldSeconds - (elapsed - paidAt)) : 0;
        public int SecondsLeft => Mathf.CeilToInt(HoldRemaining);

        // Browser throttling and dropped frames should consume elapsed server
        // time, never grant a fresh hold on the recipient's machine.
        public float ServerDelta(int ageMs, int sinceStateMs) =>
            Mathf.Max(0, (ageMs + (float)sinceStateMs) * .001f - elapsed);

        static int TokenCount(int amount) => PayoutTiming.Tokens(amount);

        public PayoutFlight(TableView result, int speed, bool skipped, bool replay = false, bool online = false, bool watchNext = false)
        {
            int n = result.Seats.Length;
            Winners = new WinnerDisplay(result);
            targets = new Vector2[n];
            displayed = new int[n];
            balances = new Label[n];
            prefixes = new string[n];
            winSound = HandCue.Victory(result, replay);
            // A runout already turned the hands face up. Keep them in place through payout.
            showdown = result.NeedsShowdownFlip;
            this.replay = replay;
            network = online;
            terminal = !online && !replay && !watchNext && !result.CanDealAgain;

            // Use the same order and exact per-winner shares as the authority.
            // Taking two pots creates two routes with different origins.
            for (int i = 0; i < n; i++)
            {
                var player = result.Seats[i];
                displayed[i] = player.Chips - player.Award - player.Refund;
                if (player.Refund > 0) routes.Add(new Route { Seat = i, Amount = player.Refund, Refund = true, Pool = -1 });
            }
            for (int k = 0; k < result.Pots.Length; k++)
            {
                var pot = result.Pots[k];
                for (int j = 0; j < pot.Winners.Length; j++)
                    if (pot.Shares[j] > 0)
                        routes.Add(new Route { Seat = pot.Winners[j], Amount = pot.Shares[j], Pool = k });
            }

            float pace = skipped || speed == 2 ? .74f : speed == 0 ? 1.46f : 1;
            revealTime = .24f * pace;
            closeTime = PayoutTiming.Clear * pace;
            float hold = PayoutTiming.Reveal(showdown) * pace;
            travel = PayoutTiming.Flight * pace;
            stagger = PayoutTiming.Stagger * pace;
            float delay = PayoutTiming.Delay(routes.Count) * pace;
            for (int i = 0; i < routes.Count; i++)
            {
                Route route = routes[i];
                route.Start = hold + i * delay;
                float landing = Landing(route);
                if (!route.Refund) poolArrival[route.Pool] = Mathf.Max(poolArrival[route.Pool], landing);
                paidAt = Mathf.Max(paidAt, landing);
            }
            if (online || (!replay && !skipped && speed == 1)) paidAt = PayoutTiming.PaidMs(result) / 1000f;
            // Replays and finished tables keep their final faces until the user leaves.
            duration = replay || terminal ? paidAt : paidAt + HoldSeconds + closeTime;
        }

        float Landing(Route r) => r.Start + travel + (TokenCount(r.Amount) - 1) * stagger;

        // Reconnecting midway through the hold must not replay incoming chips or add five seconds.
        public void ResumeAt(int ageMs)
        {
            if (ageMs < 1) return;
            elapsed = Mathf.Min(duration, ageMs / 1000f);
            exposed = elapsed >= revealTime;
            foreach (var r in routes)
                if (!r.Arrived && elapsed >= Landing(r))
                {
                    displayed[r.Seat] += r.Amount;
                    r.Arrived = true;
                }
            if (Locked) Winners.Select((elapsed - paidAt) / HoldSeconds);
        }

        public void BeginLayout()
        {
            cards.Clear();
            System.Array.Clear(balances, 0, balances.Length);
            System.Array.Clear(piles, 0, piles.Length);
        }

        public void BindPile(int pool, VisualElement element) => piles[pool] = element;

        // Only seats entitled to show receive a face. The other active backs are just swept up.
        public void BindCard(VisualElement parent, CardSpot spot, int value, bool dim, CardSpot? start, CardTone tone)
        {
            cards.Add(new OutgoingCard
            {
                Card = new Paper(parent, spot, value, tone), HasFace = value != Cards.Hidden, Dim = dim,
                Start = showdown ? start : null
            });
        }

        public void Bind(int index, Label label, string prefix, Vector2 center)
        {
            targets[index] = center;
            balances[index] = label;
            prefixes[index] = prefix;
            ShowBalance(index);
        }

        void ShowBalance(int index)
        {
            if (balances[index] != null)
                balances[index].text = prefixes[index] + displayed[index].ToString("N0");
        }

        // Start with the old wager position. Try nearby free space when a split pot, the
        // player's cards or another seat occupies it. The seat balance always shows the award.
        Rect? ReceiptArea(TableSpots spots, int seat, float w, float h, float tw, float th)
        {
            var half = new Vector2(tw, th) / 2;
            for (int k = -1; k < 8; k++)
            {
                var pos = spots.Wagers[seat];
                if (k >= 0)
                {
                    float angle = k * Mathf.PI / 4;
                    var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                    pos = targets[seat] + dir * (spots.Radii[seat] + 8) + Vector2.Scale(dir, half);
                }
                var box = new Rect(pos - half, half * 2);
                if (box.xMin < 0 || box.yMin < 0 || box.xMax > w || box.yMax > h ||
                    spots.OverlapsExtraSeat(box) || box.Overlaps(spots.HandLabel) ||
                    box.Overlaps(spots.PotLabel) || box.Overlaps(spots.PoolBounds) ||
                    box.Overlaps(spots.Holes[0].Bounds) || box.Overlaps(spots.Holes[1].Bounds)) continue;
                bool blocked = false;
                foreach (var card in spots.Board) if (box.Overlaps(card.Bounds)) blocked = true;
                foreach (var prior in receipts) if (box.Overlaps(prior)) blocked = true;
                for (int i = 0; i < targets.Length; i++)
                {
                    if (spots.Absent[i]) continue;
                    if (box.Overlaps(spots.Exposed[i])) blocked = true;
                    var p = targets[i];
                    var closest = new Vector2(Mathf.Clamp(p.x, box.xMin, box.xMax), Mathf.Clamp(p.y, box.yMin, box.yMax));
                    if ((p - closest).magnitude < spots.Radii[i] + 5) blocked = true;
                }
                if (!blocked) return box;
            }
            return null;
        }

        public void Attach(VisualElement field, TableSpots spots, float width, float height, bool small)
        {
            table = field;
            source = spots.Pot;
            receipts.Clear();
            foreach (var route in routes)
            {
                route.Tag = null;
                route.Origin = route.Refund ? spots.Pot : spots.Pools[route.Pool];
                // Keep the ledger payout, but never pay visually into a reused seat.
                if (FullyPaid || spots.Absent[route.Seat])
                {
                    route.Tokens = System.Array.Empty<VisualElement>();
                    continue;
                }
                int count = TokenCount(route.Amount);
                route.Tokens = new VisualElement[count];
                for (int k = 0; k < count; k++)
                {
                    Color face = route.Refund ? Hex(0x43A595) :
                        k % 3 == 1 ? Hex(0xDA6449) : Hex(0xE5AD4C);
                    route.Tokens[k] = FlyingChip(table, spots.ChipSize, face);
                }
                // Only a return needs a transfer label. Winners get their actual net result after payout.
                if (!route.Refund) continue;
                string amount = route.Amount.ToString("N0");
                float size = small ? 13 : 17, th = small ? 22 : 28;
                float tw = 14 + size * (2.3f + .62f * amount.Length);
                var area = ReceiptArea(spots, route.Seat, width, height, tw, th);
                if (!area.HasValue) continue;
                receipts.Add(area.Value);
                var tag = Text(table, "退回 " + amount,
                    area.Value.x, area.Value.y, tw, th, size, Mint, TextAnchor.MiddleCenter, true);
                tag.style.backgroundColor = Hex(0x0B3026);
                Round(tag, th / 2);
                route.Tag = tag;
            }
            Render();
        }

        public bool Advance(float dt, TableAudio sound)
        {
            if (elapsed >= duration) return Locked;
            bool paid = FullyPaid;
            // Start the hold at the first fully credited frame, even after a long frame.
            elapsed = Mathf.Min(paid ? duration : paidAt, elapsed + dt);
            if (Locked) Winners.Select((elapsed - paidAt) / HoldSeconds);
            if (paid && SecondsLeft > 0) return false;
            if (showdown && !exposed)
            {
                sound.Showdown();
                exposed = true;
            }
            if (Locked && !clearing && SecondsLeft == 0)
            {
                sound.ClearBoard();
                clearing = true;
            }
            foreach (var route in routes)
            {
                if (route.Arrived || elapsed < Landing(route)) continue;
                route.Arrived = true;
                displayed[route.Seat] += route.Amount;
                ShowBalance(route.Seat);
                // Several pots can arrive in turn. Play the local victory cue only once.
                var cue = route.Seat == 0 && !route.Refund && !winnerHeard ? winSound : WinSound.None;
                if (cue != WinSound.None) winnerHeard = true;
                if (cue == WinSound.Applause) Celebrate = true;
                sound.Receipt(route.Refund, cue);
            }
            Render();
            return Locked && elapsed >= duration;
        }

        void RenderCards()
        {
            float reveal = Mathf.SmoothStep(0, 1, elapsed / revealTime);
            float close = Locked || AwaitingServer ? Mathf.Clamp01(1 - (duration - elapsed) / closeTime) : 0;
            foreach (var item in cards)
            {
                var target = item.Card.Spot;
                var start = item.Start ?? target;
                float u = Mathf.SmoothStep(0, 1, close);
                float face = item.HasFace ? (item.Start.HasValue ? reveal : 1) * (1 - Mathf.Min(1, u * 1.8f)) : 0;
                float size = Mathf.Lerp(start.Width / target.Width, 1, reveal) * (1 - u * .26f);
                float angle = Mathf.Lerp(start.Angle, target.Angle, reveal) - 8 * u;
                var p = Vector2.Lerp(start.Center, target.Center, reveal);
                float alpha = (item.Dim ? .52f : 1) * (1 - Mathf.InverseLerp(.43f, .98f, u));
                item.Card.Pose(Vector2.Lerp(p, source, .20f * u), angle, face,
                    Mathf.Sin(face * Mathf.PI) * .70f, size, alpha);
            }
        }

        void Render()
        {
            if (table == null) return;
            RenderCards();
            for (int k = 0; k < piles.Length; k++)
                if (piles[k] != null && elapsed >= poolArrival[k])
                    piles[k].style.display = DisplayStyle.None;
            foreach (var route in routes)
            {
                float t = elapsed - route.Start;
                Vector2 to = targets[route.Seat];
                Vector2 sideways = Vector2.Perpendicular(to - route.Origin).normalized;
                for (int k = 0; k < route.Tokens.Length; k++)
                {
                    var token = route.Tokens[k];
                    float p = (t - k * stagger) / travel;
                    if (p <= 0 || p >= 1)
                    {
                        token.style.opacity = 0f;
                        continue;
                    }
                    float factor = p * p * (3 - 2 * p);
                    float arc = Mathf.Sin(p * Mathf.PI);
                    Vector2 pos = Vector2.Lerp(route.Origin, to, factor) +
                        sideways * (arc * (k % 2 == 0 ? 6 : -4)) + Vector2.down * (arc * 4);
                    token.style.translate = new Translate(pos.x, pos.y);
                    token.style.opacity = Mathf.Clamp01(Mathf.Min(p, 1 - p) * 8);
                }
                if (route.Tag != null)
                    route.Tag.style.opacity = Mathf.Clamp01((t / travel - .93f) * 7) *
                                              (Locked ? Mathf.Clamp01((duration - elapsed) / .15f) : 1f);
            }
        }
    }
}
