using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Holdem
{
    // The independent room service owns the hand. The client keeps only the per-seat
    // snapshots it was sent and never simulates a remote action or a shuffle.
    public sealed partial class PracticeGame
    {
        RoomSocket wire;
        RoomMessage room;
        HandRecord remoteHand;
        bool creating, connecting, retrying, movePending, remoteSwept, awaitingApproval;
        bool applyingSeat;
        readonly HashSet<string> handlingRequests = new HashSet<string>();
        string serverAddress = RoomProtocol.LocalAddress, roomCode = "";
        // A locally generated creation PIN must never be used for another room's join attempt.
        string createPin = "", joinPin = "", memberPin = "";
        string FormPin => creating ? createPin : joinPin;
        string endpoint, resumeToken, inviteUrl, failure;
        double deadline, nextAttempt, lastReceived;
#if !UNITY_WEBGL || UNITY_EDITOR
        double nextPing;
#endif
        Texture2D inviteTexture;
        bool OnlineTable => remoteHand != null && !Reviewing;
        bool Watching => !Reviewing && View?.Spectating == true;
        bool AmHost => room != null && !room.Watching && room.You > 0 && room.You == room.Host;
        RoomMember MyMember => room == null ? null : FindVisit(room.YouVisit);
        bool HasInvitation => room != null && !QuickRoom && !room.Watching && !string.IsNullOrEmpty(inviteUrl);
        bool CanInviteDesk => QuickRoom && !retrying && !string.IsNullOrEmpty(inviteUrl);
        const string DeskInvite = "desk";
        string openingDesk;

        // A new guest obtains a service-issued identity on the normal directory
        // connection. An invitation always lands on the public channel first.
        void StartDeskLink(string code)
        {
            CloseLeaders();
            ClearFriendDraft();
            ResetDirectory(true);
            inviteAttempt = DeskInvite;
            roomCode = code;
            creating = false;
            failure = null;
            if (!Options.HasNickname) { AskName(); return; }
            ContinueInvitation();
        }

        bool PastedDeskLink(string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw.Length > RoomProtocol.MaxAddressLength ||
                !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var url) ||
                !RoomProtocol.ParseDeskLink(url.Fragment, out string code) ||
                !string.IsNullOrEmpty(url.UserInfo) || (url.Scheme != "https" && url.Scheme != "http")) return false;
            serverAddress = RoomProtocol.WebServerAddress(url);
            StartDeskLink(code);
            return true;
        }

        // A vacancy is a choice. Never re-apply on a state refresh or reconnect.
        void RequestSeat()
        {
            if (!CanSendMove || room?.CanApply != true || !room.Watching || applyingSeat) return;
            if (QuickRoom) { OpenBuy(room.Table); return; }
            applyingSeat = true;
            SendRoom(new RoomCommand { Op = "apply", Id = Guid.NewGuid().ToString("N"),
                RosterVersion = room.RosterVersion, Hand = room.Hand });
            dirty = true;
        }
        bool AwayNow => !Reviewing && MyMember?.Away == true;
        double roomReceived;
        int ElapsedSinceRoom => (int)Math.Min(int.MaxValue, Math.Max(0, Now - roomReceived) * 1000);
        int CurrentTurnMs => room == null ? 0 : (int)Math.Min(int.MaxValue,
            (long)room.TurnMs + Math.Max(0, ElapsedSinceRoom - room.TurnDelayMs));
        long RoomPlayMs => room == null ? 0 : room.GameMs +
            (room.RunForMs < 0 ? ElapsedSinceRoom : Math.Min(ElapsedSinceRoom, room.RunForMs));
        bool InRoomBrowser => OnlinePage && room == null && !connecting && !retrying && !awaitingApproval;
        // Older servers expose only the head of the queue. Keep the original
        // inline workflow until a complete host-only list is available.
        bool MultipleApplications => AmHost && room.Applications != null && room.Applications.Length > 1;
        bool JoinRequestVisible => AmHost && !retrying && !WaitingForSeat &&
            !string.IsNullOrEmpty(room.RequestId) && modal == Window.None;
        bool CanSendMove => wire != null && !wire.Closed && !retrying && !movePending && !connecting;
        static double Now => Time.realtimeSinceStartupAsDouble;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void HoldemForgetRoom();
        [DllImport("__Internal")] static extern string HoldemRestoreRoom();
        [DllImport("__Internal")] static extern string HoldemWatchInvitation();
