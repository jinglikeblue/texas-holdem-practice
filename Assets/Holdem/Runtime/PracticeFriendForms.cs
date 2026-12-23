using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Friend rooms share the lobby address, but never the selected quick
    // table, its buy-in or a PIN left in the other dialog.
    public sealed partial class PracticeGame
    {
        float FriendFieldH => compact ? 44 : portrait ? 48 : 52;
        float FriendNoteSize => compact ? 13 : portrait ? 14 : 15;

        VisualElement FriendForm(bool create, out float width, out float height)
        {
            Dialog(compact ? 525 : 506, compact ? 350 : portrait ? 456 : 490,
                create ? "创建房间" : "加入房间", CancelFriend, 32);
            LobbyIcon(panel, create ? "bet" : "enter", Pad, (TitleH - 24) / 2, 24, Gold);
            width = pw - 2 * Pad;
            float buttonH = compact ? 44 : portrait ? 48 : 55;
            float bottom = ph - buttonH - (compact ? 11 : Pad);
            height = bottom - TitleH;
            var fields = Box(panel, Pad, TitleH, width, height, Clear);
            fields.name = "pin-fields";
            if (create) fields.AddToClassList("friend-create-fields");

            float serverH = compact && !create ? 28 : 44;
            float serverTop = compact ? 0 : 3;
            float localW = create && CanHostHere ? 109 : 0;
            LobbyIcon(fields, "server", 0, serverTop + (serverH - 18) * .5f, 18, Muted);
            var address = Left(fields, "服务器   " + FriendAddress, 25, serverTop, width - 25 - localW,
                serverH, FriendNoteSize, Muted);
            address.name = "friend-address";
            address.style.overflow = Overflow.Hidden;
            address.style.textOverflow = TextOverflow.Ellipsis;
            address.tooltip = FriendAddress;
            if (localW > 0)
            {
                var local = Tap(fields, "friend-local", friendLocal ? "用大厅地址" : "使用本机地址",
                    width - localW, serverTop, localW, 44, FriendNoteSize, ToggleFriendLocal, "bare");
                local.style.color = Mint;
            }

            float gap = portrait ? 10 : 12, cancelW = (width - gap) * .4f;
            Tap(panel, "friend-cancel", "取消", Pad, bottom, cancelW, buttonH, Font, CancelFriend);
            Tap(panel, "room-connect", create ? "确认创建" : "加入房间", Pad + cancelW + gap, bottom,
                width - cancelW - gap, buttonH, Font, ConnectRoom, "primary");
            return fields;
        }

        void FriendCreatePanel()
        {
            var fields = FriendForm(true, out float w, out float h);
            float y = compact ? 70 : portrait ? 79 : 85;
            float gap = portrait ? 7 : 9, randomW = portrait ? 88 : 103, copyW = portrait ? 55 : 68;
            float pinW = w - randomW - copyW - gap * 2;
            Left(fields, "房间口令", 0, y - 29, w, 26, Font - 1, White, true);
            RoomField(fields, "pin", "口令", createPin, 4, y, pinW, FriendFieldH + 6, Font + 2);
            var random = Tap(fields, "friend-random", "换一组", pinW + gap, y, randomW, FriendFieldH,
                Font - 1, NewFriendPin);
            random.style.paddingLeft = 22;
            LobbyIcon(random, "shuffle", portrait ? 8 : 10, (FriendFieldH - 20) / 2, 18, White);
            Tap(fields, "copy-pin", "复制", w - copyW, y, copyW, FriendFieldH, Font - 1,
                () => CopyRoomValue(createPin));

            float termsY = y + FriendFieldH + (compact ? 31 : 46);
            float termsH = compact ? 57 : portrait ? 70 : 76;
            Left(fields, "可直接使用随机口令，也可输入 4 位数字。", 0, y + FriendFieldH, w,
                termsY - y - FriendFieldH, FriendNoteSize, Muted);
            var terms = Box(fields, 0, termsY, w, termsH, Back, 10);
            float third = w / 3;
            void Term(int i, string title, string value)
            {
                if (i > 0) Box(terms, i * third, 10, 1, termsH - 20, Line);
                Text(terms, title, i * third, 3, third, termsH * .46f, FriendNoteSize, Muted);
                Text(terms, value, i * third, termsH * .46f, third, termsH * .47f, Font, Gold, TextAnchor.MiddleCenter, true);
            }
            Term(0, "房间上限", RoomProtocol.MaxSeats + " 人");
            Term(1, "盲注", Hand.SmallBlind + " / " + Hand.BigBlind);
            Term(2, "每人筹码", Hand.BuyIn.ToString("N0"));
            FriendHint(fields, termsY + termsH, w, h);
            RefreshFriendForm();
        }

        void FriendJoinPanel()
        {
            var fields = FriendForm(false, out float w, out float h);
            float y = compact ? 72 : portrait ? 87 : 91;
            float copyW = portrait ? 55 : 68, gap = portrait ? 7 : 9;
            float linkW = portrait || compact ? 119 : 132;
            Left(fields, "房间号", 0, y - 44, w - linkW, 44, Font - 1, White, true);
            var open = Tap(fields, "friend-list", "从列表选房", w - linkW, y - 44, linkW, 44,
                Font - 2, OpenFriendList, "bare");
            open.style.color = Mint;
            open.style.paddingLeft = 24;
            Icon(open, "log", 10, 13, 18, Mint);
            RoomField(fields, "code", "房间号", roomCode, 6, y, w - copyW - gap, FriendFieldH + 6, Font + 2);
            Tap(fields, "copy-code", "复制", w - copyW, y, copyW, FriendFieldH, Font - 1,
                () => CopyRoomValue(roomCode));

            // Reserve a stable row for the live listing. Arrival of a directory
            // response must not move the PIN field under a finger or the keyboard.
            y += FriendFieldH;
            float metaH = compact ? 23 : 33;
            var host = Left(fields, "", 0, y, w - 146, metaH, FriendNoteSize, Mint);
            host.name = "friend-row";
            host.style.overflow = Overflow.Hidden;
            host.style.textOverflow = TextOverflow.Ellipsis;
            Right(fields, "", w - 143, y, 68, metaH, FriendNoteSize, Mint).name = "friend-count";
            Right(fields, "", w - 72, y, 72, metaH, FriendNoteSize, Mint).name = "friend-state";
            y += metaH;
            float labelH = compact ? 25 : 37;
            Left(fields, "房间口令", 0, y, w, labelH, Font - 1, White, true);
            y += labelH;
            // WebGL uses a real DOM input. Give the reveal button a separate
            // hit area so it is never covered by that input.
            RoomField(fields, "pin", "口令", joinPin, 4, y, w - gap - FriendFieldH,
                FriendFieldH + 6, Font + 2);
            Tap(fields, "friend-reveal", "", w - FriendFieldH, y, FriendFieldH, FriendFieldH, 1, ToggleJoinPin);
            FriendHint(fields, y + FriendFieldH, w, h);
            RefreshFriendForm();
        }

        void FriendHint(VisualElement fields, float top, float width, float height)
        {
            var info = Text(fields, "i", 0, (height + top - 17) / 2, 17, 17, 12, Muted, TextAnchor.MiddleCenter, true);
            Border(info, Muted);
            Round(info, 9);
            var hint = Left(fields, "", 24, top, width - 24, height - top, FriendNoteSize, Muted);
            hint.style.whiteSpace = WhiteSpace.Normal;
            hint.name = "friend-hint";
        }

        // Typing and directory refreshes update only dependent controls.
        // Recreating the inputs here would lose focus and IME composition.
        void RefreshFriendForm()
        {
            if (!FriendFormOpen) return;
            bool create = modal == Window.FriendCreate;
            var fields = panel?.Q("pin-fields");
            if (fields == null || fields.ClassListContains("friend-create-fields") != create) return;
            var submit = panel.Q<Button>("room-connect");
            var hint = fields.Q<Label>("friend-hint") ?? fields.Q<Label>("room-error");
            if (hint == null || submit == null) return;

            bool pinValid = RoomProtocol.ValidPin(create ? createPin : joinPin);
            string error = failure;
            string help;
            if (create)
            {
                fields.Q<Button>("copy-pin").SetEnabled(pinValid);
                submit.SetEnabled(pinValid);
                help = friendLocal ? "建房时自动启动本机服务，请仅在可信局域网共享。" :
                    "创建后可分享邀请链接。至少两人在线入座，房主就能发牌。";
                if (!pinValid && string.IsNullOrEmpty(error)) error = "口令须为 4 位数字。";
            }
            else
            {
                bool hasCode = RoomProtocol.Digits(roomCode, 6, 6);
                var roomInfo = hasCode ? SelectedFriend : null;
                bool full = roomInfo != null && roomInfo.Count >= roomInfo.Capacity;
                bool playing = roomInfo?.Playing == true;
                fields.Q<Label>("friend-row").text = roomInfo == null ? "" : "房主  " + roomInfo.HostName;
                fields.Q<Label>("friend-count").text = roomInfo == null ? "" : roomInfo.Count + " / " + roomInfo.Capacity + " 人";
                var state = fields.Q<Label>("friend-state");
                state.text = roomInfo == null ? "" : full ? "已满座" : playing ? "对局中" : "等待中";
                state.style.color = full ? Red : playing ? Gold : Mint;
                fields.Q<Button>("copy-code").SetEnabled(hasCode);
                var eye = fields.Q<Button>("friend-reveal");
                string tooltip = joinPinVisible ? "隐藏口令" : "显示口令";
                if (eye.tooltip != tooltip)
                {
                    eye.Clear();
                    eye.tooltip = tooltip;
                    float inset = (FriendFieldH - 22) / 2;
                    LobbyIcon(eye, joinPinVisible ? "eye-off" : "eye", inset, inset, 20, Muted);
                }
                submit.text = full ? "房间已满" : playing ? "申请加入" : "加入房间";
                submit.SetEnabled(hasCode && pinValid && !full);
                help = roomInfo == null ? "已开局的房间需房主同意后才能入座。" :
                    playing ? "牌局正在进行，申请后等待房主同意。" : "加入后直接入座，等待房主发牌。";
                if (string.IsNullOrEmpty(error))
                {
                    if (full) error = "该房间已满，请选择其他房间。";
                    else if (!string.IsNullOrEmpty(roomCode) && !hasCode) error = "请填写 6 位数字房号。";
                    else if (!string.IsNullOrEmpty(joinPin) && !pinValid) error = "口令须为 4 位数字。";
                }
            }
            bool invalid = !string.IsNullOrEmpty(error);
            hint.name = invalid ? "room-error" : "friend-hint";
            hint.style.color = invalid ? Loss : Muted;
            hint.text = invalid ? error : help;
        }
    }
}
