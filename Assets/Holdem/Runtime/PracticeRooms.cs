using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        string editingKey, editingTitle, editingValue;
        int editingLimit;

        // The lobby never borrows the single-player session. One address works for both
        // a host on the local network and a remote room service behind HTTPS.
        void OnlineScreen()
        {
            float side = portrait ? 8 : compact ? 12 : 30;
            float size = compact || portrait ? 48 : 52;
            float y = (Header - size) / 2;
            Symbol(canvas, "room-back", "back", side, y, size, ExitOnline);
            Left(canvas, room == null ? "好友联机" : "房间 " + room.Code, side + size + 7, 0,
                W * .58f, Header, portrait || compact ? 20 : 25, White, true);
            Right(canvas, room == null ? "2～6 人  ·  真人桌" : room.Private ? "私密房间" : "好友房间",
                W - side - 195, 0, 183, Header, portrait || compact ? 14 : 17, Muted);
            Box(canvas, 0, Header - 1, W, 1, Line);

            float width = Mathf.Min(W - 2 * Margin, portrait ? 526 : compact ? 860 : 1080);
            float height = Mathf.Min(H - Header - (compact ? 12 : 30), portrait ? 650 : compact ? 387 : 554);
            var content = Box(canvas, (W - width) / 2, Header + (H - Header - height) * .46f, width, height, Clear);
            if (connecting || retrying)
            {
                Text(content, retrying ? "正在重连" : "正在连接房间服务", 0, height * .26f, width, 53, 22, Gold, TextAnchor.MiddleCenter, true);
                Text(content, retrying ? "断线后保留座位 30 秒" : "正在等待服务器响应", 0, height * .26f + 57, width, 36, 16, Muted);
                Tap(content, "room-cancel", "取消连接", width / 2 - 92, height * .67f, 184, 51, 17, LeaveRoom);
            }
            else if (room == null) RoomForm(content, width, height);
            else RoomLobby(content, width, height);
        }

        void RoomForm(VisualElement parent, float w, float h)
        {
            float left = portrait ? 0 : w * (compact ? .44f : .43f);
            float width = w - left;
            var form = Box(parent, left, 0, width, h, Clear);
            float fs = portrait || compact ? 16 : 19;
            float tab = compact ? 45 : portrait ? 53 : 60;
            float step = compact ? 52 : portrait ? 71 : 74;
            float top = tab + (compact ? 7 : 22);
            float half = (width - 8) / 2;
            Tap(form, "room-create-tab", "创建房间", 0, 0, half, tab, fs,
                () => { creating = true; failure = null; dirty = true; }, creating ? "selected" : "bare");
            Tap(form, "room-join-tab", "加入房间", half + 8, 0, half, tab, fs,
                () => { creating = false; failure = null; dirty = true; }, creating ? "bare" : "selected");
            RoomField(form, "address", "服务器", serverAddress, "IP 或网址", 256, top, width, step, fs);
            RoomField(form, "nick", "昵称", nickname, "留空随机 · 最多 5 个英文字母", 5, top + step, width, step, fs);
            RoomField(form, "pin", "口令", passcode, "选填 · 4～8 位数字", 8, top + 2 * step, width, step, fs);
            if (creating)
            {
                float labelW = compact ? 78 : portrait ? 82 : 116;
                Left(form, "人数上限", 0, top + step * 3, labelW, step - 6, fs, Muted);
                float unit = (width - labelW + 5) / 5;
                for (int i = 2; i <= 6; i++)
                {
                    int n = i;
                    Tap(form, "room-cap-" + n, n.ToString(), labelW + (i - 2) * unit, top + step * 3,
                        unit - 5, step - 6, fs + 1, () => { capacity = n; dirty = true; }, n == capacity ? "primary" : "");
                }
            }
            else RoomField(form, "code", "房间号", roomCode, "6 位数字", 6, top + step * 3, width, step, fs);

            float submitH = compact ? 48 : portrait ? 58 : 66;
            float submitY = compact ? h - submitH : portrait ? top + 4 * step + 61 : h - submitH - 16;
            Tap(form, "room-connect", creating ? "创建房间" : "加入房间", 0, submitY, width, submitH, fs + 2, ConnectRoom, "primary");

            // Compact landscape keeps the explanation beside the form instead of moving the controls.
            string hint = creating ? "房主开桌 · 至少两人准备后发牌" : "可把邀请链接粘贴到服务器栏";
            var tip = compact ? Text(parent, failure ?? hint, 4, h * .56f, left - 24, 55, 14, failure == null ? Muted : Loss)
                : Left(form, failure ?? hint, 1, top + step * 4, width - 2, submitY - top - 4 * step, fs - 2, failure == null ? Muted : Loss);
            tip.style.whiteSpace = WhiteSpace.Normal;

            float infoY = portrait ? submitY + submitH + 16 : compact ? 5 : 0;
            float infoW = portrait ? width : left - (compact ? 22 : 52);
            if (!portrait)
            {
                float art = Mathf.Min(h * (compact ? .35f : .48f), infoW * .65f);
                Hero(parent, infoW / 2, art / 2 + 2, art);
                infoY += art + (compact ? 2 : 15);
                Text(parent, "同桌练习", 0, infoY, infoW, compact ? 33 : 50, compact ? 21 : 29, White, TextAnchor.MiddleCenter, true);
                infoY += compact ? 34 : 56;
            }
            string help = "盲注 5 / 10 · 每人 1,000 虚拟筹码";
            Text(parent, help, 0, infoY, infoW, compact ? 26 : 32, compact ? 14 : 16, Gold);
            if (!compact && !portrait)
            {
                var detail = Text(parent, "只需一人启动房间服务。好友输入同一地址和房号，或扫描邀请二维码加入。", 0, infoY + 36,
                    infoW, 76, 17, Muted);
                detail.style.whiteSpace = WhiteSpace.Normal;
            }
            float launchH = compact ? 46 : 50;
            float launchY = portrait ? Mathf.Min(h - launchH, infoY + 38) : h - launchH - (compact ? 1 : 20);
            if (CanHostHere)
                Tap(parent, "room-launch", "启动局域网服务", 0, launchY, infoW, launchH, fs, LaunchRoomService, "accent");
            else
            {
                var line = Text(parent, creating ? "开桌前请先确认房间服务已启动" : "使用房主提供的地址或邀请链接",
                    0, launchY, infoW, launchH, compact ? 14 : 15, Muted);
                line.style.whiteSpace = WhiteSpace.Normal;
            }
        }

        void RoomField(VisualElement root, string key, string label, string value, string empty, int maxLen,
            float y, float w, float step, float font)
        {
            float lw = compact ? 78 : portrait ? 82 : 116;
            Left(root, label, 0, y, lw, step - 6, font, Muted);
            string text = value.Length == 0 ? empty : key == "pin" ? new string('*', value.Length) : value;
            var b = Tap(root, "field-" + key, text, lw, y, w - lw, step - 6,
                value.Length == 0 || key == "address" ? font - 2 : font + 1,
                () => EditRoomField(key, label, value, maxLen));
            b.enableRichText = false;
            b.style.unityTextAlign = TextAnchor.MiddleLeft;
            b.style.paddingLeft = 13;
            b.style.paddingRight = 9;
            b.style.overflow = Overflow.Hidden;
            b.style.textOverflow = TextOverflow.Ellipsis;
            if (value.Length == 0) b.style.color = Muted;
        }

        void EditRoomField(string key, string label, string current, int limit)
        {
            editingKey = key;
            editingTitle = label;
            editingValue = current;
            editingLimit = limit;
#if UNITY_WEBGL && !UNITY_EDITOR
            webEditing = true;
            UnityEngine.WebGLInput.captureAllKeyboardInput = false;
            HoldemRoomInput(key, label, current, limit);
#else
            Open(Window.RoomEntry);
#endif
        }

        void EntryPanel()
        {
            Dialog(540, 252, editingTitle, Close);
            var input = At(panel, new TextField(editingLimit, false, editingKey == "pin", '*') { name = "room-input" },
                Pad, TitleH + 14, pw - Pad * 2, 54);
            input.value = editingValue;
            input.style.fontSize = 20;
            input.style.color = White;
            var field = input.Q(className: "unity-base-field__input");
            if (field != null)
            {
                field.style.backgroundImage = StyleKeyword.None;
                field.style.backgroundColor = Back;
                field.style.color = White;
            }
            input.RegisterValueChangedCallback(e => editingValue = e.newValue);
            input.RegisterCallback<KeyDownEvent>(e => {
                if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                {
                    e.StopPropagation();
                    FinishRoomInput("1" + input.value);
                }
            });
            input.schedule.Execute(() => { input.Focus(); input.SelectAll(); });
            Tap(panel, "entry-ok", "确定", Pad, ph - 76, pw - 2 * Pad, 53, 18, () => FinishRoomInput("1" + input.value), "primary");
        }

        // Only these four form fields accept data from the WebGL editing overlay.
        [UnityEngine.Scripting.Preserve]
        public void FinishRoomInput(string result)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            UnityEngine.WebGLInput.captureAllKeyboardInput = true;