#endif

        void InitOnline()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (Uri.TryCreate(Application.absoluteURL, UriKind.Absolute, out var page))
            {
                serverAddress = defaultWebEndpoint = RoomProtocol.WebServerAddress(page);
                // An explicit link takes priority over an old session saved by this tab.
                // The browser removes the fragment, so future refreshes resume the same seat.
                string invitation = HoldemWatchInvitation();
                if (!string.IsNullOrEmpty(invitation))
                {
                    OpenInvitation(invitation);
                    return;
                }
                string saved = HoldemRestoreRoom();
                if (!string.IsNullOrEmpty(saved))
                {
                    var parts = saved.Split('|');
                    if (parts.Length == 3 &&
                        RoomProtocol.ParseAddress(parts[0], out endpoint, out _) && RoomProtocol.Digits(parts[1], 6, 6))
                    {
                        roomCode = parts[1];
                        resumeToken = parts[2];
                        serverAddress = parts[0];
                        menuPage = MenuPage.Online;
                        BeginRetry();
                        return; // Resume by token, without claiming a new name or seat.
                    }
                }
            }
#endif
            if (!Options.HasNickname) AskName();
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        // Pasting an invitation into an already-loaded browser tab changes only its hash.
        [UnityEngine.Scripting.Preserve]
        public void OpenInvitation(string fragment)
        {
            if (room != null || session != null || Reviewing || connecting || retrying || awaitingApproval)
            {
                Notify("请先退出当前牌局，再打开邀请链接");
                return;
            }
            if (RoomProtocol.ParseDeskLink(fragment, out string desk) &&
                Uri.TryCreate(Application.absoluteURL, UriKind.Absolute, out var origin))
            {
                HoldemForgetRoom();
                serverAddress = RoomProtocol.WebServerAddress(origin);
                StartDeskLink(desk);
                return;
            }
            if (!RoomProtocol.ParseInvitation(fragment, out var code, out var key))
            {
                OpenOnline();
                Notify("邀请链接不完整，请重新获取");
                return;
            }
            if (!Uri.TryCreate(Application.absoluteURL, UriKind.Absolute, out var page)) return;
            serverAddress = RoomProtocol.WebServerAddress(page);
            HoldemForgetRoom();
            JoinInvitation(code, key);
        }
