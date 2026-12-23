using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Member management uses an immutable visit id. A seat can change hands
    // while a confirmation is visible, including during the five-second hold.
    public sealed partial class PracticeGame
    {
        int manageVisit, manageRoster, manageTurn, manageHand;
        string manageName;
        bool manageReturn, manageDelayed, forceVisible;
        RoomCommand pendingAway;
        string pendingAwayRoom;
        bool awaySent;
        double awayDeadline, returnedAt = -1;
        bool awayRequest => pendingAway != null;
        bool Returning => awayRequest && !pendingAway.Away;

        // A player reconnecting after a skipped deal sees a public frame, but
        // still owns the away seat. Keep return available without exposing cards.
        bool OwnAwaySeat => QuickRoom && room.Reserved && MyMember is RoomMember member &&
            member.Away && !member.Left && !member.Spectating;

        bool CurrentTurnReady => room == null || ElapsedSinceRoom >= room.TurnDelayMs;
        bool actionUnlockPending;
        bool CanForce => OnlineTable && AmHost && !Watching && !retrying && !room.BetweenHands &&
            !View.Settled && View.Actor >= 0 && room.ActingVisit != 0 && room.ActingVisit != room.YouVisit &&
            RoomProtocol.ForceAllowed(CurrentTurnMs) && FindVisit(room.ActingVisit)?.Away == false;

        RoomMember FindVisit(int visit)
        {
            if (room == null) return null;
            foreach (var p in room.Members) if (p.Visit == visit) return p;
            foreach (var p in room.Observers) if (p.Visit == visit) return p;
            return null;
        }

        void UpdateMemberActions()
        {
            if (actionUnlockPending && CurrentTurnReady) { actionUnlockPending = false; dirty = true; }
            if (forceVisible != CanForce) { forceVisible = !forceVisible; dirty = true; }
            if (awayRequest && awaySent && !retrying && Now > awayDeadline)
            {
                awayRetry = Returning;
                ClearAwayRequest();
                Notify("暂离设置未确认，正在同步，请稍后重试");
                SendRoom(new RoomCommand { Op = "sync" });
            }
            if ((modal == Window.KickMember || modal == Window.ForceAway) && !ValidManagement())
            {
                CancelManagement();
                Notify("行动或成员已变化，请重新选择");
            }
        }

        void ClearAwayRequest()
        {
            pendingAway = null;
            pendingAwayRoom = null;
            awaySent = false;
        }

        // A pending return survives a broken socket, never a change of room or visit.
        // Reuse the request ID when the original response may have been lost.
        void SyncAwayRequest(RoomMember self)
        {
            if (!awayRequest) return;
            // A quick double tap on a low-latency LAN may span the server
            // acknowledgement. Do not turn it into a new automatic fold.
            if (Returning && self != null && !self.Away && room.Code == pendingAwayRoom &&
                room.YouVisit == pendingAway.TargetVisit) returnedAt = Now;
            if (self == null || room.Code != pendingAwayRoom || room.YouVisit != pendingAway.TargetVisit ||
                (room.Watching && !OwnAwaySeat) || self.Left || (!room.Playing && !QuickRoom) || self.Away == pendingAway.Away ||
                (Returning && pendingAway.AwaySequence != 0 && pendingAway.AwaySequence != room.AwaySequence) ||
                (pendingAway.Away && (!room.HasHand || pendingAway.Hand != room.Hand)))
            {
                ClearAwayRequest();
                return;
            }
            if (awaySent || retrying || connecting || wire == null || wire.Closed) return;
            awayDeadline = Now + 6;
            awaySent = true;
            SendRoom(pendingAway);
        }

        bool CanGoAway => OnlineTable && !Watching && !retrying && !awayRequest && !movePending &&
            (!View.Settled || room.BetweenHands);

        void ToggleAway()
        {
            if (room == null || (room.Watching && !OwnAwaySeat) || Reviewing) return;
            if (Returning)
            {
                Notify(awaySent ? "正在确认回来，请稍候" : "已记下，重连后恢复");
                return;
            }
            bool returning = AwayNow;
            if (!returning && (!CanGoAway || Now - returnedAt < .5)) return;
            pendingAwayRoom = room.Code;
            pendingAway = new RoomCommand { Op = "away", Away = !returning, TargetVisit = room.YouVisit,
                AwaySequence = returning ? room.AwaySequence : 0, Id = Guid.NewGuid().ToString("N"), Hand = room.Hand };
            awaySent = false;
            showRaise = false;
            SyncAwayRequest(MyMember);
            if (Returning && !awaySent) Notify("已记下，重连后恢复");
            dirty = true;
        }

        float AwayWidth => portrait ? 107 : compact ? 117 : 143;

        void AwayButton(float x, float y, float width, float height)
        {
            if (room == null || (room.Watching && !OwnAwaySeat)) return;
            bool away = AwayNow;
            bool immediate = !away && View?.YourTurn == true;
            string label = Returning ? "正在回来…" : away ? "我回来了" : awayRequest ? "同步中" : immediate ? "暂离并弃牌" : "暂离";
            float icon = portrait || compact ? 19 : 24;
            float fs = Mathf.Min(portrait || compact ? 13 : 17, (width - icon - 12) / label.Length);
            var button = Tap(canvas, "away", label, x, y, width, height, fs, ToggleAway, away ? "primary" : "learn");
            button.style.paddingLeft = icon + 5;
            float iconX = Mathf.Max(4, (width - label.Length * fs - icon - 6) / 2 - 1);
            Icon(button, away ? "rest" : "sit-out", iconX, (height - icon) / 2 - 1, icon, away ? Ink : Gold);
            button.tooltip = away ? "取消暂离，已弃手牌无法恢复" : "暂离时轮到你会自动弃牌，盲注照扣";
            // Even if a second tap arrives during reconnect, it must never turn away back on.
            button.SetEnabled(!Returning && (away || CanGoAway));
        }

        void AskManagement(RoomMember player, bool force)
        {
            if (!AmHost || player == null || player.Visit == room.YouVisit) return;
            manageReturn = modal == Window.Members;
            manageVisit = player.Visit;
            manageName = player.Nick + " #" + player.Visit;
            manageRoster = room.RosterVersion;
            manageTurn = room.TurnId;
            manageHand = room.Hand;
            manageDelayed = player.Seated && !room.BetweenHands;
            Open(force ? Window.ForceAway : Window.KickMember);
        }

        bool ValidManagement()
        {
            if (!AmHost || retrying || room.Hand != manageHand) return false;
            var target = FindVisit(manageVisit);
            if (target == null || manageVisit == room.YouVisit) return false;
            return modal == Window.ForceAway
                ? CanForce && room.TurnId == manageTurn && room.ActingVisit == manageVisit && !target.Away
                : !target.KickPending && room.RosterVersion == manageRoster;
        }

        void CancelManagement()
        {
            if (manageReturn && room != null && !retrying && !DealLocked) Open(Window.Members);
            else Close();
        }

        void CommitManagement()
        {
            if (!ValidManagement()) { CancelManagement(); Notify("目标或权限已变化"); return; }
            bool force = modal == Window.ForceAway;
            SendRoom(new RoomCommand { Op = force ? "forceAway" : "kick", TargetVisit = manageVisit,
                Hand = manageHand, TurnId = manageTurn, RosterVersion = manageRoster, Id = Guid.NewGuid().ToString("N") });
            Close();
        }

        void ConfirmManagement()
        {
            bool force = modal == Window.ForceAway;
            string description = force ? manageName + " 本次已用 " + CurrentTurnMs / 1000 + " 秒。\n将立即弃牌，已投不退，保留座位并继续扣盲注。"
                : manageName + (manageDelayed ? " 将在本手结束后被移出。\n本手可正常行动和结算，之后结清余额。" :
                    " 将立即离开房间。\n重连凭证失效，原积分保留。");
            Confirm(force ? "强制暂离" : "移出房间", description, force ? "暂离并弃牌" : "确认移出",
                CommitManagement, CancelManagement, true);
        }

        string MemberStatus(RoomMember p)
        {
            if (p.KickPending) return "本手后移出";
            if (!p.Connected) return "掉线";
            if (p.Spectating) return "观战中";
            if (p.Out) return "已出局";
            if (p.Away) return "暂离中";
            if (p.Waiting) return QuickRoom ? "待发牌" : "下手入座";
            return p.Seated ? "对局中" : "在线";
        }

        // The seat, nickname, role, status and action have the same boundaries
        // for every row and viewer. Hidden actions leave their cell empty.
        void MemberRow(VisualElement list, RoomMember p, int slot, float top, float height, float w, bool lobby)
        {
            bool small = portrait || compact;
            float fs = compact ? 14 : portrait ? 16 : 18;
            float d = small ? 29 : 35, gap = small ? 6 : 11;
            // Ordinary viewers have no removal button. Give its entire
            // column back to the full nickname, keeping role/status aligned.
            float kw = AmHost ? (small ? 56 : 76) : 0;
            float statusW = lobby ? (small ? 48 : 79) : (small ? 76 : 112);
            float roleW = small ? 40 : 58;
            float kickX = w - kw, statusX = kickX - (AmHost ? gap : 0) - statusW, roleX = statusX - gap - roleW;
            float nickX = d + gap + 3, nickW = roleX - gap - nickX;
            Box(list, 0, top, w, 1, Line);
            if (p == null)
            {
                Text(list, slot.ToString(), 1, top, d, height, fs, Muted);
                Left(list, "空位", nickX, top, nickW, height, fs, Muted);
                return;
            }
            bool self = room.YouVisit == p.Visit, owner = !p.Spectating && room.Host == p.Id;
            var index = Text(list, p.Spectating ? "观" : p.Id.ToString(), 1, top + (height - d) / 2, d, d,
                fs - 1, owner ? Ink : White, TextAnchor.MiddleCenter, true);
            index.style.backgroundColor = owner ? Gold : Panel;
            Round(index, d / 2);
            float markW = self && lobby ? fs * 1.68f : 0, labelH = lobby ? height : height * .56f;
            var label = Left(list, p.Nick, nickX, top, nickW - markW, labelH, fs, White, true);
            label.name = "member-nick-" + p.Visit;
            FitNickname(label, p.Nick, nickW - markW, fs, false, inspect:true);
            if (self && lobby)
            {
                float units = 0;
                foreach (char c in p.Nick) units += c > 255 ? 1.06f : "MWmw".IndexOf(c) >= 0 ? .95f : .68f;
                float markX = nickX + Mathf.Min(nickW - markW, units * fs + 2);
                Left(list, "· 你", markX, top, markW, labelH, fs - 1, Mint, true).name = "member-self";
            }
            if (!lobby)
            {
                var visit = Left(list, "#" + p.Visit + (self ? " · 你" : ""), nickX, top + labelH - 1,
                    nickW, height - labelH, fs - 3, self ? Mint : Muted);
                if (self) visit.name = "member-self";
            }
            if (owner) Text(list, "房主", roleX, top, roleW, height, fs - 1, Gold);
            Color tone = !p.Connected || p.KickPending ? Loss : p.Away ? Gold :
                QuickRoom && p.Waiting ? Hex(0xA9E3FF) : Mint;
            Text(list, MemberStatus(p), statusX, top, statusW, height, fs - 1, tone).name = "member-state-" + p.Visit;
            if (!AmHost || self || p.KickPending) return;
            float buttonH = Mathf.Min(height - 6, small ? 44 : 46);
            Tap(list, "kick-" + p.Visit, "移出", kickX, top + (height - buttonH) / 2, kw, buttonH, fs - 1,
                () => AskManagement(p, false), "member-remove");
        }

        void MemberPanel()
        {
            if (room == null) { Close(); return; }
            Dialog(690, 670, (AmHost ? "管理" : "成员") + " · 房间 " + room.Code, Close);
            float w = pw - 2 * Pad;
            float h = compact ? 45 : 52;
            float y = ph - h - 12;
            float countH = compact ? 32 : 41;
            Left(panel, room.Members.Length + " / " + room.Capacity + " 在座   ·   " + room.Observers.Length + " 人观战",
                Pad, TitleH, w, countH, Font - 1, Mint);
            float top = TitleH + countH;
            if (QuickRoom)
            {
                string current = room.Table.Name + " · 盲注 " + room.Table.Blinds;
                bool pendingChange = !string.IsNullOrEmpty(room.Table.Pending);
                string notice = pendingChange ? current + "    本手后 " + room.Table.Pending : current;
                if (room.Table.SupportsAwayTimer)
                {
                    notice = current + " · " + room.Table.Bounds + "\n" + QuickTimeNote(room.Table);
                    if (pendingChange) notice += "\n本手后 " + room.Table.Pending;
                }
                float lineHeight = room.Table.SupportsAwayTimer ?
                    (compact ? 43 : 51) + (pendingChange ? (portrait ? 45 : 24) : 0) : pendingChange ? 45 : 28;
                var line = Left(panel,notice,Pad,top,w,lineHeight,compact || portrait ? 13 : 15,Gold);
                line.style.whiteSpace = WhiteSpace.Normal;
                top += lineHeight;
            }
            var scroll = Scroll(top, y - top - h - 14, w, out var list);
            scroll.name = "member-list";
            float row = compact ? 49 : portrait ? 56 : 61;
            float offset = 0;
            for (int seat = 1; seat <= RoomProtocol.MaxSeats; seat++)
            {
                var person = Array.Find(room.Members, m => m.Id == seat);
                if (person == null) continue;
                MemberRow(list, person, person.Id, offset, row, w - 18, false);
                offset += row;
            }
            foreach (var person in room.Observers)
            {
                MemberRow(list, person, 0, offset, row, w - 18, false);
                offset += row;
            }
            list.style.height = offset;
            float col = (w - 9) / 2;
            SwitchRow(panel, "member-motion", "动态提示", !MotionOff, Pad, y - h - 6, w, h, Font - 1, ToggleMotion);
            bool canShare = HasInvitation || CanInviteDesk;
            if (canShare)
                Tap(panel, "member-invite", "邀请好友", Pad, y, col, h, Font, () => Open(Window.Invite), "accent");
            if (room.CanScore)
                Tap(panel, "member-more", "房间积分", canShare ? Pad + col + 9 : Pad, y,
                    canShare ? col : w, h, Font, OpenScores);
        }
    }
}