#endif
            webEditing = false;
            if (string.IsNullOrEmpty(result) || result[0] != '1') return;
            var text = result.Substring(1).Trim();
            if (text.Length > editingLimit) text = text.Substring(0, editingLimit);
            switch (editingKey)
            {
                case "address":
                    serverAddress = text;
                    if (RoomProtocol.ParseAddress(text, out _, out string invited) && invited.Length != 0)
                    {
                        roomCode = invited;
                        creating = false;
                        serverAddress = text.Split('#')[0].TrimEnd('/');
                    }
                    break;
                case "nick": nickname = text; break;
                case "pin": passcode = text; break;
                case "code": roomCode = text; break;
            }
            failure = null;
            Close();
        }

        void RoomLobby(VisualElement parent, float w, float h)
        {
            float fs = compact || portrait ? 16 : 19;
            var me = Array.Find(room.Members, m => m.Id == room.You);
            bool host = room.You == room.Host;
            bool canStart = !room.Playing && host && me.Ready && room.Members.Length >= 2 &&
                Array.TrueForAll(room.Members, m => m.Ready && m.Connected);
            float left = portrait ? 0 : w * .39f;
            float width = w - left;
            var list = Box(parent, left, 0, width, h, Clear);
            if (!portrait) DrawInvitation(parent, 0, 0, left - 30, h);
            float titleH = compact ? 38 : 65;
            Left(list, "入座玩家", 0, 0, width / 2, titleH, fs + 3, White, true);
            Right(list, room.Members.Length + " / " + room.Capacity + " 人", width / 2, 0, width / 2, titleH, fs, Mint);
            float buttonH = compact ? 48 : portrait ? 54 : 60;
            float statusH = compact ? 38 : 77;
            float y = h - buttonH;
            float row = Mathf.Min(compact ? 39 : 71, (y - statusH - titleH) / room.Capacity);
            for (int i = 0; i < room.Capacity; i++)
            {
                RoomMember p = i < room.Members.Length ? room.Members[i] : null;
                float top = titleH + row * i, d = Mathf.Min(row - 6, compact ? 30 : 42);
                Box(list, 0, top, width, 1, Line);
                var index = Text(list, (i + 1).ToString(), 1, top + (row - d) / 2, d, d, fs - 1,
                    p == null ? Muted : p.Id == room.Host ? Ink : White, TextAnchor.MiddleCenter, true);
                index.style.backgroundColor = p == null ? Back : p.Id == room.Host ? Gold : Panel;
                Round(index, d / 2);
                if (p == null)
                {
                    Left(list, "空位", d + 14, top, width * .44f, row, fs - 1, Muted);
                    continue;
                }
                Left(list, p.Nick + (p.Id == room.You ? "  ·  你" : ""), d + 14, top, width * .39f, row, fs, White, true);
                if (p.Id == room.Host) Left(list, "房主", width * .51f, top, width * .2f, row, fs - 2, Gold);
                string status = p.Left ? "已离桌" : !p.Connected ? "掉线" : p.Out ? "已出局" : p.Seated ? "对局中" : p.Ready ? "已准备" : "未准备";
                Right(list, status, width * .69f, top, width * .30f, row, fs - 1, !p.Connected ? Loss : p.Ready ? Mint : Muted);
            }
            string hint = me.Out ? "筹码已用完，等待本桌结束或离开房间" : room.Playing ?
                (me.Ready ? "已准备，下一手入座" : "牌局进行中，准备后下一手入座") :
                !string.IsNullOrEmpty(room.Message) ? room.Message + "，准备后再开桌" :
                canStart ? "所有人已准备，可以发牌" : host ? "至少两人入座并准备后，由你发牌" : "准备好后等待房主发牌";
            var statusLine = Text(list, hint, 0, y - statusH, width, statusH, fs - 2, Muted);
            statusLine.style.whiteSpace = WhiteSpace.Normal;
            float bw = (width - 10) / 2;
            Tap(list, "room-invite", "邀请好友", 0, y, bw, buttonH, fs, () => Open(Window.Invite), "accent");
            if (me.Out) Tap(list, "room-out", "离开房间", bw + 10, y, bw, buttonH, fs, ExitOnline);
            else if (host && me.Ready && !room.Playing)
                Tap(list, "room-start", "开始发牌", bw + 10, y, bw, buttonH, fs,
                    () => SendRoom(new RoomCommand { Op = "start" }), "primary").SetEnabled(canStart);
            else Tap(list, "room-ready", me.Ready ? "取消准备" : "准备", bw + 10, y, bw, buttonH, fs,
                () => SendRoom(new RoomCommand { Op = "ready", Ready = !me.Ready }), me.Ready ? "selected" : "primary");
        }

        void DrawInvitation(VisualElement parent, float x, float y, float w, float h)
        {
            float size = Mathf.Min(w * .86f, h - 132, 260);
            float cx = x + w / 2;
            if (inviteTexture != null)
            {
                var qr = Box(parent, cx - size / 2, y + 3, size, size, White);
                qr.style.backgroundImage = new StyleBackground(inviteTexture);
            }
            Text(parent, "房间号 " + room.Code, x, y + size + 5, w, 39, 20, Gold, TextAnchor.MiddleCenter, true);
            string host = Uri.TryCreate(inviteUrl, UriKind.Absolute, out var address) ? address.Authority : "";
            var server = Text(parent, host, x, y + size + 44, w, 24, 14, Muted);
            server.style.overflow = Overflow.Hidden;
            server.style.textOverflow = TextOverflow.Ellipsis;
            Tap(parent, "copy-invite", "复制邀请链接", cx - Mathf.Min(118, w / 2), y + size + 76, Mathf.Min(236, w), 46, 16, CopyInvite);
        }

        void InvitePanel()
        {
            Dialog(466, compact ? 353 : 510, "邀请好友", Close);
            DrawInvitation(panel, Pad, TitleH + 5, pw - 2 * Pad, ph - TitleH - 12);
        }

        void CopyInvite()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            HoldemCopyInvite(inviteUrl);
