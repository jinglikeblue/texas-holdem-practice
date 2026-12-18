using System;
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
        bool onlinePage, creating, connecting, retrying, movePending, remoteSwept, awaitingApproval;
        bool automaticName, quitAfterLeave;
        string handlingRequest;
        string serverAddress = RoomProtocol.LocalAddress, roomCode = "", nickname = "";
        // A locally generated creation PIN must never be used for another room's join attempt.
        string createPin = "", joinPin = "", memberPin = "";
        string FormPin => creating ? createPin : joinPin;
        string endpoint, resumeToken, inviteUrl, failure;
        int capacity = 4;
        double deadline, nextAttempt, lastReceived, nextPing;
        Texture2D inviteTexture;
        bool OnlineTable => remoteHand != null && !Reviewing;
        bool ShowingRoomForm => onlinePage && room == null && !connecting && !retrying && !awaitingApproval;
        bool JoinRequestVisible => room != null && room.You == room.Host && !retrying &&
            !string.IsNullOrEmpty(room.RequestId) && modal == Window.None;
        bool CanSendMove => wire != null && !wire.Closed && !retrying && !movePending && !connecting;
        static double Now => Time.realtimeSinceStartupAsDouble;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void HoldemRememberRoom(string text);
        [DllImport("__Internal")] static extern string HoldemRestoreRoom();
