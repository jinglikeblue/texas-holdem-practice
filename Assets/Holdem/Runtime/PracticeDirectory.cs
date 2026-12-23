using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Directory queries are read-only. A single short connection is closed before
    // applying to a room, so the WebGL bridge never owns two sockets at once.
    public sealed partial class PracticeGame
    {
        RoomSocket directoryWire;
        RoomListing[] listings = Array.Empty<RoomListing>();
        string directoryStatus;
        double nextList, listDeadline;
        bool manualCode;
        bool? selectedPlaying;
        VisualElement directoryRoot;
        float directoryWidth, directoryHeight;
        bool BrowsingRooms => InRoomBrowser && !creating &&
            (modal == Window.None || (quickMode && modal == Window.QuickBuy));

        void ResetDirectory()
        {
            directoryWire?.Close(false);
            directoryWire = null;
            listings = Array.Empty<RoomListing>();
            directoryStatus = "正在查询房间…";
            nextList = Now + .38;
            ResetQuickList();
            PaintDirectory();
        }

        void RoomTab(bool create, bool quick = false)
        {
            quickMode = quick;
            openingDesk = null;
            creating = create;
            vacanciesOnly = false;
            stakeFilter = buyFilter = 0;
            joinPin = "";
            manualCode = false;
            failure = null;
            ResetDirectory();
            nextList = 0;
            dirty = true;
        }

        void PumpDirectory()
        {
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
                listDeadline = Now + 6;
                var request = quickMode ? new RoomCommand { Op = "quickList", Guest = GuestFor(url) } :
                    new RoomCommand { Op = "list" };
                directoryWire = new RoomSocket(url, Pack(request));
                return;
            }

            string text = directoryWire.Read();
            if (!string.IsNullOrEmpty(text))
            {
                try
                {
                    var packet = JsonUtility.FromJson<RoomMessage>(text);
                    if (TryParallelSite(packet)) { ResetDirectory(); nextList = Now; return; }
                    if (quickMode && packet?.Protocol == RoomProtocol.Version && packet.Type == "quickTables")
                    {
                        directoryWire.Close(false);
                        directoryWire = null;
                        nextList = Now + 1.6;
                        ReceiveTables(packet,text);
                    }
                    else if (packet == null || packet.Protocol != RoomProtocol.Version || packet.Type != "rooms")
                        DirectoryResult(null, "房间服务版本不匹配");
                    else DirectoryResult(packet.Rooms, "暂无房间，可创建新房间");
                }
                catch (Exception) { DirectoryResult(null, "无法读取房间列表"); }
            }
            else if (directoryWire.Closed || Now > listDeadline)
                DirectoryResult(null, "连接失败，请检查服务器地址");
        }

        void DirectoryResult(RoomListing[] rooms, string status)
        {
            directoryWire?.Close(false);
            directoryWire = null;
            nextList = Now + 4;
            if (quickMode)
            {
                directoryStatus = status;
                openingDesk = null;
                ResetQuickList();
                return;
            }
            rooms = rooms ?? Array.Empty<RoomListing>();
            // Avoid dropping scroll position or a pointer press for unchanged polling results.
            bool same = directoryStatus == status && rooms.Length == listings.Length;
            for (int i = 0; same && i < rooms.Length; i++)
            {
                var a = rooms[i]; var b = listings[i];
                same = a.Code == b.Code && a.HostName == b.HostName && a.Capacity == b.Capacity &&
                    a.Count == b.Count && a.Playing == b.Playing;
            }
            if (same) return;
            listings = rooms;
            directoryStatus = status;
            PaintDirectory();
        }

        void RoomDirectory(VisualElement form, float y, float width, float h)
        {
            directoryWidth = width;
            directoryHeight = h;
            directoryRoot = Box(form, 0, y, width, h, Clear);
            directoryRoot.name = "room-directory";
            PaintDirectory();
        }

        void PaintDirectory()
        {
            if (directoryRoot?.panel == null || !BrowsingRooms) return;
            var previous = directoryRoot.Q<ScrollView>("room-scroll")?.scrollOffset ?? Vector2.zero;
            directoryRoot.Clear();
            float w = directoryWidth, h = directoryHeight, fs = portrait || compact ? 15 : 18;
            float header = compact ? 45 : 57;
            Left(directoryRoot, "房间列表  " + listings.Length, 0, 0, w - 188, header, fs + 1, White, true);
            Tap(directoryRoot, "room-manual", "按房号加入", w - 183, 2, 112, header - 6,
                fs - 1, () => ChooseRoom(""), "bare");
            Tap(directoryRoot, "room-refresh", "刷新", w - 66, 2, 66, header - 6, fs - 1,
                () => { failure = null; ResetDirectory(); nextList = 0; });
            float top = header + 1;
            if (!string.IsNullOrEmpty(failure))
            {
                Left(directoryRoot, failure, 1, top, w, 26, fs - 2, Loss);
                top += 28;
            }
            if (listings.Length == 0)
            {
                Text(directoryRoot, directoryStatus ?? "正在查询房间…", 0, top, w, Mathf.Max(32, h - top),
                    fs, Muted);
                return;
            }
            var scroll = At(directoryRoot, new ScrollView(ScrollViewMode.Vertical) { name = "room-scroll" }, 0, top, w, h - top);
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            scroll.verticalScrollerVisibility = ScrollerVisibility.Auto;
            scroll.touchScrollBehavior = ScrollView.TouchScrollBehavior.Clamped;
            scroll.verticalScroller.AddToClassList("practice-scroll");
            scroll.verticalScroller.lowButton.style.display = scroll.verticalScroller.highButton.style.display = DisplayStyle.None;
            float pitch = compact ? 53 : portrait ? 67 : 74;
            float rowW = w - 18;
            scroll.contentContainer.style.width = rowW;
            scroll.contentContainer.style.height = listings.Length * pitch;
            for (int i = 0; i < listings.Length; i++)
            {
                var item = listings[i];
                bool full = item.Count >= item.Capacity;
                string code = item.Code;
                var row = Tap(scroll.contentContainer, "select-" + code, "", 0, i * pitch, rowW, pitch - 5,
                    fs, () => ChooseRoom(code));
                float mid = (pitch - 7) / 2;
                Left(row, code, 13, 0, rowW * .48f, mid + 3, fs + 2, White, true);
                var host = Left(row, "房主  " + item.HostName, 13, mid, rowW * .53f, mid - 1, fs - 2, Muted);
                FitNickname(host, host.text, rowW * .53f, fs - 2, true);
                Right(row, item.Count + " / " + item.Capacity + " 人", rowW * .47f, 0, rowW * .53f - 83,
                    mid + 3, fs, White);
                Right(row, item.Playing ? "对局中" : "等待中", rowW * .47f, mid, rowW * .53f - 83,
                    mid - 1, fs - 2, item.Playing ? Gold : Mint);
                Right(row, full ? "已满" : "加入", rowW - 77, 0, 61, 2 * mid, fs, full ? Muted : Gold, true);
                row.SetEnabled(!full);
            }
            if (previous.y > 0) scroll.schedule.Execute(() => scroll.scrollOffset = previous);
        }

        void ChooseRoom(string code)
        {
            directoryWire?.Close(false);
            directoryWire = null;
            manualCode = string.IsNullOrEmpty(code);
            selectedPlaying = Array.Find(listings, item => item.Code == code)?.Playing;
            joinPin = "";
            roomCode = code;
            creating = false;
            failure = null;
            Open(Window.RoomPin);
        }

        void CancelPin()
        {
            joinPin = "";
            failure = null;
            nextList = 0;
            Close();
        }

        void JoinPinPanel()
        {
            Dialog(508, compact ? 292 : 365, "加入房间", CancelPin);
            float width = pw - Pad * 2, step = compact ? 54 : 65;
            var fields = Box(panel, Pad, TitleH + 9, width, 2 * step, Clear);
            fields.name = "pin-fields";
            if (manualCode) RoomField(fields, "code", "房间号", roomCode, 6, 0, width, step, Font);
            else ShareLine(fields, "room-code", "房间号 " + roomCode, roomCode, 0, 0, width, step - 6, Gold);
            RoomField(fields, "pin", "口令", joinPin, 4, step, width, step, Font);
            float bottom = ph - (compact ? 62 : 80);
            string hint = selectedPlaying == false ? "输入 4 位口令，入座后等待房主发牌" :
                selectedPlaying == true ? "对局中，输入 4 位口令后等待房主同意" : "请输入 4 位口令，已开局时需房主同意";
            var tip = Left(panel, failure ?? hint, Pad, TitleH + 9 + 2 * step,
                width, bottom - TitleH - 9 - 2 * step, compact ? 14 : 15, failure == null ? Muted : Loss);
            if (failure != null) tip.name = "room-error";
            tip.style.whiteSpace = WhiteSpace.Normal;
            Tap(panel, "room-connect", selectedPlaying == true ? "申请加入" : "加入房间", Pad, bottom,
                width, compact ? 47 : 56, Font + 1, ConnectRoom, "primary");
            UpdateJoinButtons();
        }

        void UpdateJoinButtons()
        {
            bool valid = RoomProtocol.ValidPin(joinPin);
            root.Q<Button>("copy-pin")?.SetEnabled(valid);
            root.Q<Button>("room-connect")?.SetEnabled(valid && RoomProtocol.Digits(roomCode, 6, 6));
        }
    }
}
