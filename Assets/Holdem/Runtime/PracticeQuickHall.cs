using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Holdem
{
    // Persistent tables have a separate public directory. They use the existing
    // short-lived directory socket, never a second in-game connection.
    public sealed partial class PracticeGame
    {
        bool vacanciesOnly;
        string pickedTable, lastDirectory, quickBlock;
        int stakeFilter, buyFilter, draftStake;
        string filterAmount = "";
        QuickTable[] quickTables = Array.Empty<QuickTable>();
        VisualElement hall;
        float hallWidth, hallHeight, quickScroll;
        ScrollView restoringQuickScroll;
        bool QuickRoom => room?.IsQuick == true;

        // WebGL PlayerPrefs are shared across tabs. Only the desktop client
        // should reuse that installation's guest when entering a quick table.
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern string HoldemQuickGuest(string url);
        [DllImport("__Internal")] static extern void HoldemStoreQuickGuest(string url, string guest);
        string GuestFor(string url) => HoldemQuickGuest(url) ?? "";
        void StoreGuest(string url, string guest) => HoldemStoreQuickGuest(url, guest);
#else
        string GuestKey(string url) => "holdem.quick.guest." + url;
        string GuestFor(string url) => PlayerPrefs.GetString(GuestKey(url), "");
        void StoreGuest(string url, string guest)
        {
            PlayerPrefs.SetString(GuestKey(url), guest);
            PlayerPrefs.Save();
        }
#endif

        // A modal rebuilds the entire canvas. Capture the old value before
        // removing it, never a fresh scroll view awaiting its first layout.
        void RememberQuickScroll()
        {
            var scroll = hall?.Q<ScrollView>("quick-scroll");
            if (scroll != null && scroll != restoringQuickScroll)
                quickScroll = Mathf.Max(0, scroll.scrollOffset.y);
            restoringQuickScroll = null;
        }

        void ResetQuickList(bool resetSelection = false)
        {
            if (resetSelection)
            {
                // Invalidate a scheduled restore as well as the saved offset.
                // The old view can remain attached while the address is edited.
                pickedTable = null;
                quickScroll = 0;
                restoringQuickScroll = null;
                var scroll = hall?.Q<ScrollView>("quick-scroll");
                if (scroll != null) scroll.scrollOffset = Vector2.zero;
            }
            lastDirectory = "";
            quickBlock = null;
            quickTables = Array.Empty<QuickTable>();
            PaintQuickList();
        }

        void ReceiveTables(RoomMessage packet, string raw)
        {
            // A changed address never inherits another service's bearer token.
            if (!RoomProtocol.ParseAddress(serverAddress, out string url, out _)) return;
            if (packet.Tables == null || Array.Exists(packet.Tables,t => t == null ||
                t.Capacity < 2 || t.Capacity > RoomProtocol.MaxSeats || !t.ValidRange ||
                !RoomProtocol.Digits(t.Code,6,6) || !QuickTable.ValidTitle(t.Name) ||
                t.Seats == null || t.Seats.Length != t.Capacity || t.Count < 0 || t.Count > t.Capacity))
                throw new FormatException();
            if (packet.Guest != null && packet.Guest.Length == 96)
                StoreGuest(url, packet.Guest);
            if (lastDirectory == raw) return;
            lastDirectory = raw;
            quickBlock = packet.EntryBlock;
            quickTables = packet.Tables ?? Array.Empty<QuickTable>();
            directoryStatus = "暂无开放的牌桌";
            if (!string.IsNullOrEmpty(openingDesk))
            {
                var desk = Array.Find(quickTables, t => t.Code == openingDesk);
                openingDesk = null;
                if (!string.IsNullOrEmpty(quickBlock)) { Notify(quickBlock); return; }
                if (desk != null) { ConnectQuick(desk, false); return; }
                Notify("邀请的牌桌已关闭或不存在，请重新选桌");
            }
            if (modal == Window.QuickBuy && room == null)
                CheckBuyTable(Array.Find(quickTables, t => t.Code == buyTable.Code));
            PaintQuickList();
        }

        void QuickBrowser(float top)
        {
            float w = Mathf.Min(W - 2 * Margin, portrait ? 640 : 1480);
            float pad = compact ? 7 : portrait ? 10 : 14;
            float h = H - top - 2 * pad;
            var body = Box(canvas, (W - w) / 2, top + pad, w, h, Clear);
            float buttonH = compact || portrait ? 44 : 53;
            float groupH = portrait ? 62 : compact ? 56 : 80;
            float groupW = portrait ? w : compact ? Mathf.Clamp(w * .5f, 344, 430) : w * .47f;
            float groupY = portrait ? buttonH + pad : 0;
            float addressW = portrait ? w : w - groupW - (compact ? 12 : 25);
            DrawHallAddress(body, addressW, portrait ? 0 : (groupH - buttonH) / 2, buttonH);
            DrawFriendEntries(body, w - groupW, groupY, groupW, groupH, buttonH);

            float split = groupY + groupH + pad;
            Box(canvas, 0, top + pad + split, W, 1, Line);
            hallWidth = w;
            hallHeight = h - split - pad - 1;
            hall = Box(body, 0, split + pad + 1, w, hallHeight, Clear);
            hall.name = "quick-directory";
            PaintQuickList();
        }

        void DrawHallAddress(VisualElement body, float w, float y, float h)
        {
            bool small = portrait || compact;
            float labelW = small ? 51 : 92, copyW = small ? 54 : 92;
            float inputW = w - labelW - copyW - (small ? 7 : 11);
            if (!small) LobbyIcon(body, "server", 0, y + (h - 21) / 2, 21, Muted);
            Left(body, "服务器", small ? 0 : 30, y, labelW - (small ? 0 : 30), h,
                small ? 14 : 18, Muted);
            var field = Box(body, labelW, y, inputW, h, Clear);
            if (modal == Window.None && !ExitOverlay)
                RoomField(field, "address", "服务器", serverAddress, RoomProtocol.MaxAddressLength,
                    0, inputW, h + 6, small ? 17 : 19);
            else
            {
                // A text-only replica leaves the real WebGL input layer to the dialog.
                field.style.backgroundColor = Hex(0x1B4038);
                Round(field, 9);
                Border(field, Line);
                FitNickname(Left(field, serverAddress, 12, 0, inputW - 24, h, small ? 15 : 17, White),
                    serverAddress, inputW - 24, small ? 15 : 17, false);
            }
            var copy = Tap(body, "copy-address", "复制", w - copyW, y, copyW, h,
                small ? 14 : 17, () => CopyRoomValue(serverAddress));
            if (!small)
            {
                copy.style.paddingLeft = 26;
                LobbyIcon(copy, "copy", 14, (h - 20) / 2, 18, White);
            }
        }

        // The two friend actions share neither the selected table nor its
        // availability. Keep this band outside the live directory subtree.
        void DrawFriendEntries(VisualElement body, float x, float y, float w, float h, float buttonH)
        {
            bool small = portrait || compact;
            var band = Box(body, x, y, w, h, Hex(0x273A30), small ? 10 : 13);
            band.name = "friend-room-group";
            Border(band, Hex(0x82724B));
            float inset = small ? 9 : 15, badge = small ? 22 : 31;
            float labelX = inset + badge + (small ? 6 : 12);
            LobbyIcon(band, "lock", inset, (h - badge) / 2 - 1, badge, Gold);
            Left(band, "好友房", labelX, small ? -1 : h / 2 - 29, small ? 55 : 131,
                small ? h : 32, small ? 16 : 21, Gold, true);
            if (!small) Left(band, "凭口令或邀请进入", labelX, h / 2 + 1, 135, 23, 14, Hex(0xCFCCB0));
            float left = labelX + (small ? 60 : 143), gap = small ? 8 : 12;
            float bw = (w - left - gap - inset) / 2;
            void Entry(string id, string title, float bx, string symbol, Action open)
            {
                float fs = small ? 15 : 18, icon = small ? 18 : 22;
                float shift = icon + (small ? 6 : 10);
                var button = Tap(band, id, title, bx, (h - buttonH) / 2 - 1, bw, buttonH, fs, open, "learn");
                button.style.paddingLeft = shift;
                button.style.color = Hex(0xFFF4D7);
                Border(button, Hex(0x958354));
                LobbyIcon(button, symbol, (bw - fs * 4 - shift) / 2 - 1, (buttonH - icon) / 2 - 1, icon, Gold);
            }
            Entry("room-create-tab", "创建房间", left, "bet", OpenFriendCreate);
            Entry("room-join-tab", "加入房间", left + bw + gap, "enter", OpenFriendJoin);
        }

        float HallTools(float w, int count)
        {
            bool small = portrait || compact;
            float h = small ? 44 : 50, toolsY = portrait ? 32 : 0;
            float sw = small ? 162 : 198;
            float fw = portrait ? 149 : compact ? 123 : 155;
            float switchX = portrait ? 0 : w - fw - sw - (compact ? 8 : 20);
            float titleH = portrait ? 27 : h, titleW = small ? 82 : 107;
            float tagW = small ? 56 : 70, tagH = small ? 23 : 27;
            Left(hall, "入座即玩", 1, 0, titleW, titleH, small ? 18 : 23, White, true).name = "quick-tab";
            var tag = Text(hall, "免口令", titleW, (titleH - tagH) / 2, tagW, tagH,
                small ? 12 : 14, Hex(0xA2EBC4), TextAnchor.MiddleCenter, true);
            tag.style.backgroundColor = Hex(0x19483E);
            Round(tag, 6);
            Border(tag, Hex(0x336E5F));
            float countX = titleW + tagW + 9;
            float countW = (portrait ? w : switchX) - countX - 4;
            if (countW >= 64)
                Text(hall, count + " 张牌桌", countX, 0, countW, titleH, small ? 13 : 16, Muted,
                    portrait ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft).name = "quick-count";
            SwitchRow(hall, "quick-only-free", "只看有空位", vacanciesOnly, switchX, toolsY, sw, h,
                small ? 14 : 17, () => { vacanciesOnly = !vacanciesOnly; PaintQuickList(); });
            string stake = buyFilter > 0 ? "带入 " + buyFilter.ToString("N0") :
                stakeFilter == 0 ? "盲注与带入" : stakeFilter + " / " + stakeFilter * 2;
            bool icon = stake.Length <= 7;
            float fs = Mathf.Min(small ? 14 : 17, (fw - (icon ? 32 : 12)) / Mathf.Max(5, stake.Length * .65f));
            var button = Tap(hall, "quick-blinds", stake, w - fw, toolsY, fw, h, fs, () =>
            {
                draftStake = stakeFilter;
                filterAmount = buyFilter == 0 ? "" : buyFilter.ToString();
                Open(Window.QuickFilter);
            });
            if (icon)
            {
                button.style.paddingLeft = 23;
                LobbyIcon(button, "filter", (fw - 23 - 5 * fs) / 2 - 1, (h - 19) / 2 - 1, 19, White);
            }
            return toolsY + h + (small ? 7 : 12);
        }

        void PaintQuickList()
        {
            if (hall?.panel == null || !InRoomBrowser) return;
            RememberQuickScroll();
            hall.Clear();
            float w = hallWidth, h = hallHeight, gap = compact ? 12 : 20;
            float side = portrait ? w : Mathf.Min(compact ? 249 : 418, w * (compact ? .30f : .318f));
            float listing = portrait ? w : w - side - gap;
            var items = Array.FindAll(quickTables, t => (!vacanciesOnly || !t.Full) &&
                (stakeFilter == 0 || stakeFilter == t.SmallBlind) && (buyFilter == 0 || t.Accepts(buyFilter)));
            var selected = Array.Find(items, t => t.Code == pickedTable);
            if (selected == null && items.Length > 0) selected = items[0];
            if (selected != null) pickedTable = selected.Code;
            float header = HallTools(listing, items.Length);
            float detailH = portrait ? (selected?.SupportsAwayTimer == true ? 191 : 168) : h;
            float listH = h - header - (portrait ? detailH + 9 : 0);
            if (items.Length == 0)
            {
                bool filtered = quickTables.Length > 0;
                string issue = modal == Window.None ? failure : null;
                string message = filtered ? "没有符合条件的牌桌" : issue ?? directoryStatus;
                bool empty = !filtered && issue == null && directoryStatus == "暂无开放的牌桌";
                float mid = header + listH / 2;
                var text = Text(hall, message, 0, mid - (filtered || empty ? 45 : 25),
                    listing, 50, Font, issue == null ? White : Loss);
                text.style.whiteSpace = WhiteSpace.Normal;
                text.name = "quick-empty-list";
                if (filtered)
                    Tap(hall, "quick-clear", "清除筛选", (listing - 144) / 2, mid + 5, 144, 44, Font - 1,
                        () => { stakeFilter = buyFilter = 0; vacanciesOnly = false; PaintQuickList(); });
                else if (empty)
                    Text(hall, "可先创建或加入好友房", 0, mid + 5, listing, 34, Font - 2, Muted);
            }
            else
            {
                var scroll = Scroll(header, listH, listing, out var list, hall);
                scroll.name = "quick-scroll";
                int columns = Mathf.Clamp(Mathf.FloorToInt((listing - 18) / (portrait ? 155 : compact ? 184 : 236)), 1, 3);
                float cardGap = portrait || compact ? 9 : 15;
                float cw = (listing - 18 - cardGap * (columns - 1)) / columns;
                float ch = portrait ? 155 : compact ? Mathf.Clamp(listH, 144, 169) : Mathf.Clamp((listH-cardGap)/2, 190, 230);
                int rows = (items.Length + columns - 1) / columns;
                list.style.height = rows * (ch + cardGap) - cardGap;
                for (int i = 0; i < items.Length; i++)
                {
                    var t = items[i];
                    var b = Tap(list, "quick-room-" + t.Code, "", (i % columns) * (cw + cardGap),
                        (i / columns) * (ch + cardGap), cw, ch, 1, () => { pickedTable = t.Code; PaintQuickList(); });
                    b.style.backgroundColor = t == selected ? Hex(0x235145) : Hex(0x143B33);
                    Border(b, t == selected ? Gold : Line, t == selected ? 2 : 1);
                    float fs = compact || portrait ? 15 : 18;
                    float ix = compact || portrait ? 8 : 13;
                    float badge = compact || portrait ? 14 : 17;
                    float watchers = t.Watchers >= 100 ? 63 : t.Watchers >= 10 ? 55 : 48;
                    if (!compact && !portrait) watchers += 10;
                    float titleWidth = cw - 2 * ix - watchers - 5;
                    FitNickname(Left(b, t.Name, ix, 2, titleWidth, 32, fs, White, true), t.Name, titleWidth, fs, true);
                    LobbyIcon(b, "eye", cw - ix - watchers - 2, 18 - badge / 2, badge, Muted);
                    Right(b, "观 " + t.Watchers, cw - ix - watchers + badge - 2, 2,
                        watchers - badge - 2, 32, fs - 3, Muted);
                    float felt = Mathf.Min((cw - 2 * ix) * .82f, (ch - 75) * 1.32f);
                    MiniDesk(b, t, cw / 2, ch * .50f, felt, felt * .55f);
                    Left(b, t.Count + " / " + t.Capacity + " 人", ix, ch - 35, cw * .5f, 30, fs - 1, White);
                    Right(b, t.Full ? "已满座" : "空 " + (t.Capacity - t.Count) + " 席", cw * .5f, ch - 35,
                        cw * .5f - ix - 3, 30, fs - 1, t.Full ? Muted : Mint, true);
                }
                if (quickScroll > 0)
                {
                    restoringQuickScroll = scroll;
                    RestoreListOffset(scroll, () =>
                    {
                        if (scroll != restoringQuickScroll) return;
                        scroll.scrollOffset = new Vector2(0, quickScroll);
                        restoringQuickScroll = null;
                    });
                }
            }
            var details = Box(hall, portrait ? 0 : w - side, h - detailH, side, detailH, Panel, 13);
            details.name = "quick-details";
            Border(details, Line);
            if (selected != null) QuickDetails(details, selected, side, detailH);
            else Text(details, "暂无可选牌桌", 0, 0, side, detailH, Font, Muted);

            // Live table changes can rebuild the directory while the buy-in
            // dialog is open, outside Draw's normal keyboard focus pass.
            if (modal != Window.None || ExitOverlay)
                hall.Query<VisualElement>().ForEach(control => { control.focusable = false; });
        }

        void QuickFilter()
        {
            var keys = new List<int> { 0 };
            foreach (var t in quickTables) if (!keys.Contains(t.SmallBlind)) keys.Add(t.SmallBlind);
            keys.Sort();
            int columns = keys[keys.Count - 1] >= 10000 ? 2 : 3;
            int rows = (keys.Count + columns - 1) / columns;
            Dialog(506, TitleH + 203 + rows * 52, "筛选盲注与带入", Close);
            float width = pw - 2 * Pad, amountY = ph - 166;
            Left(panel, "盲注", Pad, TitleH + 2, width, 33, Font - 2, White, true);
            Scroll(TitleH + 36, amountY - TitleH - 37, width, out var list);
            list.style.height = rows * 52 - 6;
            float slot = (width - 18 - 8 * (columns - 1)) / columns;
            for (int i = 0; i < keys.Count; i++)
            {
                int sb = keys[i];
                string label = sb == 0 ? "全部盲注" : sb.ToString("N0") + " / " + (sb * 2).ToString("N0");
                Tap(list, "quick-filter-" + sb, label, (i % columns) * (slot + 8), (i / columns) * 52, slot,
                    46, Mathf.Min(Font - 1, (slot - 8) / Mathf.Max(4, label.Length * .62f)), () =>
                {
                    list.Q<Button>("quick-filter-" + draftStake)?.RemoveFromClassList("selected");
                    draftStake = sb;
                    list.Q<Button>("quick-filter-" + sb)?.AddToClassList("selected");
                }, sb == draftStake ? "selected" : "");
            }

            // Keep changes separate from the lobby until the player confirms.
            Left(panel, "带入筹码（选填）", Pad, amountY, width, 26, Font - 2, White, true);
            var field = Box(panel, Pad, amountY + 26, width, 44, Clear);
            RoomField(field, "buy", "仅显示可带入此金额的桌", filterAmount, 10, 0, width, 50, Font - 1);
            var warning = Left(panel, "", Pad, amountY + 70, width, 26, Font - 3, Loss);
            warning.name = "buy-filter-help";
            float half = (width - 10) / 2;
            Tap(panel, "filter-reset", "重置", Pad, ph - 65, half, 48, Font, () =>
            {
                list.Q<Button>("quick-filter-" + draftStake)?.RemoveFromClassList("selected");
                draftStake = 0;
                list.Q<Button>("quick-filter-0")?.AddToClassList("selected");
                filterAmount = "";
                SetFormValue("buy", "");
                warning.text = "";
            });
            Tap(panel, "quick-filter-apply", "应用筛选", Pad + half + 10, ph - 65, half, 48, Font, () =>
            {
                int value = 0;
                if (!string.IsNullOrEmpty(filterAmount) && (!QuickTable.Positive(filterAmount, out value) || value > QuickTable.MaxBuyIn))
                {
                    warning.text = "请输入有效的正整数筹码";
                    return;
                }
                stakeFilter = draftStake;
                buyFilter = value;
                Close();
            }, "primary");
        }

        // A vacant position remains visible as a plus sign. The directory and
        // the idle table share the same clockwise arrangement and avatar indices.
        static readonly Vector2[][] DeskPositions = {
            null, null,
            new[]{new Vector2(0,.5f),new Vector2(1,.5f)},
            new[]{new Vector2(0,.5f),new Vector2(1,.5f),new Vector2(.5f,1)},
            new[]{new Vector2(.24f,0),new Vector2(.76f,0),new Vector2(.76f,1),new Vector2(.24f,1)},
            new[]{new Vector2(.25f,0),new Vector2(.75f,0),new Vector2(1,.5f),new Vector2(.5f,1),new Vector2(0,.5f)},
            new[]{new Vector2(.25f,0),new Vector2(.75f,0),new Vector2(1,.5f),new Vector2(.75f,1),new Vector2(.25f,1),new Vector2(0,.5f)},
            new[]{new Vector2(.2f,0),new Vector2(.5f,0),new Vector2(.8f,0),new Vector2(1,.53f),new Vector2(.7f,1),new Vector2(.3f,1),new Vector2(0,.53f)},
            new[]{new Vector2(.2f,0),new Vector2(.5f,0),new Vector2(.8f,0),new Vector2(1,.5f),new Vector2(.8f,1),new Vector2(.5f,1),new Vector2(.2f,1),new Vector2(0,.5f)},
            new[]{new Vector2(.17f,0),new Vector2(.39f,0),new Vector2(.61f,0),new Vector2(.83f,0),new Vector2(1,.5f),new Vector2(.78f,1),new Vector2(.5f,1),new Vector2(.22f,1),new Vector2(0,.5f)}
        };

        VisualElement QuickIcon(VisualElement parent, int face, float x, float y, float d)
        {
            bool free = face <= 0;
            int slot = Mathf.Clamp(face-1,0,8);
            var disc = Box(parent,x-d/2,y-d/2,d,d,free? Hex(0x123E34) : Hex(PortraitColors[slot]),d/2);
            disc.style.overflow = Overflow.Hidden;
            if (free)
            {
                Text(disc,"+",0,-d*.04f,d,d,d*.68f,Muted);
                disc.generateVisualContent += DrawVacancy;
            }
            else
            {
                disc.style.backgroundImage = new StyleBackground(SeatPortrait(slot));
                Border(disc,Mint,1.4f);
            }
            return disc;
        }

        static void DrawVacancy(MeshGenerationContext ctx)
        {
            var pen = ctx.painter2D;
            var box = ctx.visualElement.contentRect;
            pen.strokeColor = Muted;
            pen.lineWidth = 1.25f;
            pen.BeginPath();
            for(int i = 0; i<12; i++)
            {
                float a = i*Mathf.PI/6;
                pen.MoveTo(box.center+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*(box.width*.5f-1));
                a += .31f;
                pen.LineTo(box.center+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*(box.width*.5f-1));
            }
            pen.Stroke();
        }

        void MiniDesk(VisualElement parent, QuickTable t, float x, float y, float w, float h)
        {
            float left = x-w/2, top = y-h/2, d = Mathf.Min(w*(t.Capacity>=8?.19f:.21f),h*.38f);
            var felt = Box(parent,left,top,w,h,Hex(0x126049),h/2);
            Border(felt, Hex(0x43876B), 2);
            Border(Box(parent,left+5,top+5,w-10,h-10,Clear,h/2-5),Hex(0x337760));
            var points = DeskPositions[t.Capacity];
            for (int i = 0; i<t.Capacity; i++)
                QuickIcon(parent,t.Seats[i],left+w*points[i].x,top+h*points[i].y,d);
            string label = t.Blinds;
            bool wide = label.Length>9;
            Text(parent,wide ? t.SmallBlind.ToString("N0")+"\n"+t.BigBlind.ToString("N0") : label,
                left+w*.12f,top,w*.76f,h,Mathf.Min(wide?13:18,w*.76f/Mathf.Max(4,(wide?label.Length/2:label.Length)*.65f)),Gold,TextAnchor.MiddleCenter,true);
        }

        void QuickDetails(VisualElement box, QuickTable t, float w, float h)
        {
            bool small = portrait || compact;
            float pad = small ? 12 : 21, inside = w - 2 * pad;
            float titleH = small ? 33 : 58, codeW = small ? 74 : 95;
            float titleW = inside - codeW - 4;
            var name = Left(box, t.Name, pad, 0, titleW, titleH, small ? 17 : 23, White, true);
            FitNickname(name, t.Name, titleW, small ? 17 : 23, true);
            name.name = "quick-detail-name";
            Right(box, "#" + t.Code, pad + inside - codeW, 0, codeW, titleH, small ? 14 : 17, Muted);

            float bh = compact ? 44 : portrait ? 48 : 57;
            float bottom = compact ? 27 : portrait ? 30 : 46;
            float by = h - bh - bottom;
            float stateH = small ? 25 : 35;
            float stateY = by - stateH - (small ? 4 : 15);
            string viewers = "观战 " + t.Watchers + " 人";
            if (portrait)
            {
                // Very large custom limits get a second line rather than
                // competing with the viewer count or the two action buttons.
                string smallBlind = "盲注 " + t.Blinds;
                string range = (t.FixedBuy ? "带入 " : "带入范围 ") + t.Bounds;
                float infoHeight = stateY - titleH - (t.SupportsAwayTimer ? 23 : 0);
                if (t.SupportsAwayTimer)
                    Text(box, QuickTimeNote(t), pad, stateY - 23, inside, 23, 12, Mint).name = "quick-clock-rule";
                float namesWidth = (smallBlind.Length + range.Length + viewers.Length) * 9.5f + 42;
                bool wrap = namesWidth > inside;
                float row = wrap ? infoHeight / 2 : infoHeight;
                float end = inside - (viewers.Length * 9 + 27);
                float first = wrap ? end : (smallBlind.Length * 9 + 27);
                Left(box, smallBlind, pad, titleH, first, row, Mathf.Min(14, first / (smallBlind.Length * .68f + 1.5f)), White);
                Right(box, viewers, pad + end, titleH, inside - end, row, 14, White);
                float rangeW = wrap ? inside : end - first;
                Text(box, range, pad + (wrap ? 0 : first), titleH + (wrap ? row : 0), rangeW, row,
                    Mathf.Min(14, rangeW / (range.Length * .66f + 2)), Gold, wrap ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter, true);
            }
            else
            {
                float y = titleH + (compact ? 0 : 11);
                float clockHeight = t.SupportsAwayTimer ? (compact ? 36 : 49) : 0;
                float step = Mathf.Min(compact ? 31 : 46, (stateY - y - clockHeight) / 3);
                if (!compact) Box(box, pad, titleH, inside, 1, Line);
                string[] labels = { "盲注", "带入范围", "观战" };
                string[] values = { t.Blinds, t.Bounds, t.Watchers + " 人" };
                for (int i = 0; i < labels.Length; i++)
                {
                    float labelW = compact ? 60 : 96;
                    float valueW = inside - labelW;
                    // A nine-digit range may need both halves of the line.
                    bool longRange = compact && values[i].Length > 14;
                    string caption = longRange ? labels[i].Substring(0, 2) : labels[i];
                    if (longRange) { labelW = 30; valueW = inside - labelW; }
                    Left(box, caption, pad, y, labelW, step, compact ? 14 : 17, Muted);
                    Right(box, values[i], pad + labelW, y, valueW, step,
                        Mathf.Min(compact ? 15 : 20, valueW / (values[i].Length * .61f + 1)), i == 1 ? Gold : White, true);
                    y += step;
                }
                if (t.SupportsAwayTimer)
                {
                    var rule = Text(box, t.AwayLabel+"\n单次暂离超过 5 分钟转观战", pad, y, inside, clockHeight,
                        compact ? 12 : 15, Mint, TextAnchor.MiddleLeft);
                    rule.name = "quick-clock-rule";
                    y += clockHeight;
                }
                if (!compact)
                {
                    float dw = Mathf.Min(inside * .76f, (stateY - y - 16) / .77f);
                    if (dw > 80) MiniDesk(box, t, w / 2, (stateY + y) / 2, dw, dw * .55f);
                }
            }
            Box(box, pad, stateY + (stateH - 7) / 2, 7, 7, Mint, 4);
            Left(box, t.State, pad + 14, stateY, inside * .5f - 14, stateH, small ? 14 : 18, Mint, true);
            Right(box, "在座 " + t.Count + " / " + t.Capacity, pad + inside * .5f,
                stateY, inside * .5f, stateH, small ? 14 : 16, White);
            float bx = (inside - 8) * .46f;
            bool allowed = string.IsNullOrEmpty(quickBlock);
            Tap(box,"quick-watch","观战", pad, by, bx, bh, Font, () => ConnectQuick(t, false)).SetEnabled(allowed);
            Tap(box,"quick-seat", t.Full ? "已满座" : "入座", pad + bx + 8, by, inside - bx - 8, bh, Font,
                () => OpenBuy(t), "primary").SetEnabled(allowed && !t.Full);
            string hint = !allowed ? quickBlock : t.Full ? "已满座，可先观战" :
                t.Playing ? "无需审批，入座后从下一手开始" : "两名玩家入座后自动发牌";
            Text(box, hint, pad, h - bottom - 2, inside, bottom,
                Mathf.Min(compact ? 12 : portrait ? 13 : 15, inside / hint.Length), Muted).name = "quick-detail-hint";
        }

        void ConnectQuick(QuickTable t, bool sit)
        {
            if (connecting || wire != null) return;
            SyncDeviceName();
            if (!Options.HasNickname) { AskName(); return; }
            if (!RoomProtocol.ParseAddress(serverAddress,out endpoint,out _) ||
                (Application.absoluteURL.StartsWith("https:",StringComparison.OrdinalIgnoreCase) && endpoint.StartsWith("ws:")))
                { Notify("请检查服务器地址和协议"); return; }
            string guest = GuestFor(endpoint);
            if (guest.Length != 96) { Notify("请刷新牌桌后重试"); ResetDirectory(); return; }
            directoryWire?.Close(false);
            directoryWire = null;
            roomCode = t.Code;
            failure = null;
            connecting = true;
            deadline = Now+10;
            modal = Window.None;
            OpenWire(new RoomCommand { Op = sit?"quickSit":"quickWatch", Code = t.Code,
                Nick = Options.LastNickname, Guest = guest, Id = Guid.NewGuid().ToString("N"),
                BuyIn = sit?buyAmount:0, SmallBlind = t.SmallBlind, TableRevision = t.Revision });
            dirty = true;
        }
    }
}