#endif

        void InitOnline()
        {
            RandomRoomDefaults();
#if UNITY_WEBGL && !UNITY_EDITOR
            if (Uri.TryCreate(Application.absoluteURL, UriKind.Absolute, out var page))
            {
                serverAddress = RoomProtocol.WebServerAddress(page);
                if (page.Fragment.StartsWith("#/room/", StringComparison.Ordinal))
                {
                    string invite = page.Fragment.Substring(7);
                    if (RoomProtocol.Digits(invite, 6, 6))
                    {
                        onlinePage = true;
                        ChooseRoom(invite);
                    }
                }
                string saved = HoldemRestoreRoom();
                if (!string.IsNullOrEmpty(saved))
                {
                    var parts = saved.Split('|');
                    if (parts.Length == 3 && (roomCode.Length == 0 || roomCode == parts[1]) &&
                        RoomProtocol.ParseAddress(parts[0], out endpoint, out _) && RoomProtocol.Digits(parts[1], 6, 6))
                    {
                        roomCode = parts[1];
                        resumeToken = parts[2];
                        serverAddress = parts[0];
                        onlinePage = true;
                        BeginRetry();
                    }
                }
            }
#endif
        }

        void OpenOnline()
        {
            RandomRoomDefaults();
            ResetDirectory();
            onlinePage = true;
            creating = roomCode.Length == 0;
            failure = null;
            dirty = true;
        }

        void ConnectRoom()
        {
            if (connecting || wire != null) return;
            serverAddress = serverAddress.Trim();
            nickname = nickname.Trim();
            if (!RoomProtocol.ParseAddress(serverAddress, out endpoint, out var invited))
                { FailEntry("请输入服务器地址，例如 192.168.1.20:" + RoomProtocol.DefaultPort); return; }
            if (invited.Length != 0) { roomCode = invited; creating = false; }
            if (Application.absoluteURL.StartsWith("https:", StringComparison.OrdinalIgnoreCase) &&
                endpoint.StartsWith("ws:", StringComparison.Ordinal))
                { FailEntry("HTTPS 页面请连接 https 或 wss 地址"); return; }
            if (!RoomProtocol.ValidName(nickname))
                { FailEntry("昵称请填 1～5 个汉字或英文字母"); return; }
            if (!creating && !RoomProtocol.Digits(roomCode, 6, 6))
                { FailEntry("请填写 6 位房号"); return; }
            if (!RoomProtocol.ValidPin(FormPin))
                { FailEntry("口令必须是 4 位数字"); return; }
            modal = Window.None;
            failure = null;
            connecting = true;
            deadline = Now + 10;
            OpenWire(new RoomCommand { Op = creating ? "create" : "join", Nick = nickname, Pin = FormPin,
                Capacity = capacity, Code = roomCode, AutoNick = automaticName });
            joinPin = "";
            dirty = true;
        }

        static string Pack(RoomCommand command)
        {
            command.Protocol = RoomProtocol.Version;
            return JsonUtility.ToJson(command);
        }

        void OpenWire(RoomCommand command)
        {
            wire?.Close(false);
            wire = new RoomSocket(endpoint, Pack(command));
            lastReceived = Now;
            nextPing = Now + 7;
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
            bool retryPin = !creating && (modal == Window.RoomPin || message.Contains("口令"));
            DisconnectRoom(false);
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemRememberRoom("");
#endif
            failure = message;
            onlinePage = true;
            if (retryPin) modal = Window.RoomPin;
            dirty = true;
        }

        void BeginRetry()
        {
            if (!retrying)
            {
                retrying = true;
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
            if (retrying && Now > deadline) { FailEntry("重连超时，请重新加入房间"); return; }
            if (wire == null)
            {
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
                        FailEntry("版本不一致，请同时更新客户端和房间服务");
                        return;
                    }
                    if (packet.Type == "pending")
                    {
                        connecting = false;
                        awaitingApproval = true;
                        roomCode = packet.Code;
                        dirty = true;
                    }
                    else if (packet.Type == "welcome")
                    {
                        awaitingApproval = false;
                        memberPin = packet.Pin;
                        resumeToken = packet.Token;
                        roomCode = packet.Code;
                        inviteUrl = packet.Invite;
                        PrepareQr(packet.Qr);
#if UNITY_WEBGL && !UNITY_EDITOR
                        HoldemRememberRoom(endpoint + "|" + roomCode + "|" + resumeToken);
#endif
                    }
                    else if (packet.Type == "error")
                    {
                        if (connecting || retrying || awaitingApproval) { FailEntry(packet.Message); return; }
                        handlingRequest = null;
                        movePending = false;
                        Notify(packet.Message);
                    }
                    else if (packet.Type == "state") ReceiveState(packet);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("无法读取房间状态 " + e.GetType().Name);
                    FailEntry("房间数据异常，请检查版本或重新加入");
                    return;
                }
            }

            if (wire.Closed || (connecting && Now > deadline) || Now - lastReceived > (retrying ? 6 : 19))
            {
                if (string.IsNullOrEmpty(resumeToken)) FailEntry("无法连接，请检查服务是否启动和地址是否正确");
                else BeginRetry();
                return;
            }
            if (!retrying && !connecting && Now >= nextPing)
            {
                nextPing = Now + 7;
                SendRoom(new RoomCommand { Op = "ping" });
            }
        }

        void ReceiveState(RoomMessage message)
        {
            if (message.Members == null || message.Members.Length < 1 ||
                message.Members.Length > RoomProtocol.MaxSeats || message.Code != roomCode)
                throw new FormatException();
            bool sync = retrying;
            bool update = room == null || message.Revision != room.Revision || sync;
            room = message;
            connecting = retrying = awaitingApproval = false;
            if (handlingRequest != message.RequestId) handlingRequest = null;
            dirty = true;
            if (!message.HasHand)
            {
                if (remoteHand != null) ResetRemoteHand();
                return;
            }
            if (!update && remoteHand != null) return;
            var view = message.Frame;
            if (view == null || view.Seats == null || view.Seats.Length < 2 ||
                view.Seats.Length > RoomProtocol.MaxSeats || message.Names == null ||
                view.Seats.Length != message.Names.Length || view.Board == null || view.Board.Length > 5 ||
                view.Actor < -1 || view.Actor >= view.Seats.Length || !view.Seats[0].Visible ||
                (view.Settled && (view.Pots == null || view.Pots.Length == 0))) throw new FormatException();

            var previous = remoteHand?.Last;
            bool newHand = remoteHand == null || message.Hand != remoteHand.Number;
            bool sameTurn = !newHand && !sync && view.Actor >= 0 && previous.Actor == view.Actor;
            if (newHand || sync)
            {
                remoteHand = new HandRecord { Online = true, Number = message.Hand, Names = message.Names,
                    StartingSeats = message.Slots, RoomHand = message.HandKey, Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
                if (message.Earlier != null) remoteHand.Frames.AddRange(message.Earlier);
            }
            remoteHand.Frames.Add(view);
            if (!remoteHand.RestoreNames()) throw new FormatException();
            // Someone else may leave while this player is typing an amount. Keep
            // their original decision clock, raise selection and confirmation.
            if (sameTurn)
            {
                if (!view.CanRaise)
                {
                    showRaise = false;
                    if (modal == Window.Keypad || (modal == Window.AllIn && pending.Move != Move.Call))
                        modal = Window.None;
                }
                return;
            }
            if (newHand) previous = null;
            movePending = remoteSwept = showRaise = false;
            if (modal != Window.RoomLeave) modal = Window.None;
            liveMotion = null;
            liveSweep = null;
            payout = null;
            untilNext = .12f;
            clock.Reset(Now, message.TurnMs);

            if (view.Settled)
            {
                storage.Remember(remoteHand);
                payout = new PayoutFlight(view, 1, false, online:true);
                if (sync) payout.ResumeAt(message.AgeMs);
            }
            else if (!sync)
            {
                var cue = HandCue.From(previous, view);
                liveMotion = TableMotion.Create(view, cue, 1, false);
                audioCues.Cue(cue, view.YourTurn && liveMotion == null);
            }
            else if (view.YourTurn) audioCues.PlayerTurn();
        }

        // A disconnected seat still belongs to its owner. Nobody posts a new blind
        // while that seat is reserved, and a busted player will return to the lobby.
        string AfterPayout(bool waiting)
        {
            if (!OnlineTable) return "下一手发牌";
            if (retrying) return "正在重连";
            int continuing = 0;
            bool returning = false;
            foreach (var m in room.Members)
            {
                if (m.Id == room.You) returning = m.Out;
                if (m.Left || m.Out) continue;
                if (m.Seated && !m.Connected && waiting) return "等待 " + m.Nick + " 重连";
                if (m.Seated || (m.Ready && m.Connected)) continuing++;
            }
            if (waiting) return "等待房间同步";
            return returning || continuing < 2 ? "返回房间" : "下一手发牌";
        }

        bool OfflineSeat(TableView view, int i)
        {
            if (!OnlineTable || view.Settled) return false;
            int id = view.StartingSeat(i) + 1;
            foreach (var member in room.Members)
                if (member.Id == id) return !member.Connected;
            return false;
        }

        void ResetRemoteHand()
        {
            remoteHand = null;
            payout = null;
            liveMotion = null;
            liveSweep = null;
            movePending = showRaise = remoteSwept = false;
            if (modal != Window.RoomLeave) modal = Window.None;
            audioCues?.Stop();
            clock.Reset(Now);
        }

        void DisconnectRoom(bool leave)
        {
            wire?.Close(leave);
            wire = null;
            if (inviteTexture != null) Destroy(inviteTexture);
            inviteTexture = null;
            room = null;
            resumeToken = inviteUrl = null;
            connecting = retrying = awaitingApproval = false;
            handlingRequest = null;
            memberPin = joinPin = "";
            quitAfterLeave = false;
            modal = Window.None;
            ResetRemoteHand();
        }

        // The desktop window close button is an explicit exit too. A browser reload
        // instead keeps its per-tab reconnect token and uses the normal grace period.
        bool ConfirmWindowQuit()
        {
            if (room == null) return true;
            quitAfterLeave = true;
            Open(Window.RoomLeave);
            return false;
        }

        System.Collections.IEnumerator QuitAfterSend(RoomSocket closing)
        {
            double until = Now + 1.6;
            while (closing != null && !closing.Closed && Now < until) yield return null;
            Application.Quit();
        }

        void LeaveRoom()
        {
            bool quit = quitAfterLeave;
            var closing = wire;
            DisconnectRoom(true);
            ResetDirectory();
            onlinePage = false;
            roomCode = createPin = "";
            dirty = true;
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemRememberRoom("");
#endif
            if (quit) StartCoroutine(QuitAfterSend(closing));
        }

        void ExitOnline()
        {
            if (room != null) Open(Window.RoomLeave);
            else if (awaitingApproval)
            {
                DisconnectRoom(true);
                failure = null;
                dirty = true;
            }
            else LeaveRoom();
        }

        void PrepareQr(string bits)
        {
            if (inviteTexture != null) Destroy(inviteTexture);
            if (string.IsNullOrEmpty(bits) || bits.Length > 40000) return;
            int side = Mathf.RoundToInt(Mathf.Sqrt(bits.Length));
            if (side * side != bits.Length) return;
            inviteTexture = new Texture2D(side, side, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                inviteTexture.SetPixel(x, side - 1 - y, bits[y * side + x] == '1' ? Color.black : Color.white);
            inviteTexture.Apply(false, true);
        }
    }
}