#endif

        void JoinInvitation(string code, string key)
        {
            CloseLeaders();
            ClearFriendDraft();
            ResetDirectory(true);
            openingDesk = null;
            roomCode = code;
            inviteAttempt = key ?? "";
            // No seat or application is requested until a first-time player confirms.
            if (!Options.HasNickname)
            {
                AskName();
                return;
            }
            ContinueInvitation();
        }

        void ContinueInvitation()
        {
            string key = inviteAttempt;
            menuPage = MenuPage.Online;
            modal = Window.None;
            if (key == DeskInvite)
            {
                inviteAttempt = null;
                nextList = 0;
                openingDesk = pickedTable = roomCode;
                dirty = true;
                return;
            }
            if (string.IsNullOrEmpty(key))
            {
                inviteAttempt = null;
                ChooseRoom(roomCode);
                return;
            }
            StartRoomRequest(key);
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        string defaultWebEndpoint;
#endif
        // Only a same-machine, auto-selected IIS endpoint can follow an explicit
        // protocol mismatch. Never redirect an invitation, join PIN or a retry.
        bool TryParallelSite(RoomMessage packet)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (RoomProtocol.OlderService(packet) && serverAddress == defaultWebEndpoint &&
                Uri.TryCreate(Application.absoluteURL, UriKind.Absolute, out var page) &&
                page.Scheme == "http" && page.IsDefaultPort && page.AbsolutePath.LastIndexOf('/') > 0 &&
                Uri.TryCreate(serverAddress, UriKind.Absolute, out var service) &&
                service.Port >= RoomProtocol.DefaultPort && service.Port < RoomProtocol.LastLocalPort)
            {
                serverAddress = defaultWebEndpoint = new UriBuilder("http", page.Host, service.Port + 1)
                    .Uri.GetLeftPart(UriPartial.Authority);
                dirty = true;
                return true;
            }
#endif
            return false;
        }

        void OpenOnline()
        {
            CloseLeaders();
            SyncDeviceName();
            menuPage = MenuPage.Online;
            openingDesk = inviteAttempt = null;
            modal = Window.None;
            ClearFriendDraft();
            ResetDirectory(true);
            nextList = 0;
            // A first-time visitor can cancel an invitation without picking a name.
            if (!Options.HasNickname) AskName();
            dirty = true;
        }

        void ConnectRoom()
        {
            if (!InRoomBrowser || !FriendFormOpen || !RoomProtocol.ValidPin(FormPin)) return;
            var selected = SelectedFriend;
            if (!creating && (!RoomProtocol.Digits(roomCode, 6, 6) ||
                (selected != null && selected.Count >= selected.Capacity))) return;
            friendAttempt = modal;
            StartRoomRequest("");
        }

        // The key lives only for this connect attempt. A subsequent manual join
        // cannot accidentally reuse it, even if the user changes the room number.
        void StartRoomRequest(string inviteKey)
        {
            if (connecting || wire != null) return;
            SyncDeviceName();
            StopDirectory();
            // A one-off Windows local host must not replace the shared lobby server.
            string address = FriendAddress.Trim();
            if (PastedDeskLink(address)) return;
            if (!RoomProtocol.ParseAddress(address, out endpoint, out var invited, out var pastedKey))
                { FailEntry("请输入服务器地址，例如 192.168.1.20:" + RoomProtocol.DefaultPort); return; }
            if (invited.Length != 0)
            {
                serverAddress = address.Split('#')[0].TrimEnd('/');
                JoinInvitation(invited, pastedKey);
                return;
            }
            bool useInvite = !creating && RoomProtocol.ValidInviteKey(inviteKey);
            if (Application.absoluteURL.StartsWith("https:", StringComparison.OrdinalIgnoreCase) &&
                endpoint.StartsWith("ws:", StringComparison.Ordinal))
                { FailEntry("HTTPS 页面请连接 https 或 wss 地址"); return; }
            if (!Options.HasNickname)
            {
                AskName();
                return;
            }
            if (!creating && !RoomProtocol.Digits(roomCode, 6, 6))
                { FailEntry("请填写 6 位房号"); return; }
            if (!useInvite && !RoomProtocol.ValidPin(FormPin))
                { FailEntry("口令必须是 4 位数字"); return; }
            modal = Window.None;
            failure = null;
            connecting = true;
            deadline = Now + 10;
            var request = new RoomCommand { Op = creating ? "create" : "join", Nick = Options.LastNickname,
                Pin = useInvite ? "" : FormPin, InviteKey = useInvite ? inviteKey : "",
                Capacity = RoomProtocol.MaxSeats, Code = roomCode };
            if (creating && CanHostHere && IsDesktopEndpoint(endpoint)) PrepareLocalRoom(request);
            else OpenWire(request);
            joinPin = "";
            dirty = true;
        }

        static string Pack(RoomCommand command)
        {
            command.Protocol = RoomProtocol.Version;
            return JsonUtility.ToJson(command);
        }

        // The browser bridge handles visibility even while Unity frames are suspended.
        void ResetLatencyOnVisibility(bool visible)
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            wire?.InvalidatePing();
            if (visible) nextPing = 0;
