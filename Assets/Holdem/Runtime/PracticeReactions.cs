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
        static readonly string[] ReactionLabels = { "催促", "鼓掌", "认可", "调侃", "中指", "倒拇指", "鲜花", "咖啡" };
        static readonly float[] ReactionDurations = { .92f, .76f, .65f, .82f, .66f, .72f, .98f, 1f };
        readonly Texture2D[] emotes = new Texture2D[RoomProtocol.ReactionCount];
        Texture2D reactionAtlas;
        bool atlasChecked;
        long lastReactionId;
        int pickerPage;
        int AvailableReactions => room != null && room.SupportedReactions >= RoomProtocol.ReactionCount
            ? RoomProtocol.ReactionCount : RoomProtocol.OriginalReactions;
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
            public Image Pose;
            public int Frame = -1;
            public bool Still;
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

        // Only the receiving bubble reads atlas frames. A picker option, the
        // travelling icon and reduced motion all use the independent still PNG.
        Texture2D ReactionStill(int index)
        {
            if (emotes[index] == null) emotes[index] = Resources.Load<Texture2D>("TableArt/Reaction" + (index + 1));
            return emotes[index];
        }

        Image Emoji(VisualElement parent, TableReaction kind, float x, float y, float size)
        {
            var image = At(parent, new Image { image = ReactionStill((int)kind - 1), pickingMode = PickingMode.Ignore },
                x, y, size, size);
            image.name = "emote-" + (int)kind;
            return image;
        }

        void UpdateReactionPose(FloatingReaction item, float seconds)
        {
            if (item.Pose == null) return;
            int row = (int)item.Kind - 1;
            if (item.Still)
            {
                if (item.Frame >= 0)
                {
                    item.Pose.image = ReactionStill(row);
                    item.Pose.uv = new Rect(0, 0, 1, 1);
                    item.Frame = -1;
                }
                return;
            }
            if (!atlasChecked)
            {
                reactionAtlas = Resources.Load<Texture2D>("TableArt/ReactionAtlas");
                atlasChecked = true;
            }
            if (reactionAtlas == null) return;
            const int columns = 16;
            int frame = Mathf.Clamp((int)(seconds * columns / ReactionDurations[row]), 0, columns - 1);
            if (frame == item.Frame) return;
            item.Frame = frame;
            item.Pose.image = reactionAtlas;
            // The PNG starts in the upper left, texture UVs in the lower left.
            item.Pose.uv = new Rect(frame / (float)columns, 1f - (row + 1f) / RoomProtocol.ReactionCount,
                1f / columns, 1f / RoomProtocol.ReactionCount);
        }

        void CloseReactionPicker()
        {
            picker?.RemoveFromHierarchy();
            selectedRim?.RemoveFromHierarchy();
            picker = selectedRim = null;
            pickerPage = pickedVisit = 0;
            if (shiftedResults) LayoutResults();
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
            if (pickedVisit != visit || !CanReactTo(FindVisit(visit)) || SeatOf(visit) < 0 ||
                (int)kind < 1 || (int)kind > AvailableReactions)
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

            // Replacing a page happens without a full table redraw. Detach the
            // previous controls before adding new hit targets to this layer.
            picker?.RemoveFromHierarchy();
            selectedRim?.RemoveFromHierarchy();
            if (shiftedResults) LayoutResults();
            Rect face = faceRegions[seat];
            selectedRim = Box(reactionLayer, face.x - 3, face.y - 3, face.width + 6, face.height + 6, Clear, face.width);
            Border(selectedRim, Hex(0xFFE2A0), 2);
            Rect area = AnchoredPicker(seat, out int columns, out float cell, out bool paged);
            if (winners != null && Array.Exists(spots.Results, r => area.Overlaps(r))) LayoutResults(area);
            int count = paged ? RoomProtocol.OriginalReactions : AvailableReactions;
            if (!paged) pickerPage = 0;
            picker = Box(reactionLayer, area.x, area.y, area.width, area.height, FlatUI.Paper, 10);
            picker.name = "reaction-picker";
            picker.pickingMode = PickingMode.Position;
            PointToFace(picker, face, area);
            for (int k = 0; k < count; k++)
            {
                int index = pickerPage * count + k;
                TableReaction kind = (TableReaction)(index + 1);
                float left = 4 + (k % columns) * (cell + 2);
                float top = 4 + (k / columns) * (cell + 2);
                var option = Tap(picker, "reaction-" + (index + 1), ReactionLabels[index], left, top,
                    cell, cell, 1, () => SubmitReaction(visit, kind), "reaction-choice");
                option.style.color = Clear;
                option.tooltip = ReactionLabels[index];
                float icon = cell * .82f;
                Emoji(option, kind, (cell - icon - 2) / 2, (cell - icon - 2) / 2, icon);
            }
            if (!paged) return;
            bool vertical = columns == 1;
            float x = vertical ? 4 : 4 + columns * (cell + 2);
            float y = vertical ? 4 + count * (cell + 2) : 4;
            float h = area.height - y - 4;
            float pageWidth = area.width - x - 4;
            var next = Tap(picker, "reaction-page", "", x, y, pageWidth, h, 1, () => {
                if (pickedVisit != visit) return;
                pickerPage = 1 - pickerPage;
                BuildReactionPicker();
            }, "reaction-choice");
            next.tooltip = pickerPage == 0 ? "更多表情" : "上一页表情";
            float side = Mathf.Min(cell * .6f, Mathf.Min(h, pageWidth) - 3);
            var iconBox = Box(next, (pageWidth - side) * .5f - 1, (h - side) * .5f - 1, side, side, Clear);
            Icon(iconBox, "back", 0, 0, side, Ink);
            if (pickerPage == 0) iconBox.transform.rotation = Quaternion.Euler(0, 0, 180);
        }

        // Search along all four edges of the selected seat. An eight-item panel
        // always has priority at full size. A congested corner can show four
        // icons and an explicit page arrow, without moving down to the action bar.
        Rect AnchoredPicker(int seat, out int columns, out float cell, out bool paged)
        {
            Rect face = faceRegions[seat], open = spots.Exposed[seat];
            Rect anchor = open.width == 0 ? face : Rect.MinMaxRect(Mathf.Min(face.xMin, open.xMin),
                Mathf.Min(face.yMin, open.yMin), Mathf.Max(face.xMax, open.xMax), Mathf.Max(face.yMax, open.yMax));
            Vector2 c = anchor.center;
            Rect best = default;
            float bestCost = float.MaxValue;
            columns = 4;
            cell = 44;
            paged = false;
            int available = AvailableReactions;
            float inward = c.x < tableWidth / 2 ? 1 : -1;
            float vertical = c.y < tableHeight / 2 ? 1 : -1;
            for (int shrink = 0; shrink <= 5; shrink++)
            {
                float size = Mathf.Max(26, 44 - 4 * shrink);
                for (int mode = 0; mode < (available > 4 ? 5 : 2); mode++)
                {
                    bool split = mode >= 2;
                    int count = split ? 4 : available;
                    int cols = mode == 4 ? 1 : mode % 2 == 0 ? 4 : 2;
                    float arrow = split ? Mathf.Max(24, size - 8) + 2 : 0;
                    float w = cols * (size + 2) + 6 + (cols > 1 ? arrow : 0);
                    float h = (count / cols) * (size + 2) + 6 + (cols == 1 ? arrow : 0);
                    if (w > tableWidth - 6 || h > tableHeight - 6) continue;
                    float penalty = shrink * 9 + (split ? 16 : 0) + mode;
                    // The smallest layout is a last resort for a fully exposed
                    // nine-player board. Keep the four choices together.
                    if (shrink == 5 && !split && available > 4) continue;
                    if (bestCost <= penalty) continue;
                    for (int side = 0; side < 4; side++)
                    {
                        bool beside = side % 2 == 0;
                        float sign = (side < 2 ? 1 : -1) * (beside ? inward : vertical);
                        // During settlement an award may sit directly against the
                        // face. Also examine the first unoccupied strip behind it.
                        for (int band = 0; band < (winners == null ? 2 : 4); band++)
                        {
                            float gap = band == 0 ? 7 : band == 1 ? 3 : band == 2 ? 24 : 43;
                            float baseCost = penalty + side * 1.5f + band * 4;
                            if (baseCost >= bestCost) continue;
                            int steps = shrink >= 4 ? 24 : 8;
                            for (int step = -steps; step <= steps; step++)
                            {
                                float shift = step / (float)steps;
                                float cost = baseCost + Mathf.Abs(shift) * 4.8f;
                                if (cost >= bestCost) continue;
                                float x = c.x - w / 2 + (beside ? sign * (anchor.width / 2 + w / 2 + gap) : shift * (w + anchor.width * .55f) * .5f);
                                float y = c.y - h / 2 + (beside ? shift * (h + anchor.height * .55f) * .5f : sign * (anchor.height / 2 + h / 2 + gap));
                                var rect = new Rect(Mathf.Clamp(x, 3, tableWidth - w - 3), Mathf.Clamp(y, 3, tableHeight - h - 3), w, h);
                                if (rect.Overlaps(anchor)) continue;
                                cost += ReactionObstruction(rect);
                                if (cost >= bestCost) continue;
                                best = rect;
                                columns = cols;
                                cell = size;
                                paged = split;
                                bestCost = cost;
                            }
                        }
                    }
                }
            }
            return best;
        }

        float ReactionObstruction(Rect rect)
        {
            // The rendered rectangle can round outwards by a device pixel.
            rect = new Rect(rect.x - 1.3f, rect.y - 1.3f, rect.width + 2.6f, rect.height + 2.6f);
            if (SpaceIsFree(rect, true)) return 0;
            float cost = 70;
            if (CoversTool(rect) || rect.Overlaps(actionBounds) || rect.Overlaps(spots.PotLabel) ||
                rect.Overlaps(spots.PoolBounds) || rect.Overlaps(spots.HandLabel)) cost += 1800;
            foreach (var card in spots.Board) if (rect.Overlaps(card.Bounds)) cost += 2000;
            for (int j = 0; j < spots.Count; j++)
            {
                if (rect.Overlaps(faceRegions[j])) cost += rect.Contains(faceRegions[j].center) ? 900 : 240;
                if (rect.Overlaps(spots.Exposed[j])) cost += 2200;
                if (rect.Overlaps(spots.Results[j])) cost += j == 0 && !View.Spectating ? 1400 : 45;
                if (rect.Overlaps(spots.Holes[j * 2].Bounds) || rect.Overlaps(spots.Holes[j * 2 + 1].Bounds))
                    cost += j == 0 && !View.Spectating ? 1600 : 12;
            }
            return cost;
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
            return (OnlineTable && area.yMin < (small ? 100 : 114) && area.xMin < (small ? 55 : 89)) ||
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
                area.Overlaps(spots.PoolBounds) ||
                (area.xMin < spots.PotLabel.xMax + 4 && area.xMax > spots.PotLabel.xMin - 4 &&
                 area.yMin < spots.PotLabel.yMax + 4 && area.yMax > spots.PotLabel.yMin - 4))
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
                item.Pose = null;
                item.Frame = -1;
                item.Area = default;
            }
        }

        void ReceiveReaction(RoomMessage packet)
        {
            if (!LiveSocial || packet.Code != room.Code || packet.Hand != room.Hand ||
                packet.SenderVisit == packet.TargetVisit || (int)packet.Reaction < 1 ||
                (int)packet.Reaction > AvailableReactions ||
                (packet.ReactionId > 0 && packet.ReactionId <= lastReactionId) ||
                SeatOf(packet.SenderVisit) < 0 || SeatOf(packet.TargetVisit) < 0) return;
            if (packet.ReactionId > 0) lastReactionId = packet.ReactionId;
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
                Hand = packet.Hand, Since = Now, Still = MotionOff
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
                item.Still |= MotionOff;
                float flight = item.Still ? 0 : item.Travel;
                if (!LiveSocial || item.Hand != room.Hand || from < 0 || to < 0 ||
                    SeatMember(to)?.Connected != true || SeatMember(from)?.Connected != true ||
                    age >= flight + ReactionHold + (item.Still ? 0 : ReactionFade))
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
                item.Pose = Emoji(bubble, item.Kind, stacked ? (w - icon) / 2 : w - icon - 5, stacked ? 2 : (h - icon) / 2, icon);
                item.Bubble = bubble;
            }
            UpdateReactionPose(item, t);
            if (item.Still)
            {
                item.Bubble.transform.scale = Vector3.one;
                item.Bubble.style.opacity = item.Destination.style.opacity = 1;
            }
            else
            {
                float enter = Mathf.Clamp01(t / .26f);
                item.Bubble.transform.scale = Vector3.one * (1 - .28f * (1 - enter) * Mathf.Cos(enter * Mathf.PI * 2));
                float fade = Mathf.Min(Mathf.Clamp01(t * 15), Mathf.Clamp01((ReactionHold + ReactionFade - t) / ReactionFade));
                item.Bubble.style.opacity = item.Destination.style.opacity = fade;
            }
        }
    }
}