#else
            GUIUtility.systemCopyBuffer = inviteUrl;
#endif
            Notify("邀请链接已准备好，私密房间请另发口令");
        }

        void OnlineWaiting(VisualElement bar, float w, float h)
        {
            float bw = compact ? w - 24 : portrait ? (w - 40) / 2 : 182;
            float y = compact || portrait ? h - 78 : (h - 58) / 2;
            Tap(bar, "online-info", "房间信息", compact ? 12 : w - bw - (portrait ? 15 : 40), y, bw, 58, 17,
                () => Open(Window.Invite));
            if (portrait || compact) Tap(bar, "online-actions", "行动记录", compact ? 12 : 15,
                compact ? y - 68 : y, bw, 58, 17, () => Open(Window.Actions), "bare");
        }

        static string ServiceBinary => Path.Combine(Application.dataPath, "..", "RoomServer", "Holdem.RoomServer.exe");
        static bool CanHostHere
        {
            get
            {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                return File.Exists(ServiceBinary);
#else
                return false;
#endif
            }
        }

        // Only an explicit press launches a separate console. Closing the game leaves the room running.
        void LaunchRoomService()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            try
            {
                var file = Path.GetFullPath(ServiceBinary);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                    FileName = file, WorkingDirectory = Path.GetDirectoryName(file), UseShellExecute = true, Arguments = "--lan"
                });
                serverAddress = "127.0.0.1:8080";
                failure = null;
                Notify("已请求启动，请查看服务窗口");
            }
            catch (Exception) { FailEntry("无法启动，请手动运行房间服务"); }
#endif
        }
    }
}
