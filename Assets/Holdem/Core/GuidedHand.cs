using System;

namespace Holdem
{
    // A reproducible three-player lesson. Use the real rule engine so legal moves,
    // card visibility, blind payments and the final net never diverge from play.
    public static class GuidedHand
    {
        public static TableView[] Deal()
        {
            // Small blind, big blind, dealer (you), twice. Each street starts with a burn.
            int[] first = { 16, 51, 12, 32, 10, 50, 1, 25, 31, 0, 2, 37, 3, 41 };
            var deck = new int[52];
            Array.Copy(first, deck, first.Length);
            int next = first.Length;
            for (int id = 0; id < deck.Length; id++)
                if (Array.IndexOf(first, id) < 0) deck[next++] = id;
            var hand = new Hand(new[] { Hand.BuyIn, Hand.BuyIn, Hand.BuyIn }, 0, deck);
            var preflop = hand.ViewFor(0);
            Act(hand, 0, Move.Call);
            Act(hand, 1, Move.Fold);
            Act(hand, 2, Move.Check);

            Advance(hand);
            Act(hand, 2, Move.Check);
            var flop = hand.ViewFor(0);
            Act(hand, 0, Move.Check);
            Advance(hand);
            Act(hand, 2, Move.Bet, 20);
            var turn = hand.ViewFor(0);
            Act(hand, 0, Move.Raise, 40);
            Act(hand, 2, Move.Call);
            Advance(hand);
            Act(hand, 2, Move.Check);
            // River checks happen automatically. The player only follows
            // three actions before seeing the settled fourth frame.
            Act(hand, 0, Move.Check);
            Advance(hand);
            var result = hand.ViewFor(0);
            return new[] { preflop, flop, turn, result };
        }

        // Independent teaching examples. Cards are in the same ids as live
        // hands. Select and order the best five through the actual evaluator.
        public sealed class TripsExample
        {
            public readonly int[] Board, Mine, Other, MyFive, TheirFive;
            public readonly int Difference;

            public TripsExample(int[] board, int[] me, int[] other)
            {
                Board = board;
                Mine = me;
                Other = other;
                MyFive = Evaluator.BestFive(me[0], me[1], board);
                TheirFive = Evaluator.BestFive(other[0], other[1], board);
                Difference = -1;
                for (int i = 0; i < 5; i++)
                    if (Cards.Rank(MyFive[i]) != Cards.Rank(TheirFive[i])) { Difference = i; break; }
            }

            public bool Highlight(int column) => Difference < 0 || (Difference == 0 ? column < 3 : Difference == column);
        }

        public static TripsExample Trips(int example)
        {
            switch (example)
            {
                case 0: return new TripsExample(new[] { 6, 18, 38, 41, 26 }, new[] { 19, 32 }, new[] { 5, 44 });
                case 1: return new TripsExample(new[] { 6, 19, 32, 42, 26 }, new[] { 12, 46 }, new[] { 24, 49 });
                case 2: return new TripsExample(new[] { 6, 19, 32, 51, 26 }, new[] { 11, 42 }, new[] { 23, 48 });
                case 3: return new TripsExample(new[] { 6, 19, 32, 51, 37 }, new[] { 9, 42 }, new[] { 23, 43 });
                default: throw new ArgumentOutOfRangeException(nameof(example));
            }
        }

        static void Act(Hand hand, int seat, Move move, int target = 0)
        {
            if (!hand.Act(seat, new Decision(move, target)))
                throw new InvalidOperationException("Invalid guided action " + move);
        }

        static void Advance(Hand hand)
        {
            if (!hand.Advance()) throw new InvalidOperationException("Unfinished guided betting round");
        }
    }
}
