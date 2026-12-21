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
            else if (session != null && session.TryPreview(slot, out int value))
            {
                previewFaces[slot - 1] = value;
                dirty = true;
            }
        }

        void ReceivePreview(RoomMessage message)
        {
            var card = message.Preview;
            if (!OnlineTable || card == null || message.Code != room.Code || message.Hand != room.Hand ||
                message.Revision != room.Revision || message.TargetVisit != room.YouVisit || !Unopened(card.Slot) ||
                previewRequests[card.Slot - 1] <= 0 || (uint)card.Card >= 52 ||
                Array.IndexOf(View.Board, card.Card) >= 0 || Array.IndexOf(previewFaces, card.Card) >= 0) return;
            previewFaces[card.Slot - 1] = card.Card;
            dirty = true;
        }

        void DrawPreview(VisualElement parent, CardSpot spot, int slot)
        {
            var rect = spot.Bounds;
            int value = previewFaces[slot - 1];
            var card = spot.Draw(parent, value);
            card.name = "preview-card-" + slot;
            if (value == Cards.Hidden)
            {
                var target = Tap(parent, "preview-" + slot, "", rect.x, rect.y, rect.width, rect.height,
                    1, () => RequestPreview(slot), "face-hit");
                target.AddToClassList("result-interaction");
                target.tooltip = "仅自己预览第 " + slot + " 张公共牌";
                return;
            }
            float h = Mathf.Clamp(rect.width * .31f, 11, 21);
            var badge = Text(parent, "预览", rect.x, rect.yMax - h + 1, rect.width, h,
                h * .78f, Gold, TextAnchor.MiddleCenter, true);
            badge.name = "preview-mark-" + slot;
            badge.style.backgroundColor = Hex(0x123D38);
            Round(badge, h * .24f);
        }
    }
}
