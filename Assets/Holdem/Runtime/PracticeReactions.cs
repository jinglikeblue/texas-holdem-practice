using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // The picker is a local, nonmodal control. Only a server-acknowledged emote
    // is displayed, including on the sender's own device.
    public sealed partial class PracticeGame
    {
        const float ReactionHold = 2.8f, ReactionFade = .21f;
        static readonly string[] ReactionLabels = { "催促", "鼓掌", "认可", "调侃" };
        readonly Texture2D[] emotes = new Texture2D[4];
        readonly List<FloatingReaction> reactions = new List<FloatingReaction>();
        int pickedVisit;
        VisualElement picker, reactionLayer, selectedRim;

        sealed class FloatingReaction
        {
            public int From, To, Hand;
            public TableReaction Kind;
            public double Since;
            public float Travel;
            public VisualElement Flying, Bubble, Destination;
            public Rect Area;
            public void Remove()
            {
                Flying?.RemoveFromHierarchy();
                Bubble?.RemoveFromHierarchy();
                Destination?.RemoveFromHierarchy();
                Flying = Bubble = Destination = null;
            }
        }

        bool LiveSocial => OnlineTable && !retrying && !room.BetweenHands && room.HasHand &&
            (!View.Settled || payout?.ReceivingReactions == true);

        bool CanReactTo(RoomMember member) => LiveSocial && !Watching && member != null &&
            member.Visit != room.YouVisit && member.Connected && member.Seated && !member.Left;

        int SeatOf(int visit) => !OnlineTable || room.Visits == null || visit <= 0 ? -1 :
            Array.IndexOf(room.Visits, visit);

        VisualElement Emoji(VisualElement parent, TableReaction kind, float x, float y, float size)
        {
            int index = (int)kind - 1;
            if (emotes[index] == null) emotes[index] = Resources.Load<Texture2D>("TableArt/Reaction" + (index + 1));
            var icon = Box(parent, x, y, size, size, Clear);
            icon.style.backgroundImage = new StyleBackground(emotes[index]);
            icon.name = "emote-" + (index + 1);
            return icon;
        }

        void CloseReactionPicker()
        {
            picker?.RemoveFromHierarchy();
            selectedRim?.RemoveFromHierarchy();
            picker = selectedRim = null;
            pickedVisit = 0;
        }

        void ClearReactions()
        {
            CloseReactionPicker();
            foreach (var entry in reactions) entry.Remove();
            reactions.Clear();
        }

        void CancelPickerOutside(PointerDownEvent ev)
        {
            if (poolDetail != null)
            {
                var node = ev.target as VisualElement;
                while (node != null && node != poolDetail && !node.ClassListContains("pool-target")) node = node.parent;
                if (node == null) HidePoolDetail();
            }
            if (pickedVisit == 0) return;
            for (var node = ev.target as VisualElement; node != null; node = node.parent)
                if (node == picker || node.ClassListContains("reaction-face") || node.ClassListContains("seat-readout")) return;
            CloseReactionPicker();
        }

        void PickReaction(int visit)
        {
            bool same = visit == pickedVisit;
            CloseReactionPicker();
            if (same || modal != Window.None || !CanReactTo(FindVisit(visit))) return;
            HidePoolDetail();
            pickedVisit = visit;
            BuildReactionPicker();
        }

        void SubmitReaction(int visit, TableReaction kind)
        {
            if (pickedVisit != visit || !CanReactTo(FindVisit(visit)) || SeatOf(visit) < 0)
            {
                CloseReactionPicker();
                return;
            }
            CloseReactionPicker();
            SendRoom(new RoomCommand { Op = "reaction", Id = Guid.NewGuid().ToString("N"),
                Hand = room.Hand, Reaction = kind, TargetVisit = visit });
        }

        void BuildReactionPicker()
        {
            if (pickedVisit == 0) return;
            int visit = pickedVisit, seat = SeatOf(visit);
            var player = FindVisit(visit);
            if (seat < 0 || modal != Window.None || !CanReactTo(player)) { CloseReactionPicker(); return; }

            Rect face = faceRegions[seat];
            selectedRim = Box(reactionLayer, face.x - 3, face.y - 3, face.width + 6, face.height + 6, Clear, face.width);
            Border(selectedRim, Hex(0xFFE2A0), 2);
            Rect area = AnchoredPicker(seat, out int columns, out float cell);
            picker = Box(reactionLayer, area.x, area.y, area.width, area.height, FlatUI.Paper, 10);
            picker.name = "reaction-picker";
            picker.pickingMode = PickingMode.Position;
            PointToFace(picker, face, area);
            for (int k = 0; k < 4; k++)
            {
                TableReaction kind = (TableReaction)(k + 1);
                float left = 3 + (k % columns) * (cell + 2);
                float top = 3 + (k / columns) * (cell + 2);
                var option = Tap(picker, "reaction-" + (k + 1), ReactionLabels[k], left, top,
                    cell, cell, 1, () => SubmitReaction(visit, kind), "reaction-choice");
                // Keep a real button name for keyboard and assistive readers.
                option.style.color = Clear;
                option.tooltip = ReactionLabels[k];
                float icon = cell * .76f;
                Emoji(option, kind, (cell - icon - 2) / 2, (cell - icon - 2) / 2, icon);
            }
        }

        // All candidates touch one of the four sides of the target, including
        // on a full phone table. Prefer one row, then an inward-facing square.
        Rect AnchoredPicker(int seat, out int columns, out float cell)
        {
            Rect target = spots.Exposed[seat].width > 0 ? spots.Exposed[seat] : faceRegions[seat];
            target.yMax = Mathf.Max(target.yMax, faceRegions[seat].yMax);
            Vector2 c = target.center;
            Rect best = default;
            float bestCost = float.MaxValue;
            columns = 4;
            cell = 44;
            for (int mode = 0; mode < 4; mode++)
            {
                int cols = mode % 2 == 0 ? 4 : 2;
                float size = (portrait || compact ? 44 : 50) - (mode >= 2 ? 9 : 0);
                float w = cols * (size + 2) + 4, h = 4 / cols * (size + 2) + 4;
                float inward = c.x < tableWidth / 2 ? 1 : -1;
                float vertical = c.y < tableHeight / 2 ? 1 : -1;
                for (int side = 0; side < 4; side++)
                {
                    bool beside = side % 2 == 0;
                    float sign = (side < 2 ? 1 : -1) * (beside ? inward : vertical);
                    for (int step = -4; step <= 4; step++)
                    {
                        float x = c.x - w / 2 + (beside ? sign * (target.width / 2 + w / 2 + 7) : step * (w + target.width * .60f) * .12f);
                        float y = c.y - h / 2 + (beside ? step * (h + target.height * .60f) * .12f : sign * (target.height / 2 + h / 2 + 7));
                        var rect = new Rect(Mathf.Clamp(x, 3, tableWidth - w - 3), Mathf.Clamp(y, 3, tableHeight - h - 3), w, h);
                        if (rect.Overlaps(target)) continue;
                        float cost = mode * 7 + Mathf.Abs(step) + side * 2;
                        if (!SpaceIsFree(rect, true))
                        {
                            cost += 40;
                            if (rect.Overlaps(actionBounds) || rect.Overlaps(spots.PotLabel)) cost += 70;
                            if (rect.Overlaps(spots.PoolBounds)) cost += 180;
                            if (CoversTool(rect)) cost += 300;
                            foreach (var card in spots.Board) if (rect.Overlaps(card.Bounds)) cost += 530;
                            for (int j = 0; j < spots.Count; j++)
                            {
                                if (rect.Overlaps(faceRegions[j]) || rect.Overlaps(spots.Exposed[j]))
                                    cost += rect.Contains(faceRegions[j].center) ? 1200 : 400;
                                if (rect.Overlaps(spots.Results[j])) cost += 50;
                                if (rect.Overlaps(spots.Holes[j * 2].Bounds) || rect.Overlaps(spots.Holes[j * 2 + 1].Bounds))
                                    cost += j == 0 ? 300 : 10;
                            }
                        }
                        if (cost >= bestCost) continue;
                        best = rect;
                        columns = cols;
                        cell = size;
                        bestCost = cost;
                    }
                }
            }
            return best;
        }

        static void PointToFace(VisualElement bubble, Rect face, Rect rect)
        {
            float w = rect.width, h = rect.height;
            var direction = face.center - rect.center;
            if (direction.sqrMagnitude > 1)
            {
                // A visible tail points along the actual vector to this recipient.
                bool horizontal = Mathf.Abs(direction.x) / w > Mathf.Abs(direction.y) / h;
                float edge = horizontal ? Mathf.Sign(direction.x) * w / 2 : Mathf.Sign(direction.y) * h / 2;
                float ax = horizontal ? edge : Mathf.Clamp(direction.x * edge / direction.y, 9 - w / 2, w / 2 - 9);
                float ay = horizontal ? Mathf.Clamp(direction.y * edge / direction.x, 8 - h / 2, h / 2 - 8) : edge;
                var anchor = new Vector2(ax, ay);
                var normal = horizontal ? new Vector2(-2 * Mathf.Sign(ax), 0) : new Vector2(0, -2 * Mathf.Sign(ay));
                var half = horizontal ? new Vector2(0, 6) : new Vector2(6, 0);
                var tail = anchor + new Vector2(w / 2, h / 2);
                var tip = tail + (direction - anchor).normalized * 9;
                bubble.generateVisualContent += ctx => {
                    var pen = ctx.painter2D;
                    pen.fillColor = FlatUI.Paper;
                    pen.BeginPath(); pen.MoveTo(tail + normal - half); pen.LineTo(tip);
                    pen.LineTo(tail + normal + half); pen.ClosePath(); pen.Fill();
                };
            }
        }

        bool CoversTool(Rect area)
        {
            bool small = portrait || compact;
            return (room?.CanScore == true && area.yMin < (small ? 50 : 59) && area.xMin < (small ? 55 : 99)) ||
                (area.yMin < (small ? 100 : 114) && area.xMax > tableWidth - (small ? 54 : 74));
        }

        // Geometry is recomputed only when sending, receiving, or rebuilding the
        // table. Exclude touch targets, bets and cards before choosing a position.
        bool SpaceIsFree(Rect area, bool isPicker)
        {
            // Text and rounded corners are snapped to device pixels. Leave
            // room for that rounding and the small scale-in on a delivered bubble.
            if (!isPicker) area = new Rect(area.x - 2, area.y - 2, area.width + 4, area.height + 4);
            if (area.xMin < 2 || area.yMin < 2 || area.xMax > tableWidth - 2 || area.yMax > tableHeight - 2 ||
                CoversTool(area) ||
                area.Overlaps(actionBounds) || area.Overlaps(spots.HandLabel) ||
                area.Overlaps(spots.PotLabel) || area.Overlaps(spots.PoolBounds))
                return false;
            foreach (var card in spots.Board) if (area.Overlaps(card.Bounds)) return false;
            for (int j = 0; j < spots.Count; ++j)
            {
                bool backs = spots.Exposed[j].width == 0 && (!View.Seats[j].Folded || (j == 0 && !View.Spectating));
                if (area.Overlaps(faceRegions[j]) || area.Overlaps(spots.Exposed[j]) || area.Overlaps(spots.Results[j]) ||
                    (backs && (area.Overlaps(spots.Holes[2*j].Bounds) || area.Overlaps(spots.Holes[2*j+1].Bounds))) ||
                    area.Overlaps(wagerRegions[j]))
                    return false;
            }
            if (!isPicker)
                foreach (var other in reactions) if (other.Bubble != null && area.Overlaps(other.Area)) return false;
            return true;
        }

        Rect FindBubbleSpace(int seat, float width, float height)
        {
            Rect face = faceRegions[seat];
            Vector2 c = face.center;
            float inward = c.x > tableWidth / 2 ? -1 : 1;
            for (int ring = 0; ring <= 2; ring++)
            {
                for (int j = 0; j < 16; j++)
                {
                    int step = j == 0 ? 0 : (j + 1) / 2 * (j % 2 == 0 ? 1 : -1);
                    float a = step * Mathf.PI / 8;
                    float x = c.x + inward * (face.width / 2 + width / 2 + 8 + ring * 16) * Mathf.Cos(a);
                    float y = c.y + (face.height / 2 + height / 2 + 8 + ring * 20) * Mathf.Sin(a);
                    var candidate = new Rect(Mathf.Clamp(x - width / 2, 2, tableWidth - width - 2),
                        Mathf.Clamp(y - height / 2, 2, tableHeight - height - 2), width, height);
                    if (SpaceIsFree(candidate, false)) return candidate;
                }
            }
            // Try a smaller bubble before searching farther away. A full
            // showdown can have nine two-card spreads plus nine result tags.
            if (width > 60 && (portrait || compact)) return default;
            Rect best = default;
            float nearest = float.MaxValue;
            for (float y = 3; y < tableHeight - height - 2; y += 5)
                for (float x = 3; x < tableWidth - width - 2; x += 5)
                {
                    var area = new Rect(x, y, width, height);
                    float distance = (area.center - c).sqrMagnitude;
                    if (distance >= nearest || !SpaceIsFree(area, false)) continue;
                    nearest = distance;
                    best = area;
                }
            return best;
        }

        void BindTableReactions(float x, float width, float height)
        {
            if (!LiveSocial) return;
            // This overlay shares the table's origin but is above its sibling
            // corner tools. Even the tightest popup keeps all four hit targets.
            reactionLayer = Box(canvas, x, Header, width, height, Clear);
            reactionLayer.name = "table-reactions";
            foreach (var item in reactions)
            {
                item.Flying = item.Bubble = item.Destination = null;
                item.Area = default;
            }
        }

        void ReceiveReaction(RoomMessage packet)
        {
            if (!LiveSocial || packet.Code != room.Code || packet.Hand != room.Hand ||
                packet.SenderVisit == packet.TargetVisit || (int)packet.Reaction < 1 ||
                (int)packet.Reaction > ReactionLabels.Length ||
                SeatOf(packet.SenderVisit) < 0 || SeatOf(packet.TargetVisit) < 0) return;
            // Keep independent destinations, but never stack two bubbles on one face.
            for (int j = reactions.Count - 1; j >= 0; j--)
                if (reactions[j].To == packet.TargetVisit)
                {
                    reactions[j].Remove();
                    reactions.RemoveAt(j);
                }
            reactions.Add(new FloatingReaction {
                From = packet.SenderVisit, To = packet.TargetVisit, Kind = packet.Reaction,
                Travel = Mathf.Clamp(.26f + Vector2.Distance(faceRegions[SeatOf(packet.SenderVisit)].center,
                    faceRegions[SeatOf(packet.TargetVisit)].center) * .00042f, .30f, .53f),
                Hand = packet.Hand, Since = Now
            });
        }

        void UpdateReactions()
        {
            if (pickedVisit != 0 && (!LiveSocial || !CanReactTo(FindVisit(pickedVisit))))
                CloseReactionPicker();
            for (int j = reactions.Count - 1; j >= 0; j--)
            {
                var item = reactions[j];
                int from = SeatOf(item.From), to = SeatOf(item.To);
                float age = (float)(Now - item.Since);
                float flight = MotionOff ? 0 : item.Travel;
                if (!LiveSocial || item.Hand != room.Hand || from < 0 || to < 0 ||
                    SeatMember(to)?.Connected != true || SeatMember(from)?.Connected != true ||
                    age >= flight + ReactionHold + (MotionOff ? 0 : ReactionFade))
                {
                    item.Remove();
                    reactions.RemoveAt(j);
                    continue;
                }
                if (reactionLayer == null) continue;
                if (age < flight) FlyReaction(item, from, to, age / flight);
                else ShowReaction(item, from, to, age - flight);
            }
            if (picker != null && picker.parent == reactionLayer) picker.BringToFront();
        }

        // Shallow quadratic arc normal to the avatar-to-avatar line. Progress
        // along that line is monotone, including for vertical or adjacent seats.
        void FlyReaction(FloatingReaction item, int from, int to, float t)
        {
            float size = portrait || compact ? 32 : 48;
            if (item.Flying == null)
            {
                item.Flying = Emoji(reactionLayer, item.Kind, -size / 2, -size / 2, size);
                item.Flying.name = "reaction-flight-" + item.To;
            }
            var a = faceRegions[from].center;
            var b = faceRegions[to].center;
            item.Flying.transform.position = TableLayout.ReactionPoint(a, b, t, tableWidth, tableHeight, size);
        }

        void ShowReaction(FloatingReaction item, int from, int to, float t)
        {
            if (item.Flying != null) { item.Flying.RemoveFromHierarchy(); item.Flying = null; }
            if (item.Bubble == null)
            {
                bool small = compact || portrait;
                string nick = View.PlayerName(from);
                float fs = small ? 13 : 17, h = small ? 35 : 45;
                float icon = h - 9;
                float w = Mathf.Max(small ? 70 : 86, icon + 18 + fs * (HasChinese(nick) ? 1.08f : .91f) * nick.Length);
                Rect rect = FindBubbleSpace(to, w, h);
                if (rect.width == 0)
                {
                    w = Mathf.Max(small ? 70 : 85, nick.Length * (HasChinese(nick) ? 11.6f : 9.4f) + 35);
                    h = small ? 29 : 38;
                    icon = h - 8;
                    rect = FindBubbleSpace(to, w, h);
                }
                bool stacked = false;
                if (rect.width == 0 && small)
                {
                    w = 59;
                    h = 40;
                    icon = 22;
                    stacked = true;
                    rect = FindBubbleSpace(to, w, h);
                }
                Rect face = faceRegions[to];
                if (rect.width == 0)
                {
                    // Many simultaneous senders can fill the felt. Prefer a
                    // short bubble over covering an exposed hand or its award.
                    stacked = false;
                    w = 60;
                    h = 22;
                    icon = 16;
                    rect = FindBubbleSpace(to, w, h);
                    if (rect.width == 0) return;
                }
                item.Area = rect;
                var bubble = Box(reactionLayer, rect.x, rect.y, w, h, FlatUI.Paper, 11);
                bubble.name = "reaction-bubble-" + item.To;
                var halo = Box(reactionLayer, face.x - 3, face.y - 3, face.width + 6, face.height + 6, Clear, face.width);
                Border(halo, Hex(0xFFDB89), small ? 2 : 3);
                halo.name = "reaction-destination-" + item.To;
                item.Destination = halo;
                bubble.BringToFront();
                PointToFace(bubble, face, rect);
                float labelW = stacked ? w - 4 : w - icon - 12;
                var sender = Text(bubble, nick, stacked ? 2 : 5, stacked ? 23 : 0, labelW, stacked ? 15 : h,
                    fs, Ink, TextAnchor.MiddleCenter, true);
                sender.name = "reaction-sender";
                FitNickname(sender, nick, labelW, fs, true);
                Emoji(bubble, item.Kind, stacked ? (w - icon) / 2 : w - icon - 5, stacked ? 2 : (h - icon) / 2, icon);
                item.Bubble = bubble;
            }
            if (!MotionOff)
            {
                float enter = Mathf.Clamp01(t / .26f);
                item.Bubble.transform.scale = Vector3.one * (1 - .28f * (1 - enter) * Mathf.Cos(enter * Mathf.PI * 2));
                float fade = Mathf.Min(Mathf.Clamp01(t * 15), Mathf.Clamp01((ReactionHold + ReactionFade - t) / ReactionFade));
                item.Bubble.style.opacity = item.Destination.style.opacity = fade;
            }
        }
    }
}
