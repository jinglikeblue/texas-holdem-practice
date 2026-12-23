using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        // WebGL owns just one socket. Switching catalogues cancels the previous
        // read before another request can claim the bridge.
        RoomSocket directoryWire;
        RoomListing[] listings = Array.Empty<RoomListing>();
        string directoryStatus, friendListStatus;
        double nextList, listDeadline;
        bool listingFriends, friendLocal, joinPinVisible;
        Window friendAttempt;
        VisualElement directoryRoot;
        float directoryWidth, directoryHeight;

        bool FriendFormOpen => modal == Window.FriendCreate || modal == Window.RoomPin;
        bool LookingUpFriends => modal == Window.RoomPin || modal == Window.FriendList;
        bool BrowsingRooms => InRoomBrowser && (modal == Window.None || modal == Window.QuickBuy || LookingUpFriends);
        string FriendAddress => friendLocal && CanHostHere ? DesktopAddress : serverAddress;
        RoomListing SelectedFriend => Array.Find(listings, item => item.Code == roomCode);

        void StopDirectory()
        {
            directoryWire?.Close(false);
            directoryWire = null;
            nextList = 0;
        }

        // Only a new server or a fresh entry from home invalidates table selection.
        void ResetDirectory(bool resetSelection = false)
        {
            StopDirectory();
            listings = Array.Empty<RoomListing>();
            friendListStatus = "正在查询好友房…";
            directoryStatus = "正在查询房间…";
            nextList = Now + .38;
            if (resetSelection)
            {
                vacanciesOnly = false;
                stakeFilter = buyFilter = 0;
                // A local fallback can change ports while the join dialog is open.
                joinPin = "";
                joinPinVisible = false;
                if (modal == Window.RoomPin)
                {
                    SetFormValue("pin", "");
                    SetJoinPinVisibility();
                }
            }
            ResetQuickList(resetSelection);
        }

        void ClearFriendDraft()
        {
            creating = friendLocal = joinPinVisible = false;
            friendAttempt = Window.None;
            roomCode = joinPin = createPin = "";
            failure = null;
        }

        void OpenFriendCreate()
        {
            if (!InRoomBrowser || modal != Window.None) return;
            StopDirectory();
            ClearFriendDraft();
            creating = true;
            RandomRoomDefaults();
            Open(Window.FriendCreate);
        }

        void OpenFriendJoin()
        {
            if (!InRoomBrowser || modal != Window.None) return;
            StopDirectory();
            ClearFriendDraft();
            Open(Window.RoomPin);
        }

        void OpenFriendList()
        {
            if (modal != Window.RoomPin) return;
            StopDirectory();
            failure = null;
            joinPinVisible = false;
            Open(Window.FriendList);
        }

        void ChooseRoom(string code)
        {
            StopDirectory();
            ClearFriendDraft();
            roomCode = code;
            Open(Window.RoomPin);
        }

        void BackToFriendJoin()
        {
            StopDirectory();
            Open(Window.RoomPin);
        }

        void CancelFriend()
        {
            StopDirectory();
            ClearFriendDraft();
            Close();
        }

        void ToggleFriendLocal()
        {
            if (!CanHostHere || modal != Window.FriendCreate) return;
            friendLocal = !friendLocal;
            failure = null;
            dirty = true;
        }

        void NewFriendPin()
        {
            if (modal != Window.FriendCreate) return;
            string previous = createPin;
            do RandomRoomDefaults(); while (previous == createPin);
            SetFormValue("pin", createPin);
            failure = null;
            RefreshFriendForm();
        }

        void ToggleJoinPin()
        {
            if (modal != Window.RoomPin) return;
            joinPinVisible = !joinPinVisible;
            SetJoinPinVisibility();
            RefreshFriendForm();
        }

        void PumpDirectory()
        {
            bool friends = LookingUpFriends;
            if (directoryWire != null && listingFriends != friends) StopDirectory();
            if (directoryWire == null)
            {
                if (Now < nextList) return;
                if (!RoomProtocol.ParseAddress(serverAddress, out var url, out _) ||
                    (Application.absoluteURL.StartsWith("https:", StringComparison.OrdinalIgnoreCase) &&
                     url.StartsWith("ws:", StringComparison.Ordinal)))
                {
                    DirectoryResult(null, "请检查服务器地址和协议");
                    return;
                }
                listingFriends = friends;
                listDeadline = Now + 6;
                var request = friends ? new RoomCommand { Op = "list" } :
                    new RoomCommand { Op = "quickList", Guest = GuestFor(url) };
                directoryWire = new RoomSocket(url, Pack(request));
                return;
            }

            string text = directoryWire.Read();
            if (!string.IsNullOrEmpty(text))
            {
                try
                {
                    var packet = JsonUtility.FromJson<RoomMessage>(text);
                    if (TryParallelSite(packet))
                    {
                        ResetDirectory(true);
                        nextList = 0;
                        return;
                    }
                    if (packet == null || packet.Protocol != RoomProtocol.Version ||
                        packet.Type != (friends ? "rooms" : "quickTables"))
                        DirectoryResult(null, "房间服务版本不匹配");
                    else if (friends) DirectoryResult(packet.Rooms, "暂无好友房，可返回输入房号");
                    else
                    {
                        StopDirectory();
                        nextList = Now + 1.6;
                        ReceiveTables(packet, text);
                    }
                }
                catch (Exception) { DirectoryResult(null, "无法读取房间列表"); }
            }
            else if (directoryWire.Closed || Now > listDeadline)
                DirectoryResult(null, "连接失败，请检查服务器地址");
        }

        void DirectoryResult(RoomListing[] rooms, string status)
        {
            StopDirectory();
            nextList = Now + 4;
            if (!LookingUpFriends)
            {
                directoryStatus = status;
                openingDesk = null;
                ResetQuickList();
                return;
            }
            rooms = rooms ?? Array.Empty<RoomListing>();
            // Only update the hint and submit button while someone is typing.
            // Recreating the form on every poll would steal focus and clear IME input.
            bool same = friendListStatus == status && rooms.Length == listings.Length;
            for (int i = 0; same && i < rooms.Length; i++)
            {
                var a = rooms[i]; var b = listings[i];
                same = a.Code == b.Code && a.HostName == b.HostName && a.Capacity == b.Capacity &&
                    a.Count == b.Count && a.Playing == b.Playing;
            }
            if (same) return;
            listings = rooms;
            friendListStatus = status;
            if (modal == Window.RoomPin) RefreshFriendForm();
            else PaintDirectory();
        }

        void FriendListPanel()
        {
            Dialog(compact ? 525 : 506, compact ? 350 : 460, "选择好友房", CancelFriend, 32);
            Icon(panel, "log", Pad, (TitleH - 24) / 2, 24, Gold);
            float width = pw - 2 * Pad, footer = compact ? 59 : 79;
            float header = compact ? 46 : 55;
            Left(panel, "当前服务器的好友房", Pad, TitleH, width - 76, header, Font - 1, White, true);
            Tap(panel, "room-refresh", "刷新", pw - Pad - 74, TitleH + 1, 74, header - 3, Font - 1, () => {
                StopDirectory();
                friendListStatus = "正在刷新好友房…";
                PaintDirectory();
            }, "bare").style.color = Mint;
            directoryWidth = width;
            directoryHeight = ph - TitleH - header - footer;
            directoryRoot = Box(panel, Pad, TitleH + header, width, directoryHeight, Clear);
            directoryRoot.name = "room-directory";
            PaintDirectory();
            Tap(panel, "room-manual", "返回输入房号", Pad, ph - footer + 4, width, compact ? 44 : 53, Font, BackToFriendJoin);
        }

        void PaintDirectory()
        {
            if (directoryRoot?.panel == null || modal != Window.FriendList) return;
            var previous = directoryRoot.Q<ScrollView>("room-scroll")?.scrollOffset ?? Vector2.zero;
            directoryRoot.Clear();
            float w = directoryWidth, h = directoryHeight, fs = portrait || compact ? 15 : 18;
            if (listings.Length == 0)
            {
                var info = Text(directoryRoot, friendListStatus ?? "正在查询好友房…", 0, 0, w, h, fs, Muted);
                info.style.whiteSpace = WhiteSpace.Normal;
                return;
            }
            var scroll = Scroll(0, h, w, out var list, directoryRoot);
            scroll.name = "room-scroll";
            float pitch = compact ? 59 : portrait ? 67 : 76;
            float rowW = w - (pitch * listings.Length > h ? 17 : 2);
            list.style.width = rowW;
            list.style.height = listings.Length * pitch;
            for (int i = 0; i < listings.Length; i++)
            {
                var item = listings[i];
                bool full = item.Count >= item.Capacity;
                string code = item.Code;
                var row = Tap(list, "select-" + code, "", 0, i * pitch, rowW, pitch - 6,
                    fs, () => ChooseRoom(code));
                float mid = (pitch - 8) / 2, action = portrait ? 51 : 70;
                Left(row, code, 12, 0, rowW * .48f, mid + 2, fs + 2, White, true);
                var host = Left(row, "房主  " + item.HostName, 12, mid, rowW * .52f, mid, fs - 2, Muted);
                FitNickname(host, host.text, rowW * .52f, fs - 2, true);
                Right(row, item.Count + " / " + item.Capacity + " 人", rowW * .5f, 0,
                    rowW * .5f - action - 16, mid + 2, fs, White);
                Right(row, item.Playing ? "对局中" : "等待中", rowW * .5f, mid, rowW * .5f - action - 16,
                    mid, fs - 2, item.Playing ? Gold : Mint);
                Right(row, full ? "已满" : "选择", rowW - action - 10, 0, action, 2 * mid,
                    fs, full ? Muted : Gold, true);
                row.SetEnabled(!full);
            }
            if (previous.y > 0) RestoreListOffset(scroll, () => scroll.scrollOffset = previous);
        }

        // The first panel update can run scheduled callbacks before the list
        // has a height. At that point Unity would clamp every offset to zero.
        static void RestoreListOffset(ScrollView scroll, Action restore)
        {
            void Measured(GeometryChangedEvent change)
            {
                if (change.newRect.height <= 0) return;
                scroll.contentContainer.UnregisterCallback<GeometryChangedEvent>(Measured);
                scroll.schedule.Execute(restore);
            }
            scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(Measured);
        }
    }
}
