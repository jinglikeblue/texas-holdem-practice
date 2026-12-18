namespace Holdem
{
    public enum Announcement { None, Call, Raise, Bet, Check, Fold, Shove }
    public enum ChipSound { None, Blinds, Small, Stack, Push, Sweep, Return }

    // A cue describes a committed transition. Opening an amount panel or repainting cannot spend chips.
    public readonly struct HandCue
    {
        public readonly int Speaker, VoiceSlot;
        public readonly Announcement Voice;
        public readonly ChipSound Chips;
        public readonly bool Deal;

        public HandCue(int speaker, Announcement voice, ChipSound chips, bool deal = false, int voiceSlot = -1)
        {
            Speaker = speaker;
            VoiceSlot = voiceSlot < 0 ? speaker : voiceSlot;
            Voice = voice;
            Chips = chips;
            Deal = deal;
        }

        public static HandCue From(TableView before, TableView after)
        {
            if (before == after || after == null) return default;
            if (before == null || before.Settled)
                return new HandCue(-1, Announcement.None, ChipSound.Blinds, true);
            // Receipts are sounded on arrival, not on the first frame of settlement.
            if (after.Settled) return default;
            if (before.Actor < 0)
                return new HandCue(-1, Announcement.None, ChipSound.None, before.Board.Length < after.Board.Length);

            int actor = before.Actor;
            var seat = after.Seats[actor];
            int spent = before.Seats[actor].Chips - seat.Chips;
            if (spent > 0 && seat.Chips == 0)
                return new HandCue(actor, Announcement.Shove, ChipSound.Push, voiceSlot:before.StartingSeat(actor));

            var chips = spent <= 0 ? ChipSound.None :
                spent <= Hand.BigBlind * 2 ? ChipSound.Small : spent < Hand.BigBlind * 15 ? ChipSound.Stack : ChipSound.Push;
            Announcement line;
            switch (seat.LastMove)
            {
                case Move.Call: line = Announcement.Call; break;
                case Move.Raise: line = Announcement.Raise; break;
                case Move.Bet: line = Announcement.Bet; break;
                case Move.Check: line = Announcement.Check; break;
                case Move.Fold: line = Announcement.Fold; break;
                default: line = Announcement.None; break;
            }
            return new HandCue(actor, line, chips, voiceSlot:before.StartingSeat(actor));
        }
    }
}
