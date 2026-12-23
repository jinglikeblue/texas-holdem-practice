using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Logical coordinates, rebuilt by the table on resize. Motion objects keep their own clocks.
    internal sealed class TableSpots
    {
        public readonly Vector2[] Centers = new Vector2[Practice.Maximum];
        public readonly float[] Radii = new float[Practice.Maximum];
        public readonly Vector2[] Wagers = new Vector2[Practice.Maximum];
        public readonly Vector2[] Bets = new Vector2[Practice.Maximum];
        public readonly CardSpot[] Holes = new CardSpot[Practice.Maximum * 2];
        public readonly CardSpot[] Board = new CardSpot[5];
        public readonly Vector2[] Pools = new Vector2[Practice.Maximum];
        public readonly Rect[] Exposed = new Rect[Practice.Maximum];
        public readonly Rect[] Results = new Rect[Practice.Maximum];
        // Hand indices stay stable even when a physical seat gets a new occupant.
        public readonly bool[] Absent = new bool[Practice.Maximum];
        public readonly System.Collections.Generic.List<Rect> ExtraSeats =
            new System.Collections.Generic.List<Rect>(Practice.Maximum);

        public bool OverlapsExtraSeat(Rect rect)
        {
            foreach (var reserved in ExtraSeats)
                if (rect.Overlaps(reserved)) return true;
            return false;
        }
        public Rect PoolBounds;
        public PotLayer[] Layers;
        public Vector2 Deck, Pot;
        public Rect PotLabel, HandLabel, HeroResult;
        public int Count;
        public float ChipSize;
    }

    internal readonly struct CardSpot
    {
        public readonly Vector2 Center;
        public readonly float Width, Angle;
        public CardSpot(float left, float top, float width, float angle = 0)
        {
            Center = new Vector2(left + width * .5f, top + width * .68f);
            Width = width;
            Angle = angle;
        }

        public VisualElement Draw(VisualElement table, int value, CardTone tone = CardTone.Normal) =>
            Card(table, value, Center.x - Width * .5f, Center.y - Width * .68f, Width, Angle, tone);

        public Rect Bounds => new Rect(Center.x - Width * .5f, Center.y - Width * .68f,
            Width, Width * 1.36f);
    }

    // A two-sided card with an independent contact shadow. Only the visible side draws its rank.
    internal sealed class Paper
    {
        readonly VisualElement body, shadow, face, back;
        readonly float width;
        public readonly CardSpot Spot;

        public Paper(VisualElement table, CardSpot target, int card, CardTone tone = CardTone.Normal)
        {
            Spot = target;
            width = target.Width;
            float height = width * 1.36f;
            shadow = Layer(table, width, height);
            shadow.style.backgroundColor = new Color(.008f, .045f, .035f, .34f);
            Round(shadow, width * .105f);
            body = Layer(table, width, height);
            back = Card(body, Cards.Hidden, 0, 0, width);
            if (card >= 0) face = Card(body, card, 0, 0, width, tone:tone);
        }

        static VisualElement Layer(VisualElement table, float w, float h) =>
            At(table, new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform },
                -w / 2, -h / 2, w, h);

        // flip=0 is the back, flip=1 the face. The projected width vanishes at the halfway point.
        public void Pose(Vector2 center, float angle, float flip, float lift, float size = 1, float opacity = 1)
        {
            var rotation = new Rotate(new Angle(angle, AngleUnit.Degree));
            float projection = Mathf.Max(.024f, Mathf.Abs(Mathf.Cos(flip * Mathf.PI)));
            var scale = new Scale(new Vector3(projection * size, size, 1));
            body.style.translate = new Translate(center.x, center.y - lift * width * .11f);
            shadow.style.translate = new Translate(center.x + width * .025f * lift, center.y + width * (.025f + lift * .08f));
            body.style.rotate = shadow.style.rotate = rotation;
            body.style.scale = shadow.style.scale = scale;
            body.style.opacity = Mathf.Clamp01(opacity);
            shadow.style.opacity = Mathf.Clamp01(opacity * (1 - lift * .42f));
            if (face == null) return;
            face.style.opacity = flip >= .5f ? 1f : 0f;
            back.style.opacity = flip >= .5f ? 0f : 1f;
        }
    }

    // Only one short transition is active for a particular step. Presentation never advances the deck.
    internal sealed class TableMotion
    {
        readonly TableView view;
        readonly HandCue cue;
        readonly float duration;
        readonly int first;
        readonly bool quick;
        float elapsed;
        bool released, landed;
        bool coverPocket;
        int lastPitch = -1;
        TableSpots spots;
        Paper[] paper;
        VisualElement[] tokens;
        VisualElement balanceTag;
        readonly VisualElement[] blindTags;

        public bool IsDeal => cue.Deal;
        public bool RevealsHands => cue.Reveal;
        public float Duration => duration;
        public bool Opening => IsDeal && first == -1;
        public int Bettor => cue.Deal || cue.Chips == ChipSound.None ? -1 : cue.Speaker;
        public int Folding => cue.Voice == Announcement.Fold ? cue.Speaker : -1;
        public bool DrawsBoard(int slot) => IsDeal && !Opening && slot >= first && slot < view.Board.Length;
        public bool MovesWager(int i) => Opening ? i == view.Small || i == view.Big : Bettor == i;

        public static TableMotion Create(TableView after, HandCue transition, int pace, bool quick)
        {
            if (transition.Deal || transition.Reveal ||
                (!quick && (transition.Chips != ChipSound.None || transition.Voice == Announcement.Fold)))
                return new TableMotion(after, transition, pace, quick);
            return null;
        }

        TableMotion(TableView after, HandCue transition, int pace, bool skip)
        {
            view = after;
            cue = transition;
            quick = skip;
            first = after.Board.Length == 0 ? -1 : after.Board.Length == 3 ? 0 : after.Board.Length - 1;
            float speed = skip ? .48f : pace == 0 ? 1.20f : pace == 2 ? .73f : 1f;
            duration = cue.MotionMs(after) * .001f * speed;
            if (RevealsHands) paper = new Paper[view.Seats.Length * 2];
            else if (Opening) blindTags = new VisualElement[2];
        }

        public void BindTag(int index, VisualElement label)
        {
            if (Opening && MovesWager(index)) blindTags[index == view.Small ? 0 : 1] = label;
            else if (Bettor == index) balanceTag = label;
        }

        // Only the opponent faces drawn by SeatDisc participate. The local pair stays put.
        public void BindReveal(VisualElement table, int slot, CardSpot face, int value)
        {
            paper[slot] = new Paper(table, face, value);
        }

        public void Attach(VisualElement table, VisualElement chipLayer, TableSpots layout, bool hidePocket)
        {
            spots = layout;
            coverPocket = hidePocket;
            if (SourceGone) return;
            if (RevealsHands)
            {
                Render(Progress);
                return;
            }
            if (Opening)
            {
                // Post the two blinds during the first lap without delaying the deal.
                tokens = new VisualElement[2];
                for (int i = 0; i < 2; i++) tokens[i] = FlyingChip(chipLayer, spots.ChipSize, BetColor(view.BigBlind));
                int n = view.Seats.Length;
                paper = new Paper[n * 2];
                // Emit one card per seat starting left of the button, then the second lap.
                for (int k = 0; k < paper.Length; k++)
                {
                    int i = (view.Button + 1 + k) % n;
                    if (spots.Absent[i]) continue;
                    int lap = k / n;
                    int value = i == 0 && !coverPocket ? (lap == 0 ? view.Seats[0].First : view.Seats[0].Second) : Cards.Hidden;
                    paper[k] = new Paper(table, spots.Holes[2 * i + lap], value);
                }
            }
            else if (IsDeal)
            {
                paper = new Paper[view.Board.Length - first];
                for (int k = 0; k < paper.Length; k++)
                    paper[k] = new Paper(table, spots.Board[first + k], view.Board[first + k]);
            }
            else if (Folding >= 0)
            {
                paper = new Paper[2];
                for (int k = 0; k < 2; k++)
                {
                    var previous = spots.Holes[2 * Folding + k];
                    int value = coverPocket ? Cards.Hidden : k == 0 ? view.Seats[Folding].First : view.Seats[Folding].Second;
                    paper[k] = new Paper(table, previous, value);
                }
            }
            else
            {
                tokens = new VisualElement[cue.Chips == ChipSound.Push ? 4 : cue.Chips == ChipSound.Stack ? 3 : 2];
                for (int k = 0; k < tokens.Length; k++)
                {
                    var tint = k == 0 ? BetColor(view.Seats[Bettor].Round) : k % 2 == 0 ? Hex(0xD96958) : Hex(0xE4B44E);
                    tokens[k] = FlyingChip(chipLayer, spots.ChipSize, tint);
                }
            }
            Render(Progress);
        }

        float Progress => Mathf.Clamp01(elapsed / duration);

        public bool Advance(float dt, TableAudio audio)
        {
            elapsed += dt;
            float t = Progress;
            if (Opening && t <= .84f)
            {
                // Group adjacent deals at large tables so simultaneous pitches cannot overload the mix.
                int beat = Mathf.FloorToInt(t * Mathf.Min(10, view.Seats.Length * 2) / .84f);
                if (beat != lastPitch)
                {
                    audio.PitchCard(beat);
                    lastPitch = beat;
                }
            }
            if (!released && t >= (Opening ? .77f : .08f))
            {
                released = true;
                if (RevealsHands) audio.Showdown();
                else if (IsDeal) audio.TurnCard(quick);
            }
            if (!landed && t >= (IsDeal ? .51f : .58f))
            {
                landed = true;
                if (Bettor >= 0) audio.Place(cue.Chips);
                else if (IsDeal && !Opening && first == 0) audio.Spread(quick);
            }
            Render(t);
            return t >= 1;
        }

        static float Ease(float t) => t * t * (3f - 2f * t);
        static float Out(float t) => 1 - (1 - t) * (1 - t) * (1 - t);

        bool SourceGone => (Folding >= 0 && spots.Absent[Folding]) || (Bettor >= 0 && spots.Absent[Bettor]);

        void Render(float t)
        {
            if (spots == null || SourceGone) return;
            if (RevealsHands) TurnHands(t);
            else if (Opening) Pitch(t);
            else if (IsDeal) Uncover(t);
            else if (Folding >= 0) Muck(t);
            else Push(t);
        }

        void TurnHands(float t)
        {
            float u = Ease(t);
            for (int slot = view.Spectating ? 0 : 2; slot < paper.Length; slot++)
            {
                var card = paper[slot];
                if (card == null || spots.Absent[slot / 2]) continue;
                var back = spots.Holes[slot];
                var face = card.Spot;
                card.Pose(Vector2.Lerp(back.Center, face.Center, u), Mathf.Lerp(back.Angle, face.Angle, u),
                    u, Mathf.Sin(u * Mathf.PI) * .7f, Mathf.Lerp(back.Width / face.Width, 1, u));
            }
        }

        void Pitch(float t)
        {
            for (int i = 0; i < 2; i++)
            {
                int seat = i == 0 ? view.Small : view.Big;
                if (spots.Absent[seat]) { tokens[i].style.opacity = 0; continue; }
                float u = Mathf.Clamp01((t - i * .057f) / .19f);
                var p = Vector2.Lerp(spots.Centers[seat], spots.Bets[seat], .36f + .64f * Ease(u));
                tokens[i].style.translate = new Translate(p.x, p.y);
                tokens[i].style.opacity = Mathf.Clamp01(u * 5);
                if (blindTags[i] != null) blindTags[i].style.opacity = Mathf.InverseLerp(.75f, 1, u);
            }
            for (int k = 0; k < paper.Length; k++)
            {
                var c = paper[k];
                if (c == null) continue;
                var spot = c.Spot;
                float u = Mathf.Clamp01((t - .61f * k / (paper.Length - 1)) / .23f);
                float flight = 1 - Out(u);
                float flip = Ease(Mathf.InverseLerp(.76f, .99f, t));
                float lift = Mathf.Sin(u * Mathf.PI);
                Vector2 p = Vector2.Lerp(spot.Center, spots.Deck, flight);
                p.x += lift * spot.Width * .36f;
                bool player = !coverPocket && (view.Button + 1 + k) % view.Seats.Length == 0;
                c.Pose(p, spot.Angle - 18 * flight, player ? flip : 0,
                    lift, Mathf.Lerp(Mathf.Clamp(23 / spot.Width, .4f, 1.35f), 1, u), Mathf.Clamp01(u * 7));
            }
        }

        void Uncover(float t)
        {
            // Flip the packet at the first flop position, then slide the top two cards to the right.
            // On turn and river only the arriving card travels; the existing board stays still.
            bool flop = first == 0;
            float entry = Out(Mathf.InverseLerp(0, flop ? .46f : .77f, t));
            float flip = Ease(Mathf.InverseLerp(.09f, flop ? .435f : .78f, t));
            float fan = Ease(Mathf.InverseLerp(.425f, .965f, t));
            var start = paper[0].Spot.Center;
            for (int i = 0; i < paper.Length; i++)
            {
                var c = paper[i];
                float w = c.Spot.Width;
                Vector2 flat = Vector2.Lerp(start, c.Spot.Center, fan);
                Vector2 offset = new Vector2(-w * (flop ? .24f : .76f), w * (flop ? .70f : -.65f));
                Vector2 position = flat + offset * (1 - entry);
                position.x += i * w * .045f * (1 - fan);
                float lift = Mathf.Sin(flip * Mathf.PI) + .17f * Mathf.Sin(fan * Mathf.PI);
                c.Pose(position, -12 * (1 - entry) + (i - 1) * 2.5f * (1 - fan), flip, lift,
                    .86f + .14f * entry, Mathf.Clamp01(t * 10));
            }
        }

        void Muck(float t)
        {
            for (int i = 0; i < 2; i++)
            {
                var c = paper[i];
                float u = Ease(Mathf.Clamp01((t - i * .04f) / .96f));
                Vector2 p = Vector2.Lerp(c.Spot.Center, spots.Deck, u * .63f);
                c.Pose(p, c.Spot.Angle - 20 * u, Folding == 0 && !coverPocket ? Mathf.Clamp01(1 - u * 3) : 0,
                    .24f, 1 - .48f * u, 1 - Mathf.SmoothStep(0, 1, u));
            }
        }

        void Push(float t)
        {
            if (balanceTag != null) balanceTag.style.opacity = Mathf.InverseLerp(.62f, .93f, t);
            var from = spots.Centers[Bettor];
            var delta = spots.Bets[Bettor] - from;
            var cross = Vector2.Perpendicular(delta).normalized;
            for (int k = 0; k < tokens.Length; k++)
            {
                float p = Mathf.Clamp01((t - k * .055f) / .81f);
                float arc = Mathf.Sin(p * Mathf.PI);
                Vector2 position = from + delta * (.35f + .65f * Ease(p)) + cross * arc * (k - 1) * 4;
                position.y -= 4 * arc;
                tokens[k].style.translate = new Translate(position.x, position.y);
                tokens[k].style.opacity = Mathf.Clamp01(p * 6) * (k == 0 ? 1 : Mathf.Clamp01((1 - p) * 6));
            }
        }
    }
}