#endif
        }

        void OpenWire(RoomCommand command)
        {
            wire?.Close(false);
            wire = new RoomSocket(endpoint, Pack(command));
            lastReceived = Now;
#if !UNITY_WEBGL || UNITY_EDITOR
            // Start only after the first room state or admission response.
            nextPing = 0;
#endif
        }

        void SendRoom(RoomCommand command)
        {
            if (wire == null || wire.Closed || retrying || connecting) return;
            wire.Send(Pack(command));
        }

        void SendMove(Decision decision)
        {
            movePending = true;
            SendRoom(new RoomCommand { Op = "act", Hand = room.Hand, Revision = room.Revision,
                Action = (int)decision.Move, Target = decision.Target, Id = Guid.NewGuid().ToString("N") });
        }

        void FailEntry(string message)
        {
            bool conflict = message.Contains("昵称");
            bool fromInvite = NameForInvite;
            // Only explicit friend requests may reopen a form on failure.
            var retryForm = friendAttempt;
            DisconnectRoom(false);
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemForgetRoom();
#endif
            if (fromInvite && conflict)
            {
                AskName(message);
                return;
            }
            inviteAttempt = null;
            failure = conflict ? "昵称已被使用，请返回首页修改昵称" :
                fromInvite && (message.Contains("不存在") || message.Contains("已关闭")) ?
                "邀请链接已失效，请获取新链接" : message;
            menuPage = MenuPage.Online;
            StopDirectory();
            friendAttempt = Window.None;
            joinPinVisible = false;
            if (retryForm != Window.None)
            {
                modal = retryForm;
                if (retryForm == Window.RoomPin) listings = Array.Empty<RoomListing>();
            }
            else
            {
                string reason = failure;
                ClearFriendDraft();
                Notify(reason);
            }
            dirty = true;
        }

        void BeginRetry()
        {
            if (waitingForQuickExit)
            {
                // A lost acknowledgement must not cause a second leave against
                // the next hand. Resume to learn the actual server state.
                quickExitDeadline = 0;
                modal = Window.None;
                Notify("退出尚未确认，正在重新同步");
            }
            if (modal == Window.Leaders) CloseLeaders();
            applyingSeat = false;
            ClearPreviews();
            ClearReactions();
            if (!retrying)
            {
                retrying = true;
                handlingRequests.Clear();
                if (Returning) awaySent = false;
                else ClearAwayRequest();
                deadline = Now + RoomProtocol.ReconnectMs / 1000d;
                audioCues.Stop();
                showRaise = false;
                if (modal != Window.RoomLeave) modal = Window.None;
            }
            wire?.Close(false);
            wire = null;
            nextAttempt = Now + .6;
            dirty = true;
        }

        void PumpRoom()
        {
            if (OpeningLocalRoom) { PumpLocalHost(); return; }
            if (wire == null)
            {
                if (retrying && Now > deadline) { FailEntry("重连超时，请重新加入房间"); return; }
                if (retrying && Now >= nextAttempt)
                    OpenWire(new RoomCommand { Op = "resume", Token = resumeToken, Code = roomCode });
                return;
            }

            for (int i = 0; i < 32; i++)
            {
                string json = wire.Read();
                if (string.IsNullOrEmpty(json)) break;
                lastReceived = Now;
                try
                {
                    var packet = JsonUtility.FromJson<RoomMessage>(json);
                    if (packet == null) throw new FormatException();
                    if (packet.Protocol != RoomProtocol.Version)
                    {
                        if (connecting && creating && !retrying && TryParallelSite(packet))
                        {
                            DisconnectRoom(false);
                            StartRoomRequest("");
                            return;
                        }
                        FailEntry("版本不一致，请同时更新客户端和房间服务");
                        return;
                    }
#if !UNITY_WEBGL || UNITY_EDITOR
                    if (packet.Type == "pong")
                    {
                        wire.ReceivePong(packet.RequestId);
                        continue;
                    }
                    // WebGL already subtracts the time spent in its own queue.
                    if (packet.Type == "state" && packet.AwayRemainingMs > 0)
                        packet.AwayRemainingMs = Math.Max(0, packet.AwayRemainingMs - wire.LastMessageAgeMs);
#endif
                    if (packet.Type == "pending")
                    {
                        connecting = false;
                        awaitingApproval = true;
                        roomCode = packet.Code;
                        dirty = true;
                    }
                    else if (packet.Type == "welcome")
                    {
                        // Approval and the first state can arrive in separate frames.
                        // Keep pumping this socket until ReceiveState owns the room.
                        if (awaitingApproval)
                        {
                            connecting = true;
                            deadline = Now + 10;
                            dirty = true;
                        }
                        awaitingApproval = false;
                        memberPin = packet.Pin;
                        // The WebGL bridge already saved the latest welcome for reloads.
                        resumeToken = packet.Token;
                        roomCode = packet.Code;
                        inviteUrl = packet.Invite;
                        PrepareQr(packet.Qr);
                    }
                    else if (packet.Type == "denied") { FailEntry(packet.Message); return; }
                    else if (packet.Type == "seat-error")
                    {
                        applyingSeat = false;
                        if (QuickRoom && packet.Table?.Code == room.Code && !packet.Table.Full && room.CanApply &&
                            (buyTable == null || buyTable.Revision != packet.Table.Revision))
                            OpenBuy(packet.Table,true);
                        else Notify(packet.Message);
                    }
                    else if (packet.Type == "apply-error")
                    {
                        applyingSeat = false;
                        Notify(packet.Message);
                        SendRoom(new RoomCommand { Op = "sync" });
                    }
                    else if (packet.Type == "preview") ReceivePreview(packet);
                    else if (packet.Type == "show" || packet.Type == "show-error") ReceiveShow(packet);
                    else if (packet.Type == "leaders" || (packet.Type == "error" && !string.IsNullOrEmpty(packet.BoardScope)))
                    {
                        if (modal == Window.Leaders && fetchingLeaders && packet.RequestId == leaderQuery)
                            ReceiveLeaders(packet);
                    }
                    else if (packet.Type == "left" && waitingForQuickExit)
                    {
                        FinishLeaving(false);
                        return;
                    }
                    else if (packet.Type == "removed")
                    {
                        string why = packet.Message;
                        FinishLeaving(false);
                        Notify(why);
                        return;
                    }
                    else if (packet.Type == "reaction") ReceiveReaction(packet);
                    else if (packet.Type == "reaction-error" || packet.Type == "reaction-status") ReceiveReactionStatus(packet);
                    else if (packet.Type == "notice") Notify(packet.Message);
                    else if (packet.Type == "error")
                    {
                        if (connecting || retrying || awaitingApproval) { FailEntry(packet.Message); return; }
                        if (!string.IsNullOrEmpty(packet.RequestId))
                        {
                            if (handlingRequests.Remove(packet.RequestId))
                            {
                                Notify(packet.Message);
                                continue;
                            }
                            if (pendingAway?.Id == packet.RequestId)
                            {
                                awayRetry = Returning;
                                ClearAwayRequest();
                                Notify(packet.Message);
                                SendRoom(new RoomCommand { Op = "sync" });
                            }
                            continue;
                        }
                        if (modal == Window.Scores && fetchingScores) ScoreRequestFailed();
                        handlingRequests.Clear();
                        if (awayRequest) ClearAwayRequest();
                        movePending = false;
                        Notify(packet.Message);
                    }
                    else if (packet.Type == "scores") ReceiveScores(packet);
                    else if (packet.Type == "state") ReceiveState(packet);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("无法读取房间状态 " + e.GetType().Name);
                    FailEntry("房间数据异常，请检查版本或重新加入");
                    return;
                }
            }

            if (waitingForQuickExit)
            {
                // A buffered connection can still have the final response
                // behind the current frame's 32-message read limit.
                if (Now >= quickExitDeadline) BeginRetry();
                return;
            }
            if (QuickRoom && applyingSeat && Now >= quickSeatDeadline)
            {
                if (quickSeatSync) { BeginRetry(); return; }
                quickSeatSync = true;
                quickSeatDeadline = Now + 6;
                Notify("入座尚未确认，正在重新同步");
                SendRoom(new RoomCommand { Op = "sync" });
            }
            if (modal == Window.Scores && fetchingScores && Now > scoresDeadline) ScoreRequestFailed();
            // Drain an already-received resume response before checking the deadline.
            // WebGL's bridge probes the socket even when the browser throttles animation frames.
            if (retrying && Now > deadline) { FailEntry("重连超时，请重新加入房间"); return; }
            bool timedOut = retrying && Now - lastReceived > 6;
#if !UNITY_WEBGL || UNITY_EDITOR
            timedOut |= Now - lastReceived > 19;
#endif
            if (wire.Closed || (connecting && Now > deadline) || timedOut)
            {
                if (string.IsNullOrEmpty(resumeToken)) FailEntry("无法连接，请检查服务是否启动和地址是否正确");
                else BeginRetry();
                return;
            }
#if !UNITY_WEBGL || UNITY_EDITOR
            if (!retrying && !connecting && (room != null || awaitingApproval) && Now >= nextPing)
            {
                nextPing = Now + 7;
                string id = Guid.NewGuid().ToString("N");
                wire.SendProbe(Pack(new RoomCommand { Op = "ping", Id = id }), id);
            }
#endif
        }

        void ReceiveState(RoomMessage message)
        {
            if (message.Members == null || (!message.IsQuick && message.Members.Length < 1) ||
                message.Members.Length > RoomProtocol.MaxSeats || message.Code != roomCode)
                throw new FormatException();
            // Membership may change without a hand action. Accept newer rosters
            // at the same revision, but never restore an older visit out of order.
            if (waitingForQuickExit) return;
            if (QuickRoom && !retrying && (message.Hand < room.Hand ||
                message.RosterVersion < room.RosterVersion ||
                (message.Hand == room.Hand && (message.Revision < room.Revision ||
                    (!room.HasHand && message.HasHand))))) return;
            bool firstAdmission = room == null && !retrying;
            bool roleChanged = room != null && room.Watching != message.Watching;
            bool sync = retrying || message.Earlier != null || roleChanged && room.Hand == message.Hand ||
                (firstAdmission && message.Watching && message.HasHand);
            SyncReactionState(message);
            bool update = room == null || message.Revision != room.Revision || roleChanged || sync;
            bool sameDecision = room != null && room.TurnId == message.TurnId && message.Hand == room.Hand;
            message.Observers = message.Observers ?? Array.Empty<RoomMember>();
            TrackTableSummary(room, message);
            if (message.IsQuick)
            {
                if (quickSeatSync) quickSeatSync = applyingSeat = false;
                if (modal == Window.QuickBuy)
                {
                    if (message.Reserved || !message.Watching) Close();
                    else if (!string.IsNullOrEmpty(message.EntryBlock)) { Close(); Notify(message.EntryBlock); }
                    else CheckBuyTable(message.Table);
                }
                if (modal == Window.RoomLeave && (room?.Hand != message.Hand || room?.YouVisit != message.YouVisit))
                    modal = Window.None;
            }
            room = message;
            if (message.Applying || !message.CanApply) applyingSeat = false;
            if (message.Watching && modal == Window.Invite) modal = Window.None;
            if (!message.CanScore && modal == Window.Scores) { ClearScores(); modal = Window.None; }
            roomReceived = Now;
            actionUnlockPending = message.TurnDelayMs > 0;
            var self = MyMember;
            if (self == null) throw new FormatException();
            // A room or resumed visit owns its original identity. Its packets
            // must never replace a name confirmed on the home screen.
            inviteAttempt = null;
            friendAttempt = Window.None;
            creating = friendLocal = joinPinVisible = false;
            createPin = "";
            SyncAwayDisplay(self);
            if (room.Watching || self.Away) { showRaise = false; EndPeek(); }
            connecting = retrying = awaitingApproval = false;
            SyncAwayRequest(self);
            SyncShownCards(message, sync);
            if (modal == Window.Scores) RefreshScores();
            handlingRequests.RemoveWhere(id => !HasApplication(id));
            if (modal == Window.Applications && (!MultipleApplications || WaitingForSeat)) modal = Window.None;
            dirty = true;
            if (!message.HasHand)
            {
                if (modal == Window.HandRanks) modal = Window.None;
                if (remoteHand != null) ResetRemoteHand();
                return;
            }
            if (!update && remoteHand != null) return;
            var view = message.Frame;
            if (view == null || view.Seats == null || view.Seats.Length < 2 ||
                view.Seats.Length > RoomProtocol.MaxSeats || message.Names == null ||
                view.Seats.Length != message.Names.Length || view.Board == null || view.Board.Length > 5 ||
                view.Actor < -1 || view.Actor >= view.Seats.Length || view.Spectating != message.Watching ||
                (view.Spectating ? !PublicFrameSafe(message, view) : !view.Seats[0].Visible) ||
                (view.Settled && (view.Pots == null || view.Pots.Length == 0))) throw new FormatException();
            view.UseServerPools(message.Pools);

            var previous = remoteHand?.Last;
            bool newHand = remoteHand == null || message.Hand != remoteHand.Number;
            bool sameTurn = !newHand && !sync && sameDecision && view.Actor >= 0 && previous.Actor == view.Actor;
            if (newHand || sync)
            {
                remoteHand = new HandRecord { Online = true, Quick = message.IsQuick, Number = message.Hand, Names = message.Names,
                    StartingSeats = message.Slots, RoomHand = message.HandKey, Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
                if (message.Earlier != null) remoteHand.Frames.AddRange(message.Earlier);
            }
            remoteHand.Frames.Add(view);
            if (!remoteHand.RestoreNames()) throw new FormatException();
            // Someone else may leave while this player is typing an amount. Keep
            // their original decision clock, raise selection and confirmation.
            if (sameTurn)
            {
                if (!view.CanRaise || target < view.MinTo || target > view.MaxTo)
                {
                    showRaise = false;
                    if (modal == Window.Keypad || (modal == Window.AllIn && pending.Move != Move.Call))
                        modal = Window.None;
                }
                return;
            }
            if (newHand) previous = null;
            movePending = remoteSwept = showRaise = false;
            if (modal != Window.QuickBuy && modal != Window.RoomLeave && modal != Window.HandRanks && modal != Window.Scores && modal != Window.Leaders &&
                modal != Window.Members && modal != Window.Applications && modal != Window.KickMember && modal != Window.ForceAway &&
                modal != Window.Settings && !(modal == Window.Actions && !newHand)) modal = Window.None;
            liveMotion = null;
            liveSweep = null;
            payout = null;
            var cue = HandCue.From(previous, view);
            int gatherAt = cue.AdvanceMs(view) - HandCue.SweepMs;
            remoteSwept = sync && view.CollectBets && message.AgeMs >= gatherAt;
            untilNext = Mathf.Max(0, gatherAt - (sync ? message.AgeMs : cue.MotionMs(view))) * .001f;
            clock.Reset(Now, message.TurnMs);

            if (view.Settled)
            {
                // A sync or role change can replay this hand's settled frame.
                if (message.IsQuick && previous?.Settled != true) RefreshSettledRanks();
                if (!view.Spectating) storage.Remember(remoteHand);
                payout = new PayoutFlight(view, 1, false, online:true);
                if (sync) payout.ResumeAt(message.AgeMs);
            }
            else if (!sync)
            {
                liveMotion = TableMotion.Create(view, cue, 1, false);
                audioCues.Cue(cue, view.YourTurn && !AwayNow && liveMotion == null);
            }
            else if (view.YourTurn && !AwayNow) audioCues.PlayerTurn();
        }

        // Never accept a private catchup or a folded pocket on a public table.
        static bool PublicFrameSafe(RoomMessage state, TableView view)
        {
            if (state.You != 0 || view.CanRaise || (state.Earlier != null && state.Earlier.Length > 0)) return false;
            foreach (var seat in view.Seats)
            {
                bool visible = (view.AllInRevealed || (view.Settled && view.Showdown)) && !seat.Folded;
                if ((seat.First != Cards.Hidden) != visible || (seat.Second != Cards.Hidden) != visible) return false;
            }
            return true;
        }

        string AfterPayout(bool waiting)
        {
            if (!OnlineTable) return session?.WillWatch == true && !Watching ? "出局后观战" : "下一手发牌";
            if (retrying) return "正在重连";
            if (room.AllAway) return "全员暂离 · 等待回来";
            if (room.BetweenHands) return "等待玩家重连";
            var self = MyMember;
            if (self?.KickPending == true) return "本手结束后离房";
            int continuing = 0;
            foreach (var m in room.Members)
                if (!m.Left && !m.Out && !m.KickPending && m.Connected) continuing++;
            if (waiting) return "等待房间同步";
            if (continuing < 2) return Array.Exists(room.Members, m => !m.Out && !m.Connected) ? "等待重连" : "返回房间";
            return !room.Watching && self?.Out == true ? "出局后观战" : "下一手发牌";
        }

        RoomMember SeatMember(int i)
        {
            if (!OnlineTable || room.Visits == null || (uint)i >= room.Visits.Length) return null;
            int visit = room.Visits[i];
            foreach (var m in room.Members) if (m.Visit == visit) return m;
            return null;
        }

        bool OfflineSeat(TableView view, int i) => !view.Settled && SeatMember(i)?.Connected == false;

        void ResetRemoteHand()
        {
            if (modal == Window.Leaders) CloseLeaders();
            ClearPreviews();
            CloseReactionPicker();
            remoteHand = null;
            StopCelebration();
            payout = null;
            liveMotion = null;
            liveSweep = null;
            movePending = showRaise = remoteSwept = false;
            if (modal != Window.RoomLeave && modal != Window.QuickBuy && modal != Window.Scores && modal != Window.Members) modal = Window.None;
            audioCues?.Stop();
            clock.Reset(Now);
        }

        void DisconnectRoom(bool leave)
        {
            if (modal == Window.Leaders) CloseLeaders();
            ClearScores();
            ClearAwayRequest();
            CancelLocalHostCheck();
            wire?.Close(leave);
            wire = null;
            if (inviteTexture != null) Destroy(inviteTexture);
            inviteTexture = null;
            room = null;
            quickExitDeadline = quickSeatDeadline = 0;
            quickSeatSync = false;
            resumeToken = inviteUrl = null;
            connecting = retrying = awaitingApproval = applyingSeat = false;
            ClearReactions();
            ClearShownCards();
            ClearAwayDisplay();
            lastReactionId = 0;
            reactionReadyAt = 0;
            handlingRequests.Clear();
            memberPin = joinPin = "";
            modal = Window.None;
            ResetRemoteHand();
        }

        double quickExitDeadline, quickSeatDeadline;
        bool quickSeatSync;
        bool waitingForQuickExit => quickExitDeadline > 0;

        void LeaveRoom()
        {
            if (waitingForQuickExit) return;
            if (QuickRoom && !retrying && !connecting && !ExitOverlay)
            {
                if (wire == null || wire.Closed) { BeginRetry(); return; }
                quickExitDeadline = Now + 5;
                SendRoom(new RoomCommand { Op = "leave" });
                Open(Window.RoomLeave);
                return;
            }
            FinishLeaving(true);
        }

        void FinishLeaving(bool send)
        {
            // Back from the hall goes home. Leaving a room or cancelling an
            // application returns to the same table browser.
            bool toHall = !InRoomBrowser;
            openingDesk = inviteAttempt = null;
            StopDirectory();
            DisconnectRoom(send);
            ClearFriendDraft();
            menuPage = toHall ? MenuPage.Online : MenuPage.Home;
            if (toHall) ResetDirectory();
            nextList = 0;
            dirty = true;
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemForgetRoom();
#endif
        }

        void ExitOnline()
        {
            if (QuickRoom && !retrying && (!OnlineTable || Watching || View.Settled || View.Seats[0].Folded))
                LeaveRoom();
            else if (room != null) Open(Window.RoomLeave);
            else LeaveRoom();
        }

        void PrepareQr(string bits)
        {
            if (inviteTexture != null) Destroy(inviteTexture);
            inviteTexture = DecodeQr(bits);
        }

        // Web home and private-room invitations have separate textures and lifetimes.
        static Texture2D DecodeQr(string bits)
        {
            if (string.IsNullOrEmpty(bits) || bits.Length > 40000) return null;
            int side = Mathf.RoundToInt(Mathf.Sqrt(bits.Length));
            if (side * side != bits.Length) return null;
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                texture.SetPixel(x, side - 1 - y, bits[y * side + x] == '1' ? Color.black : Color.white);
            texture.Apply(false, true);
            return texture;
        }
    }
}
