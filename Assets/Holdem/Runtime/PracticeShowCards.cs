using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // A public disclosure is transient. Never insert it in Seat, a hand frame,
    // the private preview cache, or a score. In particular Slot 2 can stand alone.
    public sealed partial class PracticeGame
    {
        sealed class ShownFace
        {
            public int Value = Cards.Hidden;
            public double Start = double.NegativeInfinity;
            public float Duration;
            public Vector2 Previous;
            public bool Sliding;
        }

        sealed class ShownPair
        {
            public readonly ShownFace[] Cards = { new ShownFace(), new ShownFace() };
            public int Mask => (Cards[0].Value < 0 ? 0 : 1) | (Cards[1].Value < 0 ? 0 : 2);
        }

        readonly Dictionary<int, ShownPair> shownByVisit = new Dictionary<int, ShownPair>();
        readonly List<ShowFlight> showFlights = new List<ShowFlight>();
        string showHandKey, showRequest;
        int showHand, showOwner, showPending;
        double showSyncAt;
        float shownWidth, shownHeight;

        bool ShowTable => OnlineTable && room != null && room.SupportsShow && room.HasHand &&
            !room.BetweenHands && !retrying && View.Settled && payout != null;
        bool ShowWindow => ShowTable && payout.SecondsLeft > 0;
        bool CanShowPocket => ShowWindow && !Watching && !AwayNow && !awayRequest && !waitingForQuickExit &&
            room.Visits != null && room.Visits.Length > 0 && room.Visits[0] == room.YouVisit &&
            MyMember?.Seated == true && (View.Seats[0].Folded || !(View.Showdown || View.AllInRevealed));

        int ShownMask(int seat)
        {
            if (!ShowWindow || room.Visits == null || seat >= room.Visits.Length) return 0;
            return shownByVisit.TryGetValue(room.Visits[seat], out var pair) ? pair.Mask : 0;
        }

        void ClearShownCards()
        {
            showRequest = showHandKey = null;
            showPending = showHand = showOwner = 0;
            shownByVisit.Clear();
            showFlights.Clear();
        }

        // Sync and reconnect may carry a complete public snapshot even when
        // no poker action advanced the hand revision. Never replay that throw.
        void SyncShownCards(RoomMessage state, bool sync)
        {
            if (sync || !state.SupportsShow || state.Hand != showHand ||
                showOwner != state.YouVisit || state.HandKey != showHandKey ||
                !state.HasHand || state.BetweenHands)
                ClearShownCards();
            if (!state.SupportsShow || !state.HasHand || state.BetweenHands || state.Frame?.Settled != true) return;
            showHandKey = state.HandKey;
            showHand = state.Hand;
            showOwner = state.YouVisit;
            MergeShown(state, state.Shown, 0, false);
        }

        void ReceiveShow(RoomMessage packet)
        {
            if (!ShowTable || packet.Code != room.Code || packet.Hand != room.Hand ||
                packet.Revision != room.Revision || payout.AwaitingServer ||
                (payout.FullyPaid && payout.SecondsLeft == 0)) return;
            bool mine = showRequest != null && packet.RequestId == showRequest;
            if (packet.Type == "show-error")
            {
                if (!mine) return;
                showRequest = null;
                showPending = 0;
                Notify(string.IsNullOrEmpty(packet.Message) ? "当前无法秀牌" : packet.Message);
                return;
            }
            if (packet.SenderVisit <= 0) return;
            float remaining = payout.HoldRemaining - payout.ServerDelta(room.AgeMs, ElapsedSinceRoom);
            MergeShown(room, packet.Shown, packet.SenderVisit, remaining >= .6f && !MotionOff);
        }

        void MergeShown(RoomMessage state, ShownCard[] items, int sender, bool animate)
        {
            if (items == null || state.Visits == null || state.Frame?.Seats == null) return;
            // Events contain the sender's cumulative mask. Only a newly added
            // position may move; duplicates and stale subsets are harmless.
            double start = Now;
            foreach (var item in items)
            {
                if (item == null || item.Visit <= 0 || (sender != 0 && sender != item.Visit) ||
                    item.Slot < 1 || item.Slot > 2 || (uint)item.Card >= 52) continue;
                int i = Array.IndexOf(state.Visits, item.Visit);
                if (i < 0 || i >= state.Frame.Seats.Length ||
                    !Array.Exists(state.Members, m => m.Visit == item.Visit && m.Seated && !m.Left)) continue;
                Seat player = state.Frame.Seats[i];
                if (!player.Folded && (state.Frame.Showdown || state.Frame.AllInRevealed)) continue;
                if (item.Visit == state.YouVisit && (item.Slot == 1 ? player.First : player.Second) != item.Card) continue;
                if (!shownByVisit.TryGetValue(item.Visit, out var pair))
                    shownByVisit.Add(item.Visit, pair = new ShownPair());
                var face = pair.Cards[item.Slot - 1];
                if (face.Value != Cards.Hidden) continue;
                face.Value = item.Card;
                dirty = true;
                if (!animate) continue;
                face.Start = start;
                face.Duration = .42f;
                var other = pair.Cards[2 - item.Slot];
                if (other.Value == Cards.Hidden) continue;
                if (other.Start == start)
                {
                    pair.Cards[0].Duration = pair.Cards[1].Duration = .38f;
                    pair.Cards[1].Start += .04;
                }
                else if (other.Start + other.Duration <= start && item.Visit != state.YouVisit)
                {
                    other.Sliding = true;
                    other.Start = start;
                    other.Duration = .16f;
                }
            }
            if (showRequest != null && shownByVisit.TryGetValue(state.YouVisit, out var own) &&
                (own.Mask & showPending) == showPending)
            {
                showRequest = null;
                showPending = 0;
                dirty = true;
            }
        }

        void SubmitShow(int mask)
        {
            if (!CanShowPocket || !CanSendMove || modal != Window.None || ExitOverlay ||
                showRequest != null || (mask & ShownMask(0)) != 0 ||
                payout.HoldRemaining <= payout.ServerDelta(room.AgeMs, ElapsedSinceRoom)) return;
            showRequest = Guid.NewGuid().ToString("N");
            showPending = mask;
            showSyncAt = Now + 1.4;
            SendRoom(new RoomCommand { Op = "show", Code = room.Code, Hand = room.Hand,
                Revision = room.Revision, TargetVisit = room.YouVisit, Id = showRequest, ShowMask = mask });
            dirty = true;
        }

        void TickShownCards()
        {
            if (!ShowTable || (payout.FullyPaid && !ShowWindow))
            {
                if (showHand != 0 || showRequest != null || shownByVisit.Count != 0) ClearShownCards();
                return;
            }
            if (showRequest != null && Now >= showSyncAt && CanSendMove)
            {
                // A lost acknowledgement is resolved by a snapshot, never by
                // re-sending an irreversible show request.
                showSyncAt = double.PositiveInfinity;
                SendRoom(new RoomCommand { Op = "sync" });
            }
            for (int i = showFlights.Count - 1; i >= 0; i--)
                if (showFlights[i].Pose(Now, MotionOff)) showFlights.RemoveAt(i);
        }

        // Reserve all three slots for the entire hold. A rapid second click on
        // the left button must never land on the newly enabled right card.
        void ShowEndBar(VisualElement bar, float w, float h, string result, string detail, string balance, Color delta)
        {
            const string warning = "点击即公开，无法撤回";
            float x, y, width, bh;
            if (compact)
            {
                x = 12;
                width = w - 2 * x;
                bh = 46;
                y = h - 138;
                float first = (y - 174) * .5f;
                Text(bar, result, x, first, width, 45, 16, Gold, TextAnchor.MiddleCenter, true)
                    .style.whiteSpace = WhiteSpace.Normal;
                Text(bar, detail, x, first + 47, width, 46, 14, White).style.whiteSpace = WhiteSpace.Normal;
                FitNickname(Text(bar, balance, x, first + 96, width, 35, 18, delta, TextAnchor.MiddleCenter, true),
                    balance, width, 18, false);
                Box(bar, x, y - 42, width, 1, Line);
                dealLabel = Text(bar, "", x, y - 39, width, 35, 14, Mint, TextAnchor.MiddleCenter, true);
                Text(bar, warning, x, y + 102, width, 30, 13, Muted);
            }
            else
            {
                width = portrait ? w - 28 : Mathf.Min(w * .37f, 542);
                x = (w - width) / 2;
                y = h - (portrait ? 66 : 72);
                bh = 52;
                float left = portrait ? x : 36;
                float available = portrait ? width * .65f : x - left - 18;
                float fs = portrait ? 18 : 23;
                FitNickname(Left(bar, result, left, portrait ? 8 : 14, available, 42, fs, Gold, true),
                    result, available, fs, true);
                Left(bar, detail, left, portrait ? 45 : 55, portrait ? width : available, 42,
                    portrait ? 14 : 17, White).style.whiteSpace = WhiteSpace.Normal;
                float cash = portrait ? width - available : available;
                FitNickname(Right(bar, balance, w - left - cash, portrait ? 8 : 0, cash, portrait ? 42 : h,
                    fs, delta, true), balance, cash, fs, false);
                if (portrait) Box(bar, x, y - 46, width, 1, Line);
                dealLabel = Left(bar, "", x, y - 38, width * .5f, 34, portrait ? 14 : 16, Mint, true);
                Right(bar, warning, x + width * .5f, y - 38, width * .5f, 34, portrait ? 13 : 15, Muted);
            }
            dealLabel.name = "next-deal";
            int mask = ShownMask(0);
            float gap = portrait || compact ? 7 : 10;
            if (mask == 3)
            {
                var done = Box(bar, x, y, width, compact ? bh * 2 + gap : bh, Hex(0x143B31), 9);
                Border(done, Hex(0x316F5C));
                Text(done, "两张已秀", 0, 0, width, compact ? bh * 2 + gap : bh,
                    portrait || compact ? 16 : 19, Mint, TextAnchor.MiddleCenter, true).name = "show-complete";
                return;
            }
            float cell = compact ? (width - gap) / 2 : (width - 2 * gap) / 3;
            for (int slot = 1; slot <= 3; slot++)
            {
                bool bottom = compact && slot == 3;
                float bx = bottom ? x : x + (slot - 1) * (cell + gap);
                float by = bottom ? y + bh + gap : y, bw = bottom ? width : cell;
                string name = slot == 1 ? "show-left" : slot == 2 ? "show-right" : "show-both";
                string side = slot == 1 ? "左牌" : "右牌";
                bool used = (mask & slot) != 0;
                string caption = slot == showPending ? "发送中…" :
                    slot == 3 ? (used ? "已秀 1 / 2" : "秀两张") :
                    used ? side + "已秀" : (mask == 0 ? "秀" : "补秀") + side;
                var button = Tap(bar, name, caption, bx, by, bw, bh, compact ? 14 : portrait ? 16 : 18, null);
                button.focusable = false;
                button.style.unityFontStyleAndWeight = FontStyle.Bold;
                if (used || showRequest != null)
                {
                    button.SetEnabled(false);
                    button.style.opacity = 1;
                    button.style.color = used && slot != 3 ? Mint : slot == showPending ? Gold : Muted;
                    button.style.backgroundColor = used && slot != 3 ? Hex(0x11332B) : Back;
                    Border(button, used && slot == 3 ? Clear : Line);
                }
                else
                {
                    BindShowClick(button, slot);
                    if (bw < 114 || mask != 0) continue;
                    // Illustrate original left / right position without any rank or suit.
                    float icon = portrait ? 18 : 22;
                    button.style.paddingLeft = icon + 6;
                    for (int k = 0; k < 2; k++)
                    {
                        bool lit = (slot & (1 << k)) != 0;
                        var mini = Box(button, (bw - icon - (portrait ? 57 : 63)) / 2 + k * icon * .56f,
                            (bh - icon * .72f) / 2 - 1, icon * .45f, icon * .70f, lit ? Gold : Clear, 2);
                        Border(mini, lit ? Gold : Muted);
                        mini.style.rotate = new Rotate(new Angle(k == 0 ? -7 : 7, AngleUnit.Degree));
                    }
                }
            }
        }

        // Use a fresh primary-pointer press and matching release, not Button's
        // synthetic click or keyboard submit. Leaving the hit area cancels it.
        void BindShowClick(Button button, int mask)
        {
            int pointer = -1;
            var hand = LiveRecord;
            button.clickable = null;
            void Cancel()
            {
                if (pointer < 0) return;
                int id = pointer;
                pointer = -1;
                button.RemoveFromClassList("selected");
                if (button.HasPointerCapture(id)) button.ReleasePointer(id);
            }
            button.RegisterCallback<PointerDownEvent>(e =>
            {
                if (!e.isPrimary || e.button != 0 || pointer >= 0 || !button.enabledInHierarchy) return;
                pointer = e.pointerId;
                button.CapturePointer(pointer);
                button.AddToClassList("selected");
            });
            button.RegisterCallback<PointerMoveEvent>(e =>
            {
                if (pointer == e.pointerId && !button.worldBound.Contains(e.position)) Cancel();
            });
            button.RegisterCallback<PointerCancelEvent>(e => { if (e.pointerId == pointer) Cancel(); });
            button.RegisterCallback<PointerCaptureOutEvent>(e => { if (e.pointerId == pointer) Cancel(); });
            button.RegisterCallback<PointerUpEvent>(e =>
            {
                if (e.pointerId != pointer) return;
                Cancel();
                if (e.button == 0 && button.panel != null && LiveRecord == hand &&
                    button.worldBound.Contains(e.position)) SubmitShow(mask);
            });
        }

        // One physical card, one gesture clock. A second disclosure moves the
        // old face aside; it does not turn it over a second time.
        sealed class ShowFlight
        {
            public ShownFace Card;
            public Paper Sheet;
            public Label Stamp;
            public Vector2 Source, Arc;
            public float Tilt, InitialSize;
            public bool FaceUp;

            public bool Pose(double now, bool still)
            {
                float t = still || Card.Duration <= 0 ? 1 :
                    Mathf.Clamp01((float)(now - Card.Start) / Card.Duration);
                var spot = Sheet.Spot;
                if (Card.Sliding)
                    Sheet.Pose(Vector2.Lerp(Card.Previous, spot.Center, Mathf.SmoothStep(0, 1, t)), spot.Angle, 1, 0);
                else
                {
                    // Lift, peel from the edge, spread the fan, then a short
                    // decelerating slide in contact with the felt.
                    float fly = Mathf.InverseLerp(.11f, .82f, t);
                    float lift = Mathf.Sin(Mathf.PI * Mathf.InverseLerp(0, .82f, t));
                    float slide = Mathf.InverseLerp(.82f, 1, t);
                    float flip = FaceUp ? 1 : Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.17f, .58f, t));
                    var direction = (spot.Center - Source).normalized;
                    var contact = spot.Center - direction * (.115f * spot.Width * (1 - slide) * (1 - slide));
                    var center = Vector2.Lerp(Source, contact, 1 - (1 - fly) * (1 - fly)) + Arc * lift;
                    Sheet.Pose(center, spot.Angle + Tilt * lift, flip, lift,
                        Mathf.Lerp(InitialSize, 1, Mathf.SmoothStep(0, 1, fly)) + .055f * lift,
                        Mathf.InverseLerp(0, .07f, t));
                }
                Stamp.style.opacity = Mathf.InverseLerp(.82f, 1, t);
                if (t < 1) return false;
                Card.Previous = spot.Center;
                Card.Start = double.NegativeInfinity;
                Card.Sliding = false;
                return true;
            }
        }

        // Search out from the avatar toward the middle first. If that lane
        // is blocked by the board, receipts or a previous toss, fan sideways.
        Rect ShowLocation(int seat, bool both, out float width, out bool onAvatar)
        {
            var face = faceRegions[seat];
            float size = face.width;
            Vector2 axis = (layout.Board - face.center).normalized;
            onAvatar = false;
            float band = portrait || compact ? 14 : 18;
            for (int pass = 0; pass < 2; pass++)
            {
                width = Mathf.Max(19, size * (pass == 0 ? .46f : .39f));
                var half = new Vector2(width * (both ? 1.12f : .58f), width * .735f + band / 2);
                for (int step = 0; step < 24; step++)
                {
                    float angle = ((step + 1) / 2) * (step % 2 == 0 ? 1 : -1) * Mathf.PI / 12;
                    float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
                    var dir = new Vector2(axis.x * c - axis.y * s, axis.x * s + axis.y * c);
                    float clearance = half.x * Mathf.Abs(dir.x) + half.y * Mathf.Abs(dir.y);
                    var center = face.center + dir * (size * .5f + clearance + (pass == 0 ? 7 : 4));
                    var box = new Rect(center - half, half * 2);
                    // Leave each neighbour's compact fallback available, even
                    // when that player has not yet tapped a button.
                    if (!SpaceIsFree(box, true)) continue;
                    bool blocksNeighbour = false;
                    for (int i = 0; i < spots.Count; i++)
                        if (seat != i && !spots.Absent[i] && box.Overlaps(ShowOnAvatar(faceRegions[i], true)))
                        {
                            blocksNeighbour = true;
                            break;
                        }
                    if (!blocksNeighbour) return box;
                }
            }

            // Dense portraits may have no nearby free rectangle. Cover only
            // this player's picture and keep its name and original hit region.
            onAvatar = true;
            var fallback = ShowOnAvatar(face, both);
            width = Mathf.Min(size * .34f, (fallback.height - band) / 1.47f);
            return fallback;
        }

        Rect ShowOnAvatar(Rect face, bool both)
        {
            float width = face.width * .34f;
            float w = Mathf.Max(24, width * (both ? 2.24f : 1.17f));
            float h = width * 1.47f + (portrait || compact ? 14 : 18);
            var box = new Rect(face.center.x - w / 2, Mathf.Max(1, face.y + face.height * .425f - h), w, h);
            // Changing portrait aspect ratios can put another shoulder or the
            // history button immediately above the seat. Keep the name edge fixed.
            if (CoversTool(box)) box.yMin = portrait || compact ? 101 : 115;
            for (int i = 0; i < spots.Count; i++)
            {
                Rect above = faceRegions[i];
                if (above.yMax <= face.y && box.Overlaps(above)) box.yMin = above.yMax + 1;
            }
            return box;
        }

        void BindShownCards(VisualElement table)
        {
            showFlights.Clear();
            bool resized = shownWidth != tableWidth || shownHeight != tableHeight;
            shownWidth = tableWidth;
            shownHeight = tableHeight;
            if (!ShowWindow || shownByVisit.Count == 0 || room.Visits == null) return;
            var layer = Box(table, 0, 0, tableWidth, tableHeight, Clear);
            layer.name = "shown-pockets";
            for (int i = 0; i < spots.Count && i < room.Visits.Length; i++)
            {
                if (spots.Absent[i] || !shownByVisit.TryGetValue(room.Visits[i], out var pair)) continue;
                var member = SeatMember(i);
                if (member == null || member.Left || !member.Seated) continue;
                bool mine = !View.Spectating && i == 0;
                bool both = pair.Mask == 3;
                float width = layout.Pocket;
                var face = faceRegions[i];
                var center = face.center;
                Label stamp = null;
                if (!mine)
                {
                    var area = ShowLocation(i, both, out width, out bool top);
                    // Treat each reveal as a reserved part of that seat for
                    // subsequent reveals, reaction bubbles and winner reflows.
                    spots.ExtraSeats.Add(area);
                    float band = portrait || compact ? 14 : 18;
                    center = area.center + Vector2.up * ((top ? 1 : -1) * band * .5f);
                    stamp = ShowStamp(layer, area.center.x, top ? area.y : area.yMax - band, band, false);
                    stamp.name = "show-mark-" + member.Visit;
                }
                for (int k = 0; k < 2; k++)
                {
                    var faceCard = pair.Cards[k];
                    if (faceCard.Value == Cards.Hidden) continue;
                    float sign = k == 0 ? -1 : 1;
                    var spot = mine ? spots.Holes[k] : new CardSpot(
                        center.x - width / 2 + (both ? sign * width * .54f : 0),
                        center.y - width * .68f, width, sign * (both ? 6 : 4));
                    if (mine)
                    {
                        float height = compact || portrait ? 15 : 20;
                        stamp = ShowStamp(layer, spot.Center.x,
                            Mathf.Min(spot.Bounds.yMax + 1, tableHeight - height - 1), height, true);
                        stamp.name = "my-show-" + (k + 1);
                    }
                    var holder = Box(layer, 0, 0, tableWidth, tableHeight, Clear);
                    holder.name = "shown-" + member.Visit + "-" + (k + 1);
                    bool handStart = mine && !View.Seats[0].Folded;
                    var start = handStart ? spot.Center :
                        face.center + (center - face.center).normalized * (face.width * .41f);
                    if (mine && !handStart) start = face.center + Vector2.right * (face.width * .38f);
                    var flight = new ShowFlight {
                        Sheet = new Paper(holder, spot, faceCard.Value), Card = faceCard,
                        Stamp = stamp, Tilt = sign * 13, Source = start,
                        Arc = new Vector2(sign * width * .21f, -width * (handStart ? .55f : .39f)),
                        InitialSize = handStart ? 1 : .52f, FaceUp = handStart && !PrivatePocket
                    };
                    if (!flight.Pose(Now, resized || MotionOff)) showFlights.Add(flight);
                    stamp.BringToFront();
                }
            }
        }

        static Label ShowStamp(VisualElement layer, float x, float y, float height, bool own)
        {
            float width = height * (own ? 2.25f : 1.63f);
            var tag = Text(layer, own ? "已秀" : "秀", x - width / 2, y, width, height, height * .73f,
                Mint, TextAnchor.MiddleCenter, true);
            tag.style.backgroundColor = Hex(0x103D30);
            Border(tag, Hex(0x7DDBB2));
            Round(tag, 4);
            return tag;
        }
    }
}
