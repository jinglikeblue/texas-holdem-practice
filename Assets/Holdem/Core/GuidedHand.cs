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
            var river = hand.ViewFor(0);
            Act(hand, 0, Move.Check);
            Advance(hand);
            var result = hand.ViewFor(0);
            return new[] { preflop, preflop, flop, turn, river, result, result };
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
