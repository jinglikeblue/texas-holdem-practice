using System.Collections.Generic;
using UnityEngine;

namespace Holdem
{
    // Pre-rendered clips work offline. Separate sources prevent chip sounds from cutting off speech.
    public sealed class TableAudio
    {
        readonly AudioSource effects, voice;
        readonly PracticeOptions options;
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        float lastReceipt = -1;

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        static extern void HoldemGameAudio(int enabled);
#endif

        public TableAudio(AudioSource output, PracticeOptions settings)
        {
            options = settings;
            effects = output;
            voice = output.gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = effects.spatialBlend = 0;
            foreach (string group in new[] { "Jade", "Pine", "Table" })
                foreach (var clip in Resources.LoadAll<AudioClip>("Audio/" + group))
                    clips[group + "/" + clip.name] = clip;
            ApplySettings();
        }

        // A user mute releases the media session. Ordinary stops between
        // hands must leave it alone so the next short cue uses the same route.
        public void ApplySettings()
        {
            Stop();
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemGameAudio(options.Sound && (options.EffectLevel > 0 || options.VoiceLevel > 0) ? 1 : 0);
#endif
        }

        public void Stop()
        {
            voice.Stop();
            effects.Stop();
            lastReceipt = -1;
        }

        public void Release()
        {
            Stop();
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemGameAudio(0);
#endif
            Object.Destroy(voice);
        }

        void Fx(string key, float volume)
        {
            if (options.Sound && options.EffectLevel > 0 && clips.TryGetValue("Table/" + key, out var clip))
            {
                float duck = voice.isPlaying ? .76f : 1f;
                effects.PlayOneShot(clip, volume * duck * options.EffectLevel / 100f);
            }
        }

        // Return the length of the actual line. Only computer delays use it, never human time limits.
        public float Cue(HandCue cue, bool yourTurn = false)
        {
            if (!options.Sound) return 0;
            // Blinds are already down. Voluntary bets get a slide now and a contact on landing.
            if (cue.Deal && cue.Chips != ChipSound.None) Fx(cue.Chips.ToString(), .40f);
            else if (cue.Chips != ChipSound.None) Fx("Slide", .22f);
            if (cue.Voice == Announcement.Check) Fx("Check", .29f);
            if (cue.Voice == Announcement.Fold) Fx("Fold", .32f);
            if (yourTurn) PlayerTurn();
            if (cue.Voice == Announcement.None || options.VoiceLevel == 0) return 0;
            string key = ((cue.VoiceSlot & 1) == 0 ? "Pine/" : "Jade/") + cue.Voice;
            if (!clips.TryGetValue(key, out var clip)) return 0;
            // A human can act immediately. Replace the prior syllable rather than queueing old actions.
            voice.Stop();
            voice.pitch = (options.Pace == 2 ? 1.11f : 1f) * (1 + ((cue.VoiceSlot / 2) % 3 - 1) * .027f);
            voice.volume = .74f * options.VoiceLevel / 100f;
            voice.clip = clip;
            voice.Play();
            return clip.length / voice.pitch;
        }

        // Animation milestones fire these once. Rebuilding the table cannot replay a sound.
        public void PlayerTurn() => Fx("Turn", .095f);
        public void PitchCard(int beat) => Fx((beat & 1) == 0 ? "PitchA" : "PitchB", .16f);
        public void TurnCard(bool quick) => Fx("Flip", quick ? .22f : .35f);
        public void Spread(bool quick) => Fx("Deal", quick ? .19f : .30f);
        public void Showdown() => Fx("Flip", .31f);
        public void ClearBoard() => Fx("Clear", .26f);
        public void Place(ChipSound chips) => Fx(chips.ToString(), chips == ChipSound.Push ? .53f : .47f);
        public void Gather() => Fx("Gather", .46f);

        public void Receipt(bool refund, WinSound victory)
        {
            // Closely spaced split-pot awards share a clatter instead of summing nine loud clips.
            float now = Time.unscaledTime;
            if (now - lastReceipt >= .19f)
            {
                Fx(refund ? "Return" : "Sweep", .53f);
                lastReceipt = now;
            }
            if (victory == WinSound.Applause) Fx("Applause", .44f);
            else if (victory == WinSound.Win) Fx("Win", .105f);
        }

        public void Preview(bool allIn)
        {
            Stop();
            var chips = allIn ? ChipSound.Push : ChipSound.Stack;
            Cue(new HandCue(allIn ? 1 : 0, allIn ? Announcement.Shove : Announcement.Call, chips));
            Place(chips);
        }
    }
}
