using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Results only. No preview card is ever appended to Board, history or a score.
    public sealed partial class PracticeGame
    {
        readonly int[] previewFaces = new int[5];
        readonly double[] previewRequests = new double[5];
        // Preserve independent clocks across layout rebuilds. Only the visual
        // bindings are replaced when the table is redrawn or rotated.
        readonly double[] previewUntil = new double[5];
        readonly PreviewCurl[] previewCurls = new PreviewCurl[5];
        HandRecord previewHand;

        bool ShowingRemainingBacks => !Reviewing && !retrying && payout != null &&
            payout.SecondsLeft > 0 && View != null && View.Settled && !View.Showdown &&
            View.Board.Length < 5 && (!OnlineTable || !room.BetweenHands);
        bool PreviewOpen => ShowingRemainingBacks && !Watching;

        void ClearPreviews()
        {
            previewHand = null;
            for (int i = 0; i < 5; i++)
            {
                previewFaces[i] = Cards.Hidden;
                previewRequests[i] = 0;
                previewUntil[i] = 0;
                previewCurls[i] = null;
            }
        }

        void PreparePreviews()
        {
            if (PreviewOpen && previewHand == LiveRecord) return;
            if (previewHand != null || PreviewOpen) ClearPreviews();
            if (PreviewOpen) previewHand = LiveRecord;
        }

        bool Unopened(int slot) => PreviewOpen && previewHand == LiveRecord &&
            slot > View.Board.Length && slot <= 5 && previewFaces[slot - 1] == Cards.Hidden;

        void RequestPreview(int slot)
        {
            if (!Unopened(slot)) return;
            if (OnlineTable)
            {
                // Debounce taps while allowing a retry after a dropped response.
                if (!CanSendMove || previewRequests[slot - 1] > Now) return;
                previewRequests[slot - 1] = Now + .4;
                SendRoom(new RoomCommand { Op = "preview", Hand = room.Hand, Revision = room.Revision,
                    BoardSlot = slot, Id = Guid.NewGuid().ToString("N") });
            }
            else if (session != null && session.TryPreview(slot, out int value)) RevealPreview(slot, value);
        }

        void ReceivePreview(RoomMessage message)
        {
            var card = message.Preview;
            if (!OnlineTable || card == null || message.Code != room.Code || message.Hand != room.Hand ||
                message.Revision != room.Revision || message.TargetVisit != room.YouVisit || !Unopened(card.Slot) ||
                previewRequests[card.Slot - 1] <= 0 || (uint)card.Card >= 52 ||
                Array.IndexOf(View.Board, card.Card) >= 0 || Array.IndexOf(previewFaces, card.Card) >= 0) return;
            RevealPreview(card.Slot, card.Card);
        }

        void RevealPreview(int slot, int value)
        {
            float time = payout.HoldRemaining;
            if (OnlineTable) time -= payout.ServerDelta(room.AgeMs, ElapsedSinceRoom);
            if (time <= 0) return;
            int i = slot - 1;
            previewFaces[i] = value;
            previewRequests[i] = 0;
            previewUntil[i] = MotionOff || time < PreviewCurl.Seconds ? 0 : Now + PreviewCurl.Seconds;
            dirty = true;
        }

        void AnimatePreviews()
        {
            if (previewHand == null) return;
            if (!PreviewOpen || previewHand != LiveRecord) { ClearPreviews(); return; }
            double now = Now;
            for (int i = 0; i < previewCurls.Length; i++)
            {
                if (previewCurls[i] == null) continue;
                if (MotionOff || now >= previewUntil[i]) previewUntil[i] = 0;
                previewCurls[i].Pose(previewUntil[i] == 0 ? 1 : 1 - (float)(previewUntil[i] - now) / PreviewCurl.Seconds);
                if (previewUntil[i] == 0) previewCurls[i] = null;
            }
        }

        void DrawPreview(VisualElement parent, CardSpot spot, int slot)
        {
            var rect = spot.Bounds;
            int value = previewFaces[slot - 1];
            if (value == Cards.Hidden)
            {
                spot.Draw(parent, value).name = "preview-card-" + slot;
                var target = Tap(parent, "preview-" + slot, "", rect.x, rect.y, rect.width, rect.height,
                    1, () => RequestPreview(slot), "face-hit");
                target.AddToClassList("result-interaction");
                target.tooltip = "仅自己预览第 " + slot + " 张公共牌";
                return;
            }
            var curl = new PreviewCurl(parent, spot, slot, value);
            int i = slot - 1;
            if (MotionOff || previewUntil[i] <= Now) { previewUntil[i] = 0; curl.Pose(1); }
            else
            {
                previewCurls[i] = curl;
                curl.Pose(1 - (float)(previewUntil[i] - Now) / PreviewCurl.Seconds);
            }
        }
    }
}
