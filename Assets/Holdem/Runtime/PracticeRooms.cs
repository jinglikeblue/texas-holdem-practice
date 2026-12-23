using System;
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
            if (WaitingForSeat)
            {
                NextHandScreen();
                return;
            }
            float side = portrait ? 8 : compact ? 12 : 30;
            float size = compact || portrait ? 48 : 52;
            float y = (Header - size) / 2;
            bool underBack = ShowRoomPing && portrait && ShortHeader;
            Symbol(canvas, "room-back", "back", underBack ? 6 : side,
                underBack ? 2 : y, underBack ? 44 : size, ExitOnline);
            float titleX = side + size + 7;
            float contentTop = Header;
            float widthPin = portrait || compact ? 143 : 185;
            if (ShowRoomPing)
            {
                float right = W - side - (retrying && AwayNow ? AwayWidth : HasInvitation ? widthPin : 0);
                RoomHeading("房间 " + (room?.Code ?? roomCode), "room-title", titleX, right,
                    portrait ? 18 : compact ? 20 : 25);
            }
            if (room == null && !ShowRoomPing)
            {
                Left(canvas, "联机对战", titleX, 0, 115, portrait ? 39 : Header,
                    portrait ? 18 : compact ? 20 : 25, White, true);
                float limitX = titleX + (portrait || compact ? 96 : 117);
                Left(canvas, "最多 " + RoomProtocol.MaxSeats + " 人", portrait ? titleX : limitX,
                    portrait ? 34 : 0, 88, portrait ? 25 : Header, portrait ? 13 : compact ? 15 : 18, Mint, true).name = "room-limit";
                if (InRoomBrowser)
                {
                    float right = MenuTools(W - side, Header) - 10;
                    if (CanHostHere && portrait)
                    {
                        WebShareBar(Margin, Header, W - 2 * Margin, 44);
                        contentTop += 54;
                    }
                    else if (CanHostHere)
                    {
                        float widthAvailable = Mathf.Min(490, right - limitX - 85);
                        float heightAvailable = compact ? 43 : 50;
                        WebShareBar(right - widthAvailable, (Header - heightAvailable) / 2, widthAvailable, heightAvailable);
                    }
                }
            }
            else if (retrying && AwayNow)
                AwayButton(W - side - AwayWidth, y, AwayWidth, size);
            else if (HasInvitation && (!JoinRequestVisible || (!compact && !portrait)))
            {
                // Only admitted members receive this value. The public directory never includes it.
                Tap(canvas, "copy-lobby-pin", "口令 " + memberPin + "  复制", W - side - widthPin, y,
                    widthPin, size, portrait || compact ? 14 : 17, () => CopyRoomValue(memberPin));
            }
            Box(canvas, 0, contentTop - 1, W, 1, Line);

            if (InRoomBrowser && !string.IsNullOrEmpty(publicMessage))
            {
                float bh=compact?31:39;
                LobbyNotice(canvas,contentTop+3,bh);
                contentTop+=bh+5;
            }
            if (InRoomBrowser && quickMode) { QuickBrowser(contentTop); return; }
            float width = Mathf.Min(W - 2 * Margin, portrait ? 526 : compact ? 860 : 1080);
            float height = Mathf.Min(H - contentTop - (compact ? 12 : 30), portrait ? 650 : compact ? 387 : 554);
            var content = Box(canvas, (W - width) / 2, contentTop + (H - contentTop - height) * .46f, width, height, Clear);
            if (awaitingApproval)
            {
                Text(content, "等待房主同意", 0, height * .23f, width, 58, 25, Gold, TextAnchor.MiddleCenter, true);
                Text(content, "已申请加入房间 " + roomCode, 0, height * .23f + 61, width, 33, 17, White);
                Tap(content, "room-cancel", "撤回申请", width / 2 - 93, height * .66f, 186, 52, 18, ExitOnline);
            }
            else if (connecting || retrying)
            {
                Text(content, retrying ? "正在重连" : OpeningLocalRoom ? "正在准备本机房间" : "正在连接房间服务",
                    0, height * .26f, width, 53, 22, Gold, TextAnchor.MiddleCenter, true);
                Text(content, retrying ? room?.Watching == true ? "正在恢复观战视角" : "断线后保留座位 30 秒" : OpeningLocalRoom ? "服务就绪后会自动开房" : "正在等待服务器响应",
                    0, height * .26f + 57, width, 36, 16, Muted);
                Tap(content, "room-cancel", "取消连接", width / 2 - 92, height * .67f, 184, 51, 17, LeaveRoom);
            }
            else if (room == null) RoomForm(content, width, height);
            else if (QuickRoom) QuickIdle(content,width,height);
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
            RoomTabs(form,width,tab);
            if (modal != Window.RoomPin)
                RoomField(form, "address", "服务器", serverAddress, RoomProtocol.MaxAddressLength, top, width, step, fs);
            float submitH = compact ? 48 : portrait ? 58 : 66;
            float submitY = top + 2 * step + (compact ? 49 : portrait ? 65 : 79);
            if (creating)
            {
                RoomField(form, "pin", "口令", createPin, 4, top + step, width, step, fs);
                Tap(form, "room-connect", "创建房间", 0, submitY, width, submitH, fs + 2, ConnectRoom, "primary");
                string hint = failure ?? (CanHostHere ? "本机开房将自动启动局域网服务 · 仅限可信网络" : "口令为 4 位数字，可直接使用随机口令");
                var tip = Left(form, hint, 1, top + step * 2, width - 2, submitY - top - 2 * step,
                    fs - 2, failure == null ? Muted : Loss);
                if (failure != null) tip.name = "room-error";
                tip.style.whiteSpace = WhiteSpace.Normal;
            }
            else
            {
                float y = top + step;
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
                var detail = Text(parent, "至少两人在线入座即可发牌。局中凭邀请可直接观战，入座须房主同意。", 0, infoY + 36,
                    infoW, 76, 17, Muted);
                detail.style.whiteSpace = WhiteSpace.Normal;
            }
            float launchH = compact ? 46 : 50;
            float launchY = portrait ? Mathf.Min(h - launchH, infoY + 38) : h - launchH - (compact ? 1 : 20);
            if (CanHostHere && creating)
                Tap(parent, "room-local", "使用本机地址", 0, launchY, infoW, launchH, fs, () => {
                    serverAddress = DesktopAddress;
                    failure = null;
                    dirty = true;
                }, "accent");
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
            // A compact single request releases only its left margin to Ping.
            float x = portrait ? 59 : compact ? (MultipleApplications ? 66 : 151) : W / 2 - 232;
            float width = portrait ? W - x - (OnlineTable && !Watching ? AwayWidth + 11 : 8) : compact ? W - x - 147 : 464;
            float h = Header - (compact ? 4 : 8);
            if (MultipleApplications)
            {
                // One compact target in the same header space. Opening the list is
                // explicit and does not disturb the current raise editor or timer.
                float bh = Mathf.Min(50, h), bw = Mathf.Min(width, portrait ? 158 : 184);
                var open = Tap(canvas, "join-requests", "加入申请", x + (width - bw) / 2, (Header - bh) / 2,
                    bw, bh, portrait ? 16 : 18, () => {
                        if (JoinRequestVisible && MultipleApplications)
                        {
                            admissionOffset = 0;
                            Open(Window.Applications);
                        }
                    });
                open.style.backgroundColor = Hex(0x493918);
                open.style.color = Gold;
                Border(open, Gold, 1.4f);
                Icon(open, "players", 10, (bh - 26) / 2, 24, Gold);
                var count = Box(open, bw - 38, (bh - 29) / 2, 26, 26, Gold, 13);
                Text(count, room.Applications.Length.ToString(), 0, -1, 26, 27, 15, Ink, bold:true);
                open.tooltip = "加入申请 · " + room.Applications.Length;
                return;
            }
            var banner = Box(canvas, x, (Header - h) * .5f, width, h, Hex(0x493918), 11);
            banner.name = "join-request";
            Border(banner, Gold, 2);
            float button = portrait ? (width < 290 ? 53 : 66) : compact ? 80 : 92;
            float buttonsX = width - button * 2 - 17;
            string amount = room.PendingCount > 1 ? " · " + room.PendingCount : "";
            if (compact)
            {
                var applicant = Left(banner, room.Applicant + " 申请加入" + amount, 12, 0, buttonsX - 16, h - 4, 16, Gold, true);
                FitNickname(applicant, applicant.text, buttonsX - 16, 16, true);
            }
            else
            {
                Left(banner, "加入申请" + amount, 13, 2, buttonsX - 16, (h - 5) * .45f, 14, Gold);
                var applicant = Left(banner, room.Applicant, 13, (h - 5) * .45f, buttonsX - 16, (h - 5) * .55f, 19, White, true);
                FitNickname(applicant, room.Applicant, buttonsX - 16, 19, true, inspect:true);
            }
            string id = room.RequestId;
            AdmissionButtons(banner, id, buttonsX, 4, button, h - 12, "");
        }

        float admissionOffset;

        void ApplicationsPanel()
        {
            var entries = room.Applications;
            float step = compact ? 58 : 65;
            Dialog(522, TitleH + step * entries.Length + 16, "加入申请 · " + entries.Length, Close);
            var scroll = Scroll(TitleH + 4, ph - TitleH - 12, pw - 2 * Pad, out var list);
            scroll.name = "join-list";
            float width = pw - 2 * Pad - 18;
            float button = Mathf.Clamp((width - 119) * .5f, 53, 86);
            float buttonsX = width - button * 2 - 6;

            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                float top = step * i, h = step - 12;
                var name = Left(list, entry.Nick, 0, top + 5, buttonsX - 6, h, Font, White, true);
                FitNickname(name, entry.Nick, buttonsX - 6, Font, true, inspect:true);
                AdmissionButtons(list, entry.Id, buttonsX, top + 5, button, h, "-" + i);
                if (i + 1 < entries.Length) Box(list, 0, top + step - 1, width, 1, Line);
            }
            list.style.height = entries.Length * step;
            float restore = admissionOffset;
            scroll.schedule.Execute(() => scroll.scrollOffset = new Vector2(0, restore));
            scroll.verticalScroller.valueChanged += value => admissionOffset = value;
        }

        void AdmissionButtons(VisualElement parent, string id, float x, float y, float w, float h, string suffix)
        {
            bool ready = !handlingRequests.Contains(id) && wire != null && !wire.Closed;
            Tap(parent, "join-reject" + suffix, "拒绝", x, y, w, h, 16,
                () => RespondToRequest(id, false), "danger").SetEnabled(ready);
            Tap(parent, "join-approve" + suffix, "同意", x + w + 6, y, w, h, 16,
                () => RespondToRequest(id, true), "primary").SetEnabled(ready);
        }

        // A connection may withdraw between pointer down and click. Match the
        // immutable request id, never the row index or the displayed nickname.
        bool HasApplication(string id) => AmHost && !string.IsNullOrEmpty(id) &&
            (room.RequestId == id || (room.Applications != null && Array.Exists(room.Applications, r => r.Id == id)));

        void RespondToRequest(string id, bool approve)
        {
            if ((!JoinRequestVisible && modal != Window.Applications) || retrying || wire == null || wire.Closed ||
                !HasApplication(id) || !handlingRequests.Add(id)) return;
            SendRoom(new RoomCommand { Op = approve ? "approve" : "reject", Id = id });
            dirty = true;
        }

        void RoomLobby(VisualElement parent, float w, float h)
        {
            bool small = portrait || compact;
            float fs = compact ? 14 : portrait ? 16 : 19;
            float left = portrait || !HasInvitation ? 0 : w * .39f, width = w - left;
            var list = Box(parent, left, 0, width, h, Clear);
            if (left > 0) DrawInvitation(parent, 0, 0, left - 30, h);
            float titleH = compact ? 45 : 58;
            Left(list, room.Watching ? "你在观战" : "入座玩家", 0, 0, width * .34f, titleH, fs + 1, White, true);
            string occupancy = room.Members.Length + " / " + room.Capacity + " 人" +
                (room.Observers.Length > 0 ? " · 观战 " + room.Observers.Length : "");
            Right(list, occupancy, width * .28f, 0, width * .72f - (small ? 82 : 116), titleH, fs - 1, Mint);
            float mw = small ? 74 : 106;
            Tap(list, "room-members", AmHost ? "管理" : "成员", width - mw, 1, mw, titleH - 6, fs - 1,
                () => Open(Window.Members));
            float buttonH = compact ? 48 : portrait ? 54 : 60;
            float statusH = compact ? 35 : 61;
            float y = h - buttonH;
            float available = y - statusH - titleH;
            float row = Mathf.Clamp(available / room.Capacity, 50, 71);
            VisualElement body;
            float rw = width;
            if (row * room.Capacity > available + .5f)
            {
                var scroll = Scroll(titleH, available, width, out body, list);
                scroll.name = "lobby-seats";
                rw -= 18;
                body.style.height = row * room.Capacity;
            }
            else body = Box(list, 0, titleH, width, available, Clear);
            // List occupied positions and only the vacancies the room can take.
            // Physical seat ids may exceed a custom player limit.
            int slots = 0;
            foreach (var person in room.Members) slots |= 1 << (person.Id - 1);
            for (int n = room.Members.Length; n < room.Capacity; n++)
                slots |= 1 << (RoomProtocol.AvailableSeat(slots) - 1);
            int online = 0, line = 0;
            for (int i = 0; i < RoomProtocol.MaxSeats; i++)
            {
                if ((slots & (1 << i)) == 0) continue;
                RoomMember member = Array.Find(room.Members, m => m.Id == i + 1);
                if (member != null && member.Connected) online++;
                MemberRow(body, member, i + 1, row * line++, row, rw, true);
            }
            int offline = room.Members.Length - online;
            string hint = room.Watching ? "观战中 · 仅观看，不占座位" :
                !AmHost ? "已入座，等待房主发牌" :
                !room.CanStart ? "至少需要两人在线入座" :
                online + " 人可发牌" + (offline == 0 ? " · 全部在线" : " · " + offline + " 人掉线，本手跳过");
            var status = Text(list, hint, 0, y - statusH, width, statusH, fs - 1, Muted);
            status.name = "room-status";
            status.style.whiteSpace = WhiteSpace.Normal;
            if (room.Watching)
            {
                // A player who busted keeps the room ledger. Invited observers
                // without a buy-in must not gain a score button or a score request.
                int actions = 1 + (room.CanApply ? 1 : 0) + (room.CanScore ? 1 : 0);
                int columns = Mathf.Max(2, actions);
                float slot = (width - (columns - 1) * 8) / columns;
                float x = actions == 1 ? (width - slot) / 2 : 0;
                if (room.CanApply)
                {
                    Tap(list, "watch-apply", "入座", x, y, slot, buttonH, fs, RequestSeat, "primary").SetEnabled(!applyingSeat);
                    x += slot + 8;
                }
                if (room.CanScore)
                {
                    Tap(list, "room-scores", "房间积分", x, y, slot, buttonH, fs, OpenScores, "learn");
                    x += slot + 8;
                }
                Tap(list, "room-out", "退出观战", x, y, slot, buttonH, fs, ExitOnline);
                return;
            }
            bool third = AmHost;
            float gap = portrait || compact ? 7 : 10;
            float bw = third ? (width - 2 * gap) / 3 : (width - gap) / 2;
            Tap(list, "room-invite", "邀请好友", 0, y, bw, buttonH, fs, () => Open(Window.Invite), "accent");
            Tap(list, "room-scores", "房间积分", bw + gap, y, bw, buttonH, fs, OpenScores, "learn");
            if (AmHost)
                Tap(list, "room-start", "开牌发牌", 2 * (bw + gap), y, bw, buttonH, fs,
                    () => SendRoom(new RoomCommand { Op = "start" }), "primary").SetEnabled(room.CanStart);
        }

        void DrawInvitation(VisualElement parent, float x, float y, float w, float h)
        {
            float row = compact ? 35 : 47, btn = compact ? 40 : 49;
            float noteH = compact ? 22 : 31;
            float size = Mathf.Min(w * .9f, h - row * 3 - btn - noteH - 14, 247);
            float cx = x + w / 2;
            if (inviteTexture != null)
            {
                var qr = Box(parent, cx - size / 2, y + 2, size, size, White);
                qr.style.backgroundImage = new StyleBackground(inviteTexture);
            }
            string address = Uri.TryCreate(inviteUrl, UriKind.Absolute, out var url) ? url.GetLeftPart(UriPartial.Authority) : serverAddress;
            float line = y + size + 7;
            if (QuickRoom)
            {
                Text(parent,room.Table.Name+"  ·  #"+room.Code,x,line,w,row,Font,Gold,TextAnchor.MiddleCenter,true);
                Text(parent,"带入 "+room.Table.Bounds,x,line+row,w,row,Font-1,White);
                Text(parent,"扫码或打开链接可直接观战，入座前确认带入",x,line+2*row,w,row,compact?12:14,Muted);
                Tap(parent,"copy-invite","复制邀请链接",x,line+3*row+2,w,btn,16,()=>CopyRoomValue(inviteUrl),"accent");
                return;
            }
            ShareLine(parent, "room-code", "房间号 " + room.Code, room.Code, x, line, w, row, Gold);
            ShareLine(parent, "room-pin", "口令 " + memberPin, memberPin, x, line + row, w, row, White);
            ShareLine(parent, "room-address", address, address, x, line + 2 * row, w, row, Muted);
            Tap(parent, "copy-invite", "复制邀请链接", x, line + 3 * row + 2, w, btn, 16,
                () => CopyRoomValue(inviteUrl), "accent");
            Text(parent, "持链接直接观战，局中入座须房主同意", x, line + 3 * row + btn + 3, w,
                noteH, compact ? 12 : 14, Muted);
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
                () => Open(Window.Members));
            if (CanForce)
            {
                var member = FindVisit(room.ActingVisit);
                Tap(bar, "force-away", "强制暂离", compact ? 12 : portrait ? 15 : w - bw * 2 - 52,
                    compact ? y - 68 : y, bw, 58, 17, () => AskManagement(member, true), "learn");
            }
        }
    }
}
