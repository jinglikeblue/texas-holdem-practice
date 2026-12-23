using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Holdem
{
    [Serializable]
    public sealed class PracticeOptions
    {
        public int Count = 4;
        public int Pace = 1;
        public bool Hints = true;
        public bool Sound = true;
        // Existing profiles receive turn reminders without changing their sound settings.
        public bool DisableTurnAlerts;
        // Keep the old key for both practice and online tables. False keeps private cards covered.
        public bool ShowOnlineCards;
        // Existing installations share the bundled web player unless the user opts out.
        public bool DisableWebShare;
        // Earlier versions also stored ManualNickname=false for accepted suggestions.
        // A valid saved name is sufficient, including profiles from those versions.
        public string LastNickname = "";
        public bool HasNickname => RoomProtocol.ValidName(LastNickname);
        public bool ReduceMotion;
        public int VoiceLevel = 85;
        public int EffectLevel = 72;
    }

    // Only keep summaries resident. Replays are read one hand at a time on demand.
    [Serializable]
    public sealed class HandSummary
    {
        public long Key;
        public string Time;
        public string RoomHand;
        public int Number, Count, First, Second, Net, MarkCount;
        [NonSerialized] internal HandRecord Transient;

        public HandSummary(long key, HandRecord record)
        {
            Key = key;
            Time = record.Time;
            RoomHand = record.RoomHand;
            Number = record.Number;
            Count = record.Last.Seats.Length;
            var me = record.Last.Seats[0];
            First = me.First;
            Second = me.Second;
            Net = me.Net;
            MarkCount = record.Marks.Count;
        }
    }

    public sealed class PracticeStorage
    {
        readonly string folder, optionsPath, indexPath;
        long newest;
        HandRecord lastSaved;
        readonly List<HandSummary> history = new List<HandSummary>();
        public IReadOnlyList<HandSummary> History => history;
        public PracticeOptions Options { get; private set; } = new PracticeOptions();
        public bool Temporary { get; private set; }


        // Initialise before FromJsonOverwrite so an explicitly saved false wins
        // over the phone default, including in profiles from earlier releases.
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int HoldemPhone();
        static bool OnPhone => HoldemPhone() == 1;
#else
        static bool OnPhone => false;
#endif
        public PracticeStorage() : this(Application.persistentDataPath, OnPhone)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!Application.isBatchMode) SharedName = new DeviceNickname(DeviceNickname.UserFolder);
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        // Custom storage roots used by isolated players never touch the desktop profile.
        public DeviceNickname SharedName { get; private set; }
#endif

        // An alternate root lets the editor test import / retention without touching a player's data.
        public PracticeStorage(string root, bool phone = false)
        {
            Options.ShowOnlineCards = phone;
            folder = Path.Combine(root, "PracticeHands");
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            SharedName = new DeviceNickname(Path.Combine(root, "Player"));
#endif
            indexPath = Path.Combine(folder, "summaries.jsonl");
            optionsPath = Path.Combine(root, "PracticeOptions.json");
            try
            {
                if (File.Exists(optionsPath))
                    JsonUtility.FromJsonOverwrite(File.ReadAllText(optionsPath), Options);
                Options.Count = Mathf.Clamp(Options.Count, Practice.Minimum, Practice.Maximum);
                Options.Pace = Mathf.Clamp(Options.Pace, 0, 2);
                Options.VoiceLevel = Mathf.Clamp(Options.VoiceLevel, 0, 100);
                Options.EffectLevel = Mathf.Clamp(Options.EffectLevel, 0, 100);
            }
            catch (Exception e) { Debug.LogWarning("读取练习选项失败，使用默认设置。" + e.Message); }
            try
            {
                Directory.CreateDirectory(folder);
                ReadHistory();
            }
            catch (Exception e) { ReportFault(e); }
        }

        string ReplayPath(long key) => Path.Combine(folder, "hand-" + key.ToString("D19") + ".json");

        void ReadHistory()
        {
            var lookup = new Dictionary<long, HandSummary>();
            if (File.Exists(indexPath))
            {
                foreach (string row in File.ReadLines(indexPath))
                {
                    try
                    {
                        var item = JsonUtility.FromJson<HandSummary>(row);
                        if (item != null && !string.IsNullOrEmpty(item.Time) &&
                            (uint)item.First < 52 && (uint)item.Second < 52)
                            lookup[item.Key] = item;
                    }
                    catch (ArgumentException) { /* A truncated line is rebuilt from the settled hand below. */ }
                }
            }
            var files = Directory.GetFiles(folder, "hand-*.json");
            Array.Sort(files, StringComparer.Ordinal);
            bool rebuilt = false;
            for (int i = files.Length - 1; i >= 0; i--)
            {
                string suffix = Path.GetFileNameWithoutExtension(files[i]).Substring(5);
                if (!long.TryParse(suffix, out long key) || key <= 0 || key > DateTime.MaxValue.Ticks) continue;
                newest = Math.Max(newest, key);
                if (!lookup.TryGetValue(key, out var item))
                {
                    // Old releases did not have an index. Import the remaining hand files in place.
                    var record = ReadRecord(key);
                    if (record == null) continue;
                    item = new HandSummary(key, record);
                    rebuilt = true;
                }
                history.Add(item);
            }
            if (rebuilt)
            {
                var rows = history.ConvertAll(item => JsonUtility.ToJson(item));
                File.WriteAllLines(indexPath, rows);
                Flush();
            }
        }

        public HandRecord Load(HandSummary summary) => summary.Transient ?? ReadRecord(summary.Key);

        HandRecord ReadRecord(long key)
        {
            try
            {
                var record = JsonUtility.FromJson<HandRecord>(File.ReadAllText(ReplayPath(key)));
                if (Valid(record) && record.RestoreNames()) return record;
            }
            catch (Exception e) { Debug.LogWarning("忽略无法读取的牌谱：" + e.Message); }
            return null;
        }

        static bool Valid(HandRecord log)
        {
            if (log == null || log.Version != 1 || string.IsNullOrEmpty(log.Time) || log.Frames == null ||
                log.Frames.Count < 2 || log.Marks == null)
                return false;
            if (log.Frames[0] == null || log.Frames[0].Seats == null || log.Last == null || !log.Last.Settled) return false;
            int count = log.Frames[0].Seats.Length;
            // Only opening a new table requires three seats. A recorded final duel has two.
            if (count < 2 || count > Practice.Maximum) return false;
            foreach (TableView view in log.Frames)
            {
                if (view == null || view.Seats == null || view.Seats.Length != count || view.Board == null ||
                    view.Board.Length > 5 || view.Actor >= count || view.Button < 0 || view.Button >= count) return false;
                ulong used = 0;
                foreach (int card in view.Board) if (!Unique(ref used, card)) return false;
                // A player may leave after all-in exposure. That can end a hand
                // before the river, but never permits a reveal while bets are live.
                if (view.AllInRevealed)
                {
                    if (!log.Last.AllInRevealed || view.Actor != -1 || view.CollectBets) return false;
                    if (!view.Settled && !TableView.BettingLocked(view.Seats) &&
                        Array.FindAll(view.Seats, s => !s.Folded).Length != 1) return false;
                }
                for (int i = 0; i < count; i++)
                {
                    var seat = view.Seats[i];
                    bool reveal = i == 0 || (!seat.Folded && (view.AllInRevealed || (view.Settled && view.Showdown)));
                    if (reveal && (!Unique(ref used, seat.First) || !Unique(ref used, seat.Second))) return false;
                    if (!reveal && (seat.First != Cards.Hidden || seat.Second != Cards.Hidden)) return false;
                }
                if (!view.Settled) continue;
                if (view.Pots == null || view.Pots.Length == 0 || (view.Showdown && view.Board.Length != 5)) return false;
                foreach (var prize in view.Pots)
                {
                    if (prize.Winners == null || prize.Winners.Length == 0 || prize.Shares == null ||
                        prize.Winners.Length != prize.Shares.Length) return false;
                    foreach (int winner in prize.Winners)
                        if ((uint)winner >= count || view.Seats[winner].Folded) return false;
                }
            }
            return log.Marks.TrueForAll(i => i >= 0 && i < log.Frames.Count && log.Frames[i].YourTurn);
        }

        static bool Unique(ref ulong used, int card)
        {
            if ((uint)card >= 52 || (used & (1UL << card)) != 0) return false;
            used |= 1UL << card;
            return true;
        }

        public bool SaveOptions()
        {
            try
            {
                File.WriteAllText(optionsPath, JsonUtility.ToJson(Options));
                Flush();
                return true;
            }
            catch (Exception e) { ReportFault(e); return false; }
        }

        public void Remember(HandRecord log)
        {
            if (!log.Last.Settled || lastSaved == log) return;
            // A refresh while chips are being awarded can redeliver this exact online hand.
            if (log.Online && !string.IsNullOrEmpty(log.RoomHand) && history.Exists(h => h.RoomHand == log.RoomHand)) return;
            lastSaved = log;
            newest = Math.Max(newest + 1, DateTime.UtcNow.Ticks);
            string path = ReplayPath(newest);
            var item = new HandSummary(newest, log) { Transient = log };
            history.Insert(0, item);
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(path + ".tmp", JsonUtility.ToJson(log));
                File.Move(path + ".tmp", path);
                item.Transient = null;
                // The summary is a cache. A failed append can be recovered on the next launch.
                File.AppendAllText(indexPath, JsonUtility.ToJson(item) + "\n");
                Flush();
            }
            catch (Exception e) { ReportFault(e); }
        }

        public bool Clear()
        {
            try
            {
                if (Directory.Exists(folder))
                    foreach (string name in Directory.GetFiles(folder, "hand-*.json")) File.Delete(name);
                if (File.Exists(indexPath)) File.Delete(indexPath);
                Flush();
                history.Clear();
                lastSaved = null;
                return true;
            }
            catch (Exception e) { ReportFault(e); return false; }
        }

        public void ReportFault(Exception error)
        {
            Temporary = true;
            Debug.LogWarning("存储受限，记录可能只在本次运行有效。" + error.Message);
        }

        static void Flush()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemFlushStorage();
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void HoldemFlushStorage();
#endif
    }
}
