using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Holdem.Editor
{
    // Exercise Unity's real serializer in a new Library folder, never the live player profile.
    public static class PracticeChecks
    {
        [MenuItem("Holdem/Verify practice archives")]
        public static void Verify()
        {
            string path = Path.GetFullPath(Path.Combine("Library", "PracticeChecks-" + Guid.NewGuid().ToString("N")));
            string folder = Path.Combine(path, "PracticeHands");
            // Exercise the actual Unity serializer. A missing nested field on a
            // legacy server must leave host controls and PIN admission intact.
            var friend = JsonUtility.FromJson<RoomMessage>("{\"Type\":\"state\",\"Code\":\"123456\",\"Capacity\":9,\"Host\":1}");
            Require(!friend.IsQuick, "Missing quick-table field must remain a friend room");
            friend.Table = new QuickTable();
            Require(!friend.IsQuick, "Zeroed table must remain a friend room");
            var desk = JsonUtility.FromJson<RoomMessage>("{\"Type\":\"state\",\"Code\":\"123456\",\"Table\":{\"Code\":\"123456\",\"Name\":\"A\",\"SmallBlind\":5,\"Capacity\":6}}");
            Require(desk.IsQuick && desk.Table.Minimum == 400 && desk.Table.Maximum == 1000, "Valid persistent desk");
            desk.Code = "654321";
            Require(!desk.IsQuick, "Table from another room cannot select the game mode");
            var archive = new PracticeStorage(path);
            archive.Options.Count = 9;
            archive.Options.Pace = 2;
            archive.Options.Hints = false;
            archive.Options.Sound = false;
            archive.Options.EffectLevel = 25;
            archive.Options.VoiceLevel = 70;
            archive.SaveOptions();

            // Archive several independent tables, including hands played after eliminations.
            var expectedHands = new List<HandRecord>();
            // Seed 7 and a first-hand shove leave the player and one opponent funded.
            var practice = new Practice(3, 7);
            int duels = 0;
            for (int n = 1; n <= 105; n++)
            {
                Require(!practice.View.Settled, "Unexpected initial hand");
                if (practice.View.Seats.Length == 2) duels++;
                archive.Remember(practice.Record);
                Require(archive.History.Count == n - 1, "Incomplete hand was archived");
                practice.Skip();
                while (practice.View.YourTurn)
                {
                    practice.ToggleMark();
                    var view = practice.View;
                    var action = n == 1 && view.CanRaise ? Decision.Aggressive(view, view.MaxTo) : Decision.Passive(view);
                    practice.Play(action, 47321);
                    practice.Skip();
                }
                archive.Remember(practice.Record);
                archive.Remember(practice.Record);
                expectedHands.Add(practice.Record);
                Require(archive.History.Count == n, "Archive count");
                if (n == 2 || !practice.NextHand()) practice = new Practice(9, 123456 + n);
            }
            Require(!archive.Temporary && Directory.GetFiles(folder, "hand-*.json").Length == 105, "File retention");
            // A corrupt record must not displace valid records or reveal future information.
            File.WriteAllText(Path.Combine(folder, "hand-0000000000000000001.json"), "{}");
            var restored = new PracticeStorage(path);
            Require(restored.History.Count == 105 && !restored.Temporary, "Restore from disk");
            Require(restored.Options.Count == 9 && restored.Options.Pace == 2 && !restored.Options.Hints &&
                    !restored.Options.Sound &&
                    restored.Options.EffectLevel == 25 && restored.Options.VoiceLevel == 70, "Settings");
            int totalMarks = 0;
            for (int i = 0; i < 105; i++)
            {
                var record = restored.Load(restored.History[i]);
                var expectedHand = expectedHands[104 - i];
                Require(record.Number == expectedHand.Number && record.Last.Settled &&
                    record.Names.Length == expectedHand.Names.Length, "Record order and settlement");
                Require(record.Last.Seats[0].Net == archive.History[i].Net, "Payout mismatch");
                for (int seat = 0; seat < expectedHand.Last.Seats.Length; seat++)
                {
                    string expected = expectedHand.Last.PlayerName(seat);
                    Require(record.Last.StartingSeat(seat) == expectedHand.Last.StartingSeat(seat), "Restored voice slot");
                    Require(record.Names[seat] == expected &&
                            record.Frames.TrueForAll(frame => frame.PlayerName(seat) == expected), "Restored seat names");
                }
                foreach (int step in record.Marks)
                {
                    totalMarks++;
                    var view = record.Frames[step];
                    Require(view.YourTurn && view.Seats[0].Visible, "Wrong marked decision");
                    Require(record.Frames[step + 1].ActionMs == 47321, "Elapsed time lost");
                    for (int j = 1; j < view.Seats.Length; j++)
                        Require(!view.Seats[j].Visible, "Information leak");
                }
            }
            Require(totalMarks > 0 && duels > 0, "Missing marks or heads-up hands");
            // Restore a pre-index archive without dropping its oldest hands or disabling new audio.
            File.Delete(Path.Combine(folder, "summaries.jsonl"));
            File.WriteAllText(Path.Combine(path, "PracticeOptions.json"),
                "{\"Count\":9,\"Sound\":true,\"AutoTopUp\":true,\"LastNickname\":\"Alex\"}");
            var migrated = new PracticeStorage(path);
            Require(migrated.History.Count == 105 && migrated.Options.VoiceLevel > 0 &&
                    migrated.Options.EffectLevel > 0 && !migrated.Options.DisableTurnAlerts, "Profile migration");
            Require(migrated.Options.HasNickname && migrated.Options.LastNickname == "Alex",
                "An existing valid nickname must skip the prompt");
            var suggested = JsonUtility.FromJson<PracticeOptions>("{\"LastNickname\":\"Mia\",\"ManualNickname\":false}");
            Require(suggested.HasNickname && !new PracticeOptions().HasNickname &&
                !new PracticeOptions { LastNickname = "bad-name" }.HasNickname, "Legacy nickname acceptance");
            migrated.Options.LastNickname = "清风RiverAce";
            migrated.Options.DisableTurnAlerts = true;
            migrated.SaveOptions();
            var preferences = new PracticeStorage(path).Options;
            Require(preferences.DisableTurnAlerts && preferences.HasNickname &&
                preferences.LastNickname == "清风RiverAce", "Saved nickname or reminder lost");
            Require(restored.Clear() && new PracticeStorage(path).History.Count == 0, "Clear records");
            Require(new PracticeStorage(path).Options.Count == 9, "Clearing history reset options");
            File.Delete(Path.Combine(path, "PracticeOptions.json"));
            Directory.Delete(folder);
            Directory.Delete(path);
            Debug.Log("PASS: 105 hands all restored, " + duels + " heads-up, " + totalMarks +
                      " private decisions, duplicate saves, invalid record, settings and clear.");
        }

        static void Require(bool ok, string check)
        {
            if (!ok) throw new InvalidOperationException(check);
        }
    }
}
