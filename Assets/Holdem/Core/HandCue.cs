namespace Holdem
{
    public enum Announcement { None, Call, Raise, Bet, Check, Fold, Shove }
    public enum ChipSound { None, Blinds, Small, Stack, Push, Sweep, Return }
    public enum WinSound { None, Win, Applause }

    // A cue describes a committed transition. Opening an amount panel or repainting cannot spend chips.
    public readonly struct HandCue
    {
        public readonly int Speaker, VoiceSlot;
        public readonly Announcement Voice;
        public readonly ChipSound Chips;
        public const int RevealMs = 320;
        public const int SweepMs = 420;
        public readonly bool Deal, Reveal;

        // One presentation clock for the service, solo practice and the
        // receiving client. AI thinking time is independent of card travel.
        public int MotionMs(TableView after) =>
            Reveal ? RevealMs : Deal ? (after.Board.Length == 0 ? 570 + 45 * after.Seats.Length :
                after.Board.Length == 3 ? 610 : 365) : Voice == Announcement.Fold ? 260 :
            Chips == ChipSound.Push ? 310 : Chips == ChipSound.None ? 0 : 235;

        public int AdvanceMs(TableView after) => System.Math.Max(MotionMs(after), Deal ? 0 : 550) +
            (after.CollectBets ? SweepMs + 30 : 200);

        public HandCue(int speaker, Announcement voice, ChipSound chips, bool deal = false, int voiceSlot = -1, bool reveal = false)
        {
            Speaker = speaker;
            VoiceSlot = voiceSlot < 0 ? speaker : voiceSlot;
            Voice = voice;
            Chips = chips;
            Deal = deal;
            Reveal = reveal;
        }

        public const int LargeWinBlinds = 30;

        // Seat zero is always the local player. Subtract awards and refunds to recover
        // their stack just before payout, even if the final bet was on an earlier street.
        public static WinSound Victory(TableView result, bool replay = false)
        {
            if (!result.Settled || result.Spectating) return WinSound.None;
            var me = result.Seats[0];
            if (me.Folded || me.Award <= 0 || me.Net <= 0) return WinSound.None;
            bool allIn = me.Paid > 0 && me.Chips - me.Award - me.Refund == 0;
            return !replay && (allIn || me.Net >= LargeWinBlinds * result.BigBlind)
                ? WinSound.Applause : WinSound.Win;
        }

        public static HandCue From(TableView before, TableView after)
        {
            if (before == after || after == null) return default;
            if (before == null || before.Settled)
                return new HandCue(-1, Announcement.None, ChipSound.Blinds, true);
            // Receipts are sounded on arrival, not on the first frame of settlement.
            if (after.Settled) return default;
            if (after.AllInRevealed && !before.AllInRevealed)
                return new HandCue(-1, Announcement.None, ChipSound.None, reveal:true);
            // An explicit departure can come from a different seat than the actor.
            for (int i = 0; i < after.Seats.Length; i++)
                if (after.Seats[i].Folded && !before.Seats[i].Folded)
                    return new HandCue(i, Announcement.Fold, ChipSound.None, voiceSlot:before.StartingSeat(i));
            if (before.Actor < 0)
                return new HandCue(-1, Announcement.None, ChipSound.None, before.Board.Length < after.Board.Length);

            int actor = before.Actor;
            var seat = after.Seats[actor];
            int spent = before.Seats[actor].Chips - seat.Chips;
            if (spent > 0 && seat.Chips == 0)
                return new HandCue(actor, Announcement.Shove, ChipSound.Push, voiceSlot:before.StartingSeat(actor));

            var chips = spent <= 0 ? ChipSound.None :
                spent <= after.BigBlind * 2 ? ChipSound.Small : spent < after.BigBlind * 15 ? ChipSound.Stack : ChipSound.Push;
            Announcement line;
            switch (seat.LastMove)
            {
                case Move.Call: line = Announcement.Call; break;
                case Move.Raise: line = Announcement.Raise; break;
                case Move.Bet: line = Announcement.Bet; break;
                case Move.Check: line = Announcement.Check; break;
                default: line = Announcement.None; break;
            }
            return new HandCue(actor, line, chips, voiceSlot:before.StartingSeat(actor));
        }
    }
}
