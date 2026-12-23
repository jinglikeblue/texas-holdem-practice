using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // The picker is a local, nonmodal control. Only a server-acknowledged emote
    // is displayed, including on the sender's own device.
    public sealed partial class PracticeGame
    {
        const float ReactionHold = RoomProtocol.ReactionHoldMs / 1000f, ReactionFade = RoomProtocol.ReactionFadeMs / 1000f;
        static readonly string[] ReactionLabels = { "催促", "鼓掌", "认可", "调侃", "中指", "倒拇指", "鲜花", "咖啡" };
        static readonly float[] ReactionDurations = { .92f, .76f, .65f, .82f, .66f, .72f, .98f, 1f };
        readonly Texture2D[] emotes = new Texture2D[RoomProtocol.ReactionCount];
        Texture2D reactionAtlas;
        bool atlasChecked;
        long lastReactionId;
        // One send gate per player, independent of the recipient's bubble.
        // A newer sender can replace that bubble without opening this gate.
        string pendingReaction, reactionQuery;
        double reactionReadyAt, reactionQueryAt;
        bool pendingStill;
        bool ReactionLocked => pendingReaction != null || Now < reactionReadyAt;
        Label cooldownText;
        int displayedTenths;
        Rect lockedArea, pickerArea;
        int lockedColumns;
        float lockedCell, countdownWidth;
        bool lockedPaged;
        readonly Dictionary<int, Rect> idleReactionFaces = new Dictionary<int, Rect>();
        int pickerPage;
        int AvailableReactions => room != null && room.SupportedReactions >= RoomProtocol.ReactionCount
            ? RoomProtocol.ReactionCount : RoomProtocol.OriginalReactions;
        readonly List<FloatingReaction> reactions = new List<FloatingReaction>();
        int pickedVisit;
        VisualElement picker, reactionLayer, selectedRim;

        sealed class FloatingReaction
        {
            public int From, To;
            public TableReaction Kind;
            public double Since, Duration;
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
                Pose = null;
                Frame = -1;
                Area = default;
            }
        }

        bool LiveSocial => OnlineTable && !retrying && !room.BetweenHands && room.HasHand &&
            (!View.Settled || payout?.ReceivingReactions == true);

        bool CanReactTo(RoomMember member) => LiveSocial && !Watching && member != null &&
            member.Visit != room.YouVisit && member.Connected && member.Seated && !member.Left && !member.Waiting;

        int SeatOf(int visit) => !OnlineTable || room.Visits == null || visit <= 0 ? -1 :
            Array.IndexOf(room.Visits, visit);

        // The picker and reduced-motion clients keep the independent stills.
        // Both the travelling image and the receiving bubble sample the atlas.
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

        void UpdateReactionPose(FloatingReaction item, float progress)
        {
            if (item.Pose == null) return;
            int row = (int)item.Kind - 1;
            if (item.Still)
            {
                if (item.Frame >= 0)
                {
                    item.Pose.image = ReactionStill(row);
                    item.Pose.uv = new Rect(0, 0, 1, 1);
                    item.Pose.MarkDirtyRepaint();
                    item.Frame = -1;
                }
                return;
            }
            if (!atlasChecked)
            {
                reactionAtlas = Resources.Load<Texture2D>("TableArt/ReactionAtlas");
                atlasChecked = true;
                if (reactionAtlas == null)
                    Debug.LogWarning("表情动效图集未加载，暂时使用静态表情");
            }
            if (reactionAtlas == null) return;
            const int columns = 16;
            int frame = Mathf.Clamp((int)(progress * columns), 0, columns - 1);
            if (frame == item.Frame) return;
            item.Frame = frame;
            item.Pose.image = reactionAtlas;
            item.Pose.scaleMode = ScaleMode.StretchToFill;
            // The PNG starts in the upper left, texture UVs in the lower left.
            item.Pose.uv = new Rect(frame / (float)columns, 1f - (row + 1f) / RoomProtocol.ReactionCount,
                1f / columns, 1f / RoomProtocol.ReactionCount);
            // Updating only the texture coordinates must invalidate the retained mesh.
            item.Pose.MarkDirtyRepaint();
        }

        void CloseReactionPicker()
        {
            picker?.RemoveFromHierarchy();
            selectedRim?.RemoveFromHierarchy();
            picker = selectedRim = null;
            cooldownText = null;
            pickerPage = pickedVisit = 0;
            if (shiftedResults) LayoutResults();
        }

        void ClearReactions()
        {
            CloseReactionPicker();
            foreach (var entry in reactions) entry.Remove();
            reactions.Clear();
            pendingReaction = reactionQuery = null;
            idleReactionFaces.Clear();
        }

        // Only the room/connection boundary resets the event stream. A new
        // deal may change every drawing index while both visits remain seated.
        void SyncReactionState(RoomMessage next)
        {
            bool changed = room == null || room.Code != next.Code;
            bool refresh = changed || retrying || room.YouVisit != next.YouVisit;
            if (changed || retrying) ClearReactions();
            if (changed) lastReactionId = 0;
            if (refresh)
            {
                pendingReaction = reactionQuery = null;
                reactionReadyAt = Now + RemainingReactionSeconds(next);
            }
            // Legacy services only support a regular sync. No action request
            // is retried, even if the original acknowledgement was lost.
            else if (!next.HasReactionCooldown && reactionQuery != null && (next.Earlier != null || !next.HasHand))
                pendingReaction = reactionQuery = null;
            if (room == null || room.Hand != next.Hand || !next.HasHand ||
                next.BetweenHands || room.Watching != next.Watching) CloseReactionPicker();
            for (int i = reactions.Count - 1; i >= 0; i--)
            {
                var item = reactions[i];
                if (Present(next, item.From) && Present(next, item.To)) continue;
                item.Remove();
                reactions.RemoveAt(i);
            }
        }

        static bool Present(RoomMessage state, int visit)
        {
            foreach (var member in state.Members)
                if (member.Visit == visit) return member.Connected && !member.Left;
            return false;
        }

        static double RemainingReactionSeconds(RoomMessage msg) => !msg.HasReactionCooldown ? 0 :
            Mathf.Clamp(msg.ReactionCooldownMs, 0, RoomProtocol.ReactionDurationMs(530, false)) / 1000d;

        void ReceiveReactionStatus(RoomMessage packet)
        {
            if (room == null || pendingReaction == null) return;
            if (packet.HasReactionCooldown && (packet.Code != room.Code || packet.YouVisit != room.YouVisit ||
                string.IsNullOrEmpty(packet.RequestId) ||
                (packet.RequestId != pendingReaction && packet.RequestId != reactionQuery))) return;
            pendingReaction = reactionQuery = null;
            reactionReadyAt = Now + RemainingReactionSeconds(packet);
            if (packet.Type == "reaction-error" && !string.IsNullOrEmpty(packet.Message)) Notify(packet.Message);
        }

        void CheckReactionAck()
        {
            if (pendingReaction == null || Now < reactionQueryAt || retrying || connecting ||
                wire == null || wire.Closed || room == null) return;
            reactionQuery ??= Guid.NewGuid().ToString("N");
            reactionQueryAt = Now + 3;
            SendRoom(new RoomCommand { Op = room.HasReactionCooldown ? "reactionStatus" : "sync", Id = reactionQuery });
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
            if (ReactionLocked) return;
            if (pickedVisit != visit || !CanReactTo(FindVisit(visit)) || SeatOf(visit) < 0 ||
                (int)kind < 1 || (int)kind > AvailableReactions || wire == null || wire.Closed || connecting)
            {
                CloseReactionPicker();
                return;
            }
            // Close the gate before sending, so a second pointer (even on a
            // different player) cannot submit while the first echo is in flight.
            pendingReaction = Guid.NewGuid().ToString("N");
            pendingStill = MotionOff;
            reactionQueryAt = Now + (room.HasReactionCooldown ? 2.5 : 4);
            CloseReactionPicker();
            SendRoom(new RoomCommand { Op = "reaction", Id = pendingReaction, ReactionStill = pendingStill,
                ReactionTravelMs = ReactionTravel(room.YouVisit, visit),
                Hand = room.Hand, Reaction = kind, TargetVisit = visit });
        }

        int ReactionTravel(int from, int to)
        {
            int a = SeatOf(from), b = SeatOf(to);
            if (a < 0 || b < 0) return RoomProtocol.ReactionFlightMs(0);
            float distance = Vector2.Distance(faceRegions[a].center, faceRegions[b].center);
            return RoomProtocol.ReactionFlightMs(Mathf.RoundToInt(260 + distance * .42f));
        }

        // The countdown rounds up so zero never appears in a locked menu.
        void RefreshReactionPicker()
        {
            if (picker == null || cooldownText == null) return;
            if (!ReactionLocked) { BuildReactionPicker(); return; }
            WriteCooldownText();
        }

        void WriteCooldownText()
        {
            int tenths = pendingReaction == null ? Math.Max(1, (int)Math.Ceiling((reactionReadyAt - Now) * 10)) :
                reactionQuery == null ? -1 : -2;
            if (displayedTenths == tenths) return;
            displayedTenths = tenths;
            bool tall = countdownWidth < 60;
            if (tenths < 0)
                cooldownText.text = tall ? "…" : reactionQuery != null ? "同步中" : "发送中";
            else
            {
                string left = (tenths / 10d).ToString("0.0", CultureInfo.InvariantCulture);
                string message = countdownWidth >= 148 ? "播放中 · 还需 " : countdownWidth >= 84 ? "还需 " : "";
                cooldownText.text = tall ? left + "秒" : message + left + " 秒";
            }
        }

        void BuildReactionPicker()
        {
            if (pickedVisit == 0) return;
            int visit = pickedVisit, seat = SeatOf(visit);
            var player = FindVisit(visit);
            if (seat < 0 || modal != Window.None || reactionLayer == null || !CanReactTo(player)) { CloseReactionPicker(); return; }
            bool locked = ReactionLocked;
            bool unlockHere = !locked && picker != null && cooldownText != null;
            float footer = locked ? (portrait || compact ? 22 : 27) : 0;

            // Replacing a page happens without a full table redraw. Detach the
            // previous controls before adding new hit targets to this layer.
            picker?.RemoveFromHierarchy();
            selectedRim?.RemoveFromHierarchy();
            cooldownText = null;
            if (shiftedResults) LayoutResults();
            Rect face = faceRegions[seat];
            selectedRim = Box(reactionLayer, face.x - 3, face.y - 3, face.width + 6, face.height + 6, Clear, face.width);
            Border(selectedRim, Hex(0xFFE2A0), 2);
            int columns;
            float cell;
            bool paged;
            Rect area;
            if (unlockHere)
            {
                // Remove the footer without moving any target under a pointer.
                area = lockedArea;
                columns = lockedColumns;
                cell = lockedCell;
                paged = lockedPaged;
            }
            else area = AnchoredPicker(seat, footer, out columns, out cell, out paged);
            if (area.width == 0) { CloseReactionPicker(); return; }
            pickerArea = area;
            // The narrowest 2x2 layout puts the page arrow beside the timer.
            // Both stay in the same strip until the next full layout.
            bool narrowPage = paged && columns == 2 && area.width < 2 * (cell + 2) + 7;
            if (winners != null && Array.Exists(spots.Results, r => area.Overlaps(r))) LayoutResults(area);
            int count = paged ? RoomProtocol.OriginalReactions : AvailableReactions;
            if (!paged) pickerPage = 0;
            picker = Box(reactionLayer, area.x, area.y, area.width, area.height, FlatUI.Paper, 10);
            picker.name = "reaction-picker";
            picker.pickingMode = PickingMode.Position;
            PointToFace(picker, face, area);
            foreach (var item in reactions)
            {
                if (item.Bubble == null || !pickerArea.Overlaps(item.Area)) continue;
                // Re-anchor in the same UI event, preserving age and visit,
                // even if the next game update is delayed.
                Rect targetFace = ReactionFace(item.To);
                item.Remove();
                if (targetFace.width > 0)
                    ShowReaction(item, targetFace, (float)(Now - item.Since) - (item.Still ? 0 : item.Travel));
            }
            picker.BringToFront();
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
                var image = Emoji(option, kind, (cell - icon - 2) / 2, (cell - icon - 2) / 2, icon);
                if (locked)
                {
                    option.SetEnabled(false);
                    option.style.backgroundColor = Hex(0xE7EAE6);
                    Border(option, Hex(0xDDE2DE));
                    image.image = GrayArtwork(ReactionStill(index));
                    // The icon is already grayscale. Avoid double attenuation
                    // from the theme's disabled button opacity and the image.
                    option.style.opacity = 1;
                    image.style.opacity = .84f;
                }
            }
            if (locked)
            {
                lockedArea = area;
                if (!narrowPage) lockedArea.height -= footer;
                lockedColumns = columns;
                lockedCell = cell;
                lockedPaged = paged;
                var color = Hex(0x755326);
                countdownWidth = area.width - (narrowPage ? 26 : 0);
                float font = countdownWidth >= 176 ? 14 : countdownWidth >= 116 ? 12 : countdownWidth < 45 ? 10 : 11;
                float watch = font + 1;
                bool showClock = countdownWidth >= 60;
                float margin = showClock ? watch + 4 : 0;
                float lineHeight = narrowPage ? 28 : footer;
                float lineY = area.height - lineHeight;
                if (showClock)
                {
                    float group = (countdownWidth >= 148 ? 10.1f : countdownWidth >= 84 ? 6.1f : 3.9f) * font + margin;
                    SmallClock(picker, Mathf.Max(3, (countdownWidth - group) / 2), lineY + (lineHeight - watch) * .5f - 1, watch, color);
                }
                cooldownText = Text(picker, "", margin, lineY - 1, countdownWidth - margin, lineHeight,
                    font, color, TextAnchor.MiddleCenter, true);
                cooldownText.name = "reaction-cooldown";
                displayedTenths = 0;
                WriteCooldownText();
            }
            if (!paged) return;
            bool vertical = columns == 1;
            float x = narrowPage ? area.width - 26 : vertical ? 4 : 4 + columns * (cell + 2);
            float y = narrowPage ? area.height - 26 : vertical ? 4 + count * (cell + 2) : 4;
            float h = narrowPage ? 23 : area.height - footer - y - 4;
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
        Rect AnchoredPicker(int seat, float footer, out int columns, out float cell, out bool paged)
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
                for (int mode = 0; mode < (available > 4 ? (footer > 0 ? 6 : 5) : 2); mode++)
                {
                    bool split = mode >= 2;
                    int count = split ? 4 : available;
                    int cols = mode == 4 ? 1 : mode % 2 == 0 ? 4 : 2;
                    float arrow = split ? Mathf.Max(24, size - 8) + 2 : 0;
                    float w = cols * (size + 2) + 6 + (cols > 1 && mode != 5 ? arrow : 0);
                    float h = (count / cols) * (size + 2) + 6 + (cols == 1 ? arrow : 0) + (mode == 5 ? 28 : footer);
                    if (w > tableWidth - 6 || h > tableHeight - 6) continue;
                    float penalty = shrink * 9 + (split ? 16 : 0) + mode;
                    // Prefer a row wide enough for the full remaining-time
                    // prompt. A collision always outweighs this preference.
                    if (footer > 0 && w < 118) penalty += 18;
                    if (mode == 5) penalty += 10;
                    // The smallest layout is a last resort for a fully exposed
                    // nine-player board. Keep the four choices together.
                    if (footer == 0 && shrink == 5 && !split && available > 4) continue;
                    if (bestCost <= penalty) continue;
                    for (int side = 0; side < 4; side++)
                    {
                        bool beside = side % 2 == 0;
                        float sign = (side < 2 ? 1 : -1) * (beside ? inward : vertical);
                        // During settlement an award may sit directly against the
                        // face. Also examine the first unoccupied strip behind it.
                        int bands = footer > 0 ? 5 : winners == null ? 2 : 4;
                        for (int band = 0; band < bands; band++)
                        {
                            float gap = band == 0 ? 7 : band == 1 ? 3 : band == 2 ? 24 : band == 3 ? 43 : 63;
                            float baseCost = penalty + side * 1.5f + band * 4;
                            if (baseCost >= bestCost) continue;
                            int steps = shrink >= 4 ? 24 : 8;
                            for (int step = -steps; step <= steps; step++)
                            {
                                float shift = step / (float)steps;
                                float cost = baseCost + Mathf.Abs(shift) * 4.8f;
                                if (cost >= bestCost) continue;
                                // Offset past the corner as well as along the
                                // edge. A taller locked picker otherwise sits
                                // on the next avatar in a nine-player portrait.
                                float reach = footer > 0 ? 1.35f : .55f;
                                float x = c.x - w / 2 + (beside ? sign * (anchor.width / 2 + w / 2 + gap) : shift * (w + anchor.width * reach) * .5f);
                                float y = c.y - h / 2 + (beside ? shift * (h + anchor.height * reach) * .5f : sign * (anchor.height / 2 + h / 2 + gap));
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
            float bubbleCost = 0;
            foreach (var item in reactions)
                if (item.Bubble != null && item.Area.Overlaps(rect)) bubbleCost = 130;
            if (SpaceIsFree(rect, true)) return bubbleCost;
            float cost = 70 + bubbleCost;
            if (OverlapsQuickSeat(rect)) cost += 650;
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

        static void PointToFace(VisualElement bubble, Rect face, Rect rect, bool pinTail = false)
        {
            float w = rect.width, h = rect.height;
            var direction = face.center - rect.center;
            if (direction.sqrMagnitude > 1)
            {
                // The picker points along its centre line. For a delivered
                // reaction, use the closest edge even if the label is off-centre.
                bool horizontal = Mathf.Abs(direction.x) / w > Mathf.Abs(direction.y) / h;
                if (pinTail) horizontal = Mathf.Abs(direction.x) - w / 2 > Mathf.Abs(direction.y) - h / 2;
                float edge = horizontal ? Mathf.Sign(direction.x) * w / 2 : Mathf.Sign(direction.y) * h / 2;
                float ax = horizontal ? edge : Mathf.Clamp(pinTail ? direction.x : direction.x * edge / direction.y, 9 - w / 2, w / 2 - 9);
                float ay = horizontal ? Mathf.Clamp(pinTail ? direction.y : direction.y * edge / direction.x, 8 - h / 2, h / 2 - 8) : edge;
                var anchor = new Vector2(ax, ay);
                var normal = horizontal ? new Vector2(-2 * Mathf.Sign(ax), 0) : new Vector2(0, -2 * Mathf.Sign(ay));
                var half = horizontal ? new Vector2(0, 6) : new Vector2(6, 0);
                var tail = anchor + new Vector2(w / 2, h / 2);
                var toward = direction - anchor;
                float length = pinTail ? Mathf.Clamp(toward.magnitude - face.width / 2, 0, 9) : 9;
                var tip = tail + toward.normalized * length;
                if (pinTail) bubble.style.transformOrigin = new TransformOrigin(tail.x, tail.y, 0);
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
            if (area.xMin < 2 || area.yMin < 2 || area.xMax > tableWidth - 2 || area.yMax > tableHeight - 2)
                return false;
            if (!isPicker && picker != null && area.Overlaps(pickerArea)) return false;
            if (!isPicker)
                foreach (var other in reactions) if (other.Bubble != null && area.Overlaps(other.Area)) return false;
            // In an idle quick room the same visits sit around a smaller
            // table. The old hand's board and payout rectangles no longer apply.
            if (View == null)
            {
                if (area.Overlaps(new Rect(tableWidth * .5f - 88, tableHeight * .5f - 31, 176, 62))) return false;
                foreach (var face in idleReactionFaces.Values)
                    if (area.Overlaps(face)) return false;
                return true;
            }
            if (CoversTool(area) || OverlapsQuickSeat(area) ||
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
            return true;
        }

        bool BubbleFits(Rect area) => SpaceIsFree(area, false);

        Rect FindBubbleSpace(Rect face, float width, float height)
        {
            return TableLayout.AttachedReaction(face, width, height, tableWidth, tableHeight, BubbleFits);
        }

        // The vertical variant fits between exposed hands. Keep the shortest
        // row for the sliver between a result label and the public cards.
        static readonly Vector2[] TightBubbleSizes = {
            new Vector2(60, 22), new Vector2(44, 22), new Vector2(24, 36), new Vector2(44, 18)
        };

        // Compare compact shapes by the distance of their tails from the
        // highlighted circle, not their centres.
        Rect TightBubble(Rect face)
        {
            var c = face.center;
            Rect best = default;
            float nearest = float.MaxValue;
            for (int pass = 0; pass < TightBubbleSizes.Length; pass++)
            {
                float width = TightBubbleSizes[pass].x, height = TightBubbleSizes[pass].y;
                var attached = FindBubbleSpace(face, width, height);
                if (attached.width > 0) return attached;
                // Only expand past the immediate neighbourhood if a full
                // showdown has left no room even for a compact label.
                float reach = pass == TightBubbleSizes.Length - 1 && best.width == 0 ?
                    Mathf.Max(tableWidth, tableHeight) : face.width / 2 + 30;
                // Use a common grid for every shape, so a half-pixel shift in
                // a seat cannot skip a narrow gap found by a smaller shape.
                float xMin = Mathf.Max(4, Mathf.Floor((c.x - reach - width) / 2) * 2);
                float yMin = Mathf.Max(4, Mathf.Floor((c.y - reach - height) / 2) * 2);
                float xMax = Mathf.Min(tableWidth - width - 4, c.x + reach);
                float yMax = Mathf.Min(tableHeight - height - 4, c.y + reach);
                for (float y = yMin; y <= yMax; y += 2)
                for (float x = xMin; x <= xMax; x += 2)
                {
                    var area = new Rect(x, y, width, height);
                    float dx = Mathf.Max(0, Mathf.Abs(area.center.x - c.x) - width / 2 + 9);
                    float dy = Mathf.Max(0, Mathf.Abs(area.center.y - c.y) - height / 2 + 8);
                    float distance = dx * dx + dy * dy;
                    if (distance >= nearest || !BubbleFits(area)) continue;
                    nearest = distance;
                    best = area;
                }
                if (Mathf.Sqrt(nearest) <= face.width / 2 + 14) break;
            }
            return best;
        }

        void BindTableReactions(float x, float width, float height)
        {
            idleReactionFaces.Clear();
            if (!OnlineTable || retrying) return;
            // This overlay shares the table's origin but is above its sibling
            // corner tools. Even the tightest popup keeps all four hit targets.
            reactionLayer = Box(canvas, x, Header, width, height, Clear);
            BindReactionLayer();
        }

        void BeginIdleReactions(VisualElement mat, float width, float height)
        {
            idleReactionFaces.Clear();
            tableWidth = width;
            tableHeight = height;
            reactionLayer = Box(mat, 0, 0, width, height, Clear);
        }

        void BindIdleReactionFace(int visit, Rect area) => idleReactionFaces[visit] = area;

        void EndIdleReactions()
        {
            reactionLayer.BringToFront();
            BindReactionLayer();
        }

        void BindReactionLayer()
        {
            reactionLayer.name = "table-reactions";
            // Drop old elements and geometry only. The absolute time and the
            // original identities survive an orientation change or redraw.
            foreach (var item in reactions) item.Remove();
        }

        Rect ReactionFace(int visit)
        {
            if (!OnlineTable) return idleReactionFaces.TryGetValue(visit, out var area) ? area : default;
            int i = SeatOf(visit);
            return i < 0 ? default : faceRegions[i];
        }

        void ReceiveReaction(RoomMessage packet)
        {
            if (room == null || retrying || packet.Code != room.Code ||
                packet.SenderVisit == packet.TargetVisit || (int)packet.Reaction < 1 ||
                (int)packet.Reaction > AvailableReactions ||
                (packet.ReactionId > 0 && packet.ReactionId <= lastReactionId)) return;
            bool own = packet.SenderVisit == room.YouVisit;
            if (own && packet.HasReactionCooldown && packet.RequestId != pendingReaction) return;
            if (!own && packet.Hand != room.Hand) return;
            if (packet.ReactionId > 0) lastReactionId = packet.ReactionId;
            int travel = packet.HasReactionCooldown ? RoomProtocol.ReactionFlightMs(packet.ReactionTravelMs) :
                ReactionTravel(packet.SenderVisit, packet.TargetVisit);
            bool still = own && pendingReaction != null ? pendingStill : MotionOff;
            double now = Now, duration = RoomProtocol.ReactionDurationMs(travel, still) / 1000d;
            if (own)
            {
                pendingReaction = reactionQuery = null;
                reactionReadyAt = now + Math.Max(duration, RemainingReactionSeconds(packet));
            }
            if (!Present(room, packet.SenderVisit) || !Present(room, packet.TargetVisit)) return;
            // Keep independent destinations, but never stack two bubbles on one face.
            for (int j = reactions.Count - 1; j >= 0; j--)
                if (reactions[j].To == packet.TargetVisit)
                {
                    reactions[j].Remove();
                    reactions.RemoveAt(j);
                }
            reactions.Add(new FloatingReaction {
                From = packet.SenderVisit, To = packet.TargetVisit, Kind = packet.Reaction,
                Travel = travel / 1000f, Since = now, Duration = duration, Still = still
            });
        }

        void UpdateReactions()
        {
            CheckReactionAck();
            if (pickedVisit != 0 && (!LiveSocial || !CanReactTo(FindVisit(pickedVisit))))
                CloseReactionPicker();
            else RefreshReactionPicker();
            double now = Now;
            for (int j = reactions.Count - 1; j >= 0; j--)
            {
                var item = reactions[j];
                if (room == null || retrying || now >= item.Since + item.Duration ||
                    !Present(room, item.From) || !Present(room, item.To))
                {
                    item.Remove();
                    reactions.RemoveAt(j);
                    continue;
                }
                if (reactionLayer == null) continue;
                Rect from = ReactionFace(item.From), to = ReactionFace(item.To);
                if (from.width <= 0 || to.width <= 0) continue;
                // OS accessibility changes stop motion immediately. They do
                // not shorten the timer already agreed with the server.
                item.Still |= systemStill;
                float age = (float)(now - item.Since);
                float flight = item.Still ? 0 : item.Travel;
                if (age < flight) FlyReaction(item, from, to, age / flight);
                else ShowReaction(item, to, age - flight);
            }
            if (picker != null && picker.parent == reactionLayer) picker.BringToFront();
        }

        // Shallow quadratic arc normal to the avatar-to-avatar line. Progress
        // along that line is monotone, including for vertical or adjacent seats.
        void FlyReaction(FloatingReaction item, Rect from, Rect to, float t)
        {
            float size = portrait || compact ? 32 : 48;
            if (item.Flying == null)
            {
                item.Pose = Emoji(reactionLayer, item.Kind, -size / 2, -size / 2, size);
                item.Flying = item.Pose;
                item.Flying.name = "reaction-flight-" + item.To;
            }
            UpdateReactionPose(item, t);
            item.Flying.transform.position = TableLayout.ReactionPoint(from.center, to.center, t, tableWidth, tableHeight, size);
        }

        void ShowReaction(FloatingReaction item, Rect face, float t)
        {
            if (item.Flying != null) { item.Flying.RemoveFromHierarchy(); item.Flying = null; }
            if (item.Bubble == null)
            {
                bool small = compact || portrait;
                string nick = FindVisit(item.From)?.Nick ?? "";
                float fs = small ? 13 : 17, h = small ? 35 : 45;
                float icon = h - 9;
                // Mixed names can contain many narrow digits. FitNickname
                // measures the final glyphs after the label is attached.
                float units = 0;
                foreach (char ch in nick)
                    units += ch >= 128 ? 1f : ch >= '0' && ch <= '9' ? .56f : .8f;
                float w = Mathf.Max(small ? 70 : 86, icon + 16 + Mathf.Ceil(fs * units));
                Rect rect = FindBubbleSpace(face, w, h);
                if (rect.width == 0)
                {
                    h = small ? 29 : 38;
                    icon = h - 8;
                    fs = small ? 11 : 14;
                    w = Mathf.Max(small ? 70 : 85, icon + 14 + Mathf.Ceil((fs + 1.5f) * units));
                    rect = FindBubbleSpace(face, w, h);
                }
                bool stacked = false;
                if (rect.width == 0)
                {
                    // Stacking reclaims the icon's width for the sender name.
                    // The short row still fits between the top seats on a phone.
                    stacked = true;
                    fs = 11;
                    w = Mathf.Clamp(Mathf.Ceil(fs * units) + 12, 46, face.width + 12);
                    h = 40;
                    icon = 22;
                    rect = FindBubbleSpace(face, w, h);
                }
                if (rect.width == 0 && w > 44)
                {
                    w = 44;
                    rect = FindBubbleSpace(face, w, h);
                }
                if (rect.width == 0)
                {
                    // Many simultaneous senders can fill the felt. Prefer a
                    // short bubble over covering an exposed hand or its award.
                    rect = TightBubble(face);
                    if (rect.width == 0) return;
                    w = rect.width;
                    h = rect.height;
                    stacked = h > w;
                    icon = stacked ? 18 : 16;
                }
                item.Area = rect;
                var bubble = Box(reactionLayer, rect.x, rect.y, w, h, FlatUI.Paper, 11);
                bubble.name = "reaction-bubble-" + item.To;
                var halo = Box(reactionLayer, face.x - 3, face.y - 3, face.width + 6, face.height + 6, Clear, face.width);
                Border(halo, Hex(0xFFDB89), small ? 2 : 3);
                halo.name = "reaction-destination-" + item.To;
                item.Destination = halo;
                bubble.BringToFront();
                PointToFace(bubble, face, rect, pinTail:true);
                // Keep the icon on the recipient's side of a long label.
                bool iconFirst = !stacked && rect.center.x > face.center.x;
                float labelW = stacked ? w - 4 : w - icon - 12;
                var sender = Text(bubble, nick, stacked ? 2 : iconFirst ? icon + 7 : 5, stacked ? h - 17 : 0, labelW, stacked ? 15 : h,
                    fs, Ink, TextAnchor.MiddleCenter, true);
                sender.name = "reaction-sender";
                FitNickname(sender, nick, labelW, fs, true);
                item.Pose = Emoji(bubble, item.Kind, stacked ? (w - icon) / 2 : iconFirst ? 5 : w - icon - 5,
                    stacked ? 2 : (h - icon) / 2, icon);
                item.Frame = -1;
                item.Bubble = bubble;
            }
            // Two complete actions, one in each half of the hold. Settle on
            // the last frame between actions and during fade-out.
            float elapsed = t >= ReactionHold ? ReactionHold : t % (ReactionHold / 2);
            UpdateReactionPose(item, elapsed / ReactionDurations[(int)item.Kind - 1]);
            if (item.Still)
            {
                item.Bubble.transform.scale = Vector3.one;
                item.Bubble.style.opacity = item.Destination.style.opacity = 1;
            }
            else
            {
                float enter = Mathf.Clamp01(t / .26f);
                item.Bubble.transform.scale = Vector3.one * (1 - .28f * (1 - enter) * Mathf.Cos(enter * Mathf.PI * 2));
                // The flying pose is removed this frame. Show its replacement
                // at once, including when the landing coincides with a new hand.
                float fade = Mathf.Clamp01((ReactionHold + ReactionFade - t) / ReactionFade);
                item.Bubble.style.opacity = item.Destination.style.opacity = fade;
            }
        }
    }
}
