using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // The lobby never borrows the single-player session. One address works for both
        // a host on the local network and a remote room service behind HTTPS.
        void OnlineScreen()
        {
            float side = portrait ? 8 : compact ? 12 : 30;
            float size = compact || portrait ? 48 : 52;
            float y = (Header - size) / 2;
            Symbol(canvas, "room-back", "back", side, y, size, ExitOnline);
            if (!JoinRequestVisible || (!compact && !portrait)) Left(canvas, room == null ? "好友联机" : "房间 " + room.Code, side + size + 7, 0,
                W * .58f, Header, portrait || compact ? 20 : 25, White, true);
            if (room == null)
            {
                Left(canvas, "v" + Application.version, side + size + (portrait || compact ? 98 : 121), 2,
                    88, Header, portrait || compact ? 13 : 16, Muted);
                Right(canvas, "2～9 人  ·  真人桌", W - side - 195, 0, 183, Header, portrait || compact ? 14 : 17, Muted);
            }
            else if (!JoinRequestVisible || (!compact && !portrait))
            {
                // Only admitted members receive this value. The public directory never includes it.
                float widthPin = portrait || compact ? 143 : 185;
                Tap(canvas, "copy-lobby-pin", "口令 " + memberPin + "  复制", W - side - widthPin, y,
                    widthPin, size, portrait || compact ? 14 : 17, () => CopyRoomValue(memberPin));
            }
            Box(canvas, 0, Header - 1, W, 1, Line);

            float width = Mathf.Min(W - 2 * Margin, portrait ? 526 : compact ? 860 : 1080);
            float height = Mathf.Min(H - Header - (compact ? 12 : 30), portrait ? 650 : compact ? 387 : 554);
            var content = Box(canvas, (W - width) / 2, Header + (H - Header - height) * .46f, width, height, Clear);
            if (awaitingApproval)
            {
                Text(content, "等待房主同意", 0, height * .23f, width, 58, 25, Gold, TextAnchor.MiddleCenter, true);
                Text(content, "已申请加入房间 " + roomCode, 0, height * .23f + 61, width, 33, 17, White);
                Tap(content, "room-cancel", "撤回申请", width / 2 - 93, height * .66f, 186, 52, 18, ExitOnline);
            }
            else if (connecting || retrying)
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
                () => RoomTab(true), creating ? "selected" : "bare");
            Tap(form, "room-join-tab", "加入房间", half + 8, 0, half, tab, fs,
                () => RoomTab(false), creating ? "bare" : "selected");
            if (modal != Window.RoomPin)
            {
                RoomField(form, "address", "服务器", serverAddress, 256, top, width, step, fs);
                RoomField(form, "nick", "昵称", nickname, 5, top + step, width, step, fs);
            }
            float submitH = compact ? 48 : portrait ? 58 : 66;
            float submitY = compact ? h - submitH : portrait ? top + 4 * step + 61 : h - submitH - 16;
            if (creating)
            {
                RoomField(form, "pin", "口令", createPin, 4, top + 2 * step, width, step, fs);
                RoomField(form, "capacity", "人数上限", capacity.ToString(), 1, top + 3 * step, width, step, fs);
                Tap(form, "room-connect", "创建房间", 0, submitY, width, submitH, fs + 2, ConnectRoom, "primary");
                string hint = failure ?? "昵称支持中文 · 口令为 4 位数字";
                var tip = compact ? Text(parent, hint, 4, h * .56f, left - 24, 55, 14, failure == null ? Muted : Loss)
                    : Left(form, hint, 1, top + step * 4, width - 2, submitY - top - 4 * step, fs - 2, failure == null ? Muted : Loss);
                if (failure != null) tip.name = "room-error";
                tip.style.whiteSpace = WhiteSpace.Normal;
            }
            else
            {
                float y = top + 2 * step;
                RoomDirectory(form, y, width, h - y);
                if (portrait) return;
            }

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
                var detail = Text(parent, "好友输入正确口令即可入座并自动准备。对局中加入需房主同意，从下一手开始。", 0, infoY + 36,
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

        // Host approvals live in the header. No shield, pause or changes to the action bar.
        void AdmissionBanner()
        {
            float x = portrait ? 59 : compact ? 66 : W / 2 - 232;
            float width = portrait ? W - x - 8 : compact ? W - x - 169 : 464;
            float h = Header - (compact ? 4 : 8);
            var banner = Box(canvas, x, (Header - h) * .5f, width, h, Hex(0x493918), 11);
            banner.name = "join-request";
            Border(banner, Gold, 2);
            float button = portrait ? 66 : compact ? 80 : 92;
            float buttonsX = width - button * 2 - 17;
            string amount = room.PendingCount > 1 ? " · " + room.PendingCount : "";
            if (compact)
                Left(banner, room.Applicant + " 申请加入" + amount, 12, 0, buttonsX - 16, h - 4, 16, Gold, true);
            else
            {
                Left(banner, "加入申请" + amount, 13, 2, buttonsX - 16, (h - 5) * .45f, 14, Gold);
                Left(banner, room.Applicant, 13, (h - 5) * .45f, buttonsX - 16, (h - 5) * .55f, 19, White, true);
            }
            string id = room.RequestId;
            bool ready = id != handlingRequest && wire != null && !wire.Closed;
            Tap(banner, "join-reject", "拒绝", buttonsX, 4, button, h - 12, 16,
                () => RespondToRequest(id, false), "danger").SetEnabled(ready);
            Tap(banner, "join-approve", "同意", buttonsX + button + 6, 4, button, h - 12, 16,
                () => RespondToRequest(id, true), "primary").SetEnabled(ready);
        }

        void RespondToRequest(string id, bool approve)
        {
            if (!JoinRequestVisible || id == handlingRequest || room.RequestId != id) return;
            handlingRequest = id;
            SendRoom(new RoomCommand { Op = approve ? "approve" : "reject", Id = id });
            dirty = true;
        }

        void RoomLobby(VisualElement parent, float w, float h)
        {
            float fs = compact && room.Capacity >= 8 ? 14 : compact || portrait ? 16 : 19;
            var me = Array.Find(room.Members, m => m.Id == room.You);
            bool host = room.You == room.Host;
            bool canStart = !room.Playing && host && me.Ready && room.Members.Length >= 2 &&
                Array.TrueForAll(room.Members, m => m.Ready && m.Connected);
            float left = portrait ? 0 : w * .39f;
            float width = w - left;
            var list = Box(parent, left, 0, width, h, Clear);
            if (!portrait) DrawInvitation(parent, 0, 0, left - 30, h);
            float titleH = compact ? 31 : 58;
            Left(list, "入座玩家", 0, 0, width / 2, titleH, fs + 3, White, true);
            Right(list, room.Members.Length + " / " + room.Capacity + " 人", width / 2, 0, width / 2, titleH, fs, Mint);
            float buttonH = compact ? 48 : portrait ? 54 : 60;
            float statusH = compact ? 34 : 70;
            float y = h - buttonH;
            float row = Mathf.Min(compact ? 39 : 71, (y - statusH - titleH) / room.Capacity);
            for (int i = 0; i < room.Capacity; i++)
            {
                RoomMember p = Array.Find(room.Members, member => member.Id == i + 1);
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
                Left(list, p.Nick + (p.Id == room.You ? "  ·  你" : ""), d + 14, top, width * .39f, row, portrait && HasChinese(p.Nick) ? 14 : fs, White, true);
                if (p.Id == room.Host) Left(list, "房主", width * .51f, top, width * .2f, row, fs - 2, Gold);
                string status = p.Left ? "已离桌" : !p.Connected ? "掉线" : p.Out ? "已出局" : p.Seated ? "对局中" : p.Ready ? (room.Playing ? "下手入座" : "已准备") : "未准备";
                Right(list, status, width * .69f, top, width * .30f, row, fs - 1, !p.Connected ? Loss : p.Ready ? Mint : Muted);
            }
            string hint = me.Out ? "筹码已用完，等待本桌结束或离开房间" : room.Playing ?
                (me.Ready ? "已准备，下一手入座" : "牌局进行中，准备后下一手入座") :
                !string.IsNullOrEmpty(room.Message) ? room.Message + "，准备后再开桌" :
                canStart ? "所有人已准备，可以发牌" : host ? "至少两人入座并准备后，由你发牌" :
                me.Ready ? "已准备，等待房主发牌" : "准备好后等待房主发牌";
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
            float row = compact ? 35 : 47, btn = compact ? 40 : 49;
            float size = Mathf.Min(w * .9f, h - row * 3 - btn - 15, 247);
            float cx = x + w / 2;
            if (inviteTexture != null)
            {
                var qr = Box(parent, cx - size / 2, y + 2, size, size, White);
                qr.style.backgroundImage = new StyleBackground(inviteTexture);
            }
            string address = Uri.TryCreate(inviteUrl, UriKind.Absolute, out var url) ? url.GetLeftPart(UriPartial.Authority) : serverAddress;
            float line = y + size + 7;
            ShareLine(parent, "room-code", "房间号 " + room.Code, room.Code, x, line, w, row, Gold);
            ShareLine(parent, "room-pin", "口令 " + memberPin, memberPin, x, line + row, w, row, White);
            ShareLine(parent, "room-address", address, address, x, line + 2 * row, w, row, Muted);
            Tap(parent, "copy-invite", "复制邀请链接", x, line + 3 * row + 2, w, btn, 16,
                () => CopyRoomValue(inviteUrl), "accent");
        }

        void ShareLine(VisualElement parent, string key, string display, string value, float x, float y, float w, float h, Color color)
        {
            float bw = compact ? 49 : 64;
            var label = Left(parent, display, x + 2, y, w - bw - 8, h, key == "room-address" ?
                (compact ? 12 : 15) : (compact ? 15 : 18), color, key != "room-address");
            label.style.overflow = Overflow.Hidden;
            label.style.textOverflow = TextOverflow.Ellipsis;
            Tap(parent, "copy-" + key, "复制", x + w - bw, y + 2, bw, h - 4, compact ? 13 : 15,
                () => CopyRoomValue(value));
        }

        void InvitePanel()
        {
            Dialog(486, compact ? 355 : 542, "邀请好友", Close);
            DrawInvitation(panel, Pad, TitleH + 3, pw - 2 * Pad, ph - TitleH - 9);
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
                serverAddress = RoomProtocol.LocalAddress;
                failure = null;
                Notify("已请求启动，请查看服务窗口");
            }
            catch (Exception) { FailEntry("无法启动，请手动运行房间服务"); }
#endif
        }
    }
}
