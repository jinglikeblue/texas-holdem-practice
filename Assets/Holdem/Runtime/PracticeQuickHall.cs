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
        bool quickMode, vacanciesOnly;
        string pickedTable, lastDirectory, quickBlock;
        int stakeFilter, buyFilter;
        string filterAmount = "";
        QuickTable[] quickTables = Array.Empty<QuickTable>();
        VisualElement hall;
        float hallWidth, hallHeight;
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

        void RoomTabs(VisualElement parent, float width, float height)
        {
            float gap = compact ? 4 : 7, bw = (width - gap * 2) / 3;
            float fs = Mathf.Min(portrait || compact ? 16 : 19, (bw - 10) / 4);
            Tap(parent, "room-create-tab", "创建房间", 0, 0, bw, height, fs,
                () => RoomTab(true), creating && !quickMode ? "selected" : "bare");
            Tap(parent, "room-join-tab", "加入房间", bw + gap, 0, bw, height, fs,
                () => RoomTab(false), !creating && !quickMode ? "selected" : "bare");
            Tap(parent, "quick-tab", "入座即玩", 2 * (bw + gap), 0, bw, height, fs,
                () => RoomTab(false, true), quickMode ? "selected" : "learn");
        }

        void ResetQuickList()
        {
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
            float h = H - top - (compact ? 12 : 26), pad = compact ? 5 : 12;
            var body = Box(canvas, (W-w)/2, top + pad, w, h, Clear);
            float tabW = portrait ? w : w * .47f, tabH = compact ? 42 : portrait ? 48 : 53;
            RoomTabs(body, tabW, tabH);
            float y = tabH + pad;
            if (modal == Window.None)
            {
                var address = Box(body, portrait ? 0 : tabW + pad, portrait ? y : 0,
                    portrait ? w : w-tabW-pad, tabH, Clear);
                RoomField(address, "address", "服务器", serverAddress, RoomProtocol.MaxAddressLength, 0,
                    portrait ? w : w-tabW-pad, tabH+6, Font-1);
            }
            if (portrait) y += tabH + pad;
            hall = Box(body, 0, y, hallWidth = w, hallHeight = h-y, Clear);
            hall.name = "quick-directory";
            PaintQuickList();
        }

        void PaintQuickList()
        {
            if (!quickMode || hall?.panel == null) return;
            float offset = hall.Q<ScrollView>("quick-scroll")?.scrollOffset.y ?? 0;
            hall.Clear();
            float w = hallWidth, h = hallHeight, gap = compact ? 8 : 15;
            float side = portrait ? w : Mathf.Min(compact ? 273 : 405, w * .335f);
            float listing = portrait ? w : w - side - gap;
            float tools = compact ? 41 : 48;
            var items = Array.FindAll(quickTables, t => (!vacanciesOnly || !t.Full) &&
                (stakeFilter == 0 || stakeFilter == t.SmallBlind) && (buyFilter == 0 || t.Accepts(buyFilter)));
            var selected = Array.Find(items, t => t.Code == pickedTable);
            if (selected == null && items.Length > 0) selected = items[0];
            if (selected != null) pickedTable = selected.Code;
            float sw = portrait ? 168 : compact ? 154 : 202;
            float filterW = Mathf.Min(portrait ? 164 : 177, listing - sw - 10);
            if (listing - sw - filterW >= 125)
                Left(hall, "房间列表  " + items.Length, 2, 0, listing-sw-filterW-8, tools, Font, White, true);
            SwitchRow(hall, "quick-only-free", "只看有空位", vacanciesOnly, listing-sw-filterW-10, 0, sw,
                tools, compact || portrait ? 14 : 17, () => { vacanciesOnly = !vacanciesOnly; PaintQuickList(); });
            string stake = buyFilter > 0 ? "带入 "+buyFilter.ToString("N0") :
                stakeFilter == 0 ? "盲注与带入" : stakeFilter + " / " + stakeFilter * 2;
            Tap(hall, "quick-blinds", stake, listing-filterW, 0, filterW, tools,
                Mathf.Min(Font-1, (filterW-20) / Mathf.Max(5,stake.Length * .72f)), () => {
                    filterAmount = buyFilter==0 ? "" : buyFilter.ToString();
                    Open(Window.QuickFilter);
                });
            float detailH = portrait ? 175 : h;
            float header = tools + (compact ? 5 : 11);
            float listH = h - header - (portrait ? detailH + 8 : 0);
            if (items.Length == 0)
            {
                bool filtered = quickTables.Length > 0;
                var message = Text(hall, filtered ? "没有符合条件的牌桌" : failure ?? directoryStatus,
                    0, header+listH*.38f-18, listing, 45, Font, failure == null ? White : Loss);
                message.style.whiteSpace = WhiteSpace.Normal;
                if (filtered)
                    Tap(hall, "quick-clear", "清除筛选", (listing-144)/2, header+listH*.38f+35, 144, 44, Font-1,
                        () => { stakeFilter = buyFilter = 0; vacanciesOnly = false; PaintQuickList(); });
                else if (directoryStatus == "暂无开放的牌桌" && failure == null)
                    Text(hall, "请等待服务器管理员创建房间", 0, header+listH*.38f+26, listing, 34, Font-2, Muted);
            }
            else
            {
                var scroll = Scroll(header, listH, listing, out var list, hall);
                scroll.name = "quick-scroll";
                int columns = Mathf.Clamp(Mathf.FloorToInt((listing - 18) / (portrait ? 155 : compact ? 184 : 236)),1,3);
                float cardGap = portrait || compact ? 8 : 14;
                float cw = (listing - 18 - cardGap*(columns-1))/columns, ch = portrait ? 155 : compact ? 166 : 203;
                int rows = (items.Length+columns-1)/columns;
                list.style.height = rows * (ch + cardGap) - cardGap;
                for (int i=0; i<items.Length; i++)
                {
                    var t = items[i];
                    var b = Tap(list, "quick-room-" + t.Code, "", (i%columns)*(cw+cardGap), (i/columns)*(ch+cardGap),
                        cw, ch, 1, () => { pickedTable = t.Code; PaintQuickList(); });
                    b.style.backgroundColor = t == selected ? Hex(0x205447) : Hex(0x133B33);
                    Border(b,t == selected ? Gold : Line,t == selected ? 2 : 1);
                    float fs = compact || portrait ? 14 : 17;
                    FitNickname(Left(b, t.Name, 9, 1, cw-61, 32, fs, White, true), t.Name, cw-61, fs, true);
                    Right(b,"观 " + t.Watchers, cw-58, 1, 47, 32, fs-2, Muted);
                    MiniDesk(b,t,cw/2,ch*.50f,Mathf.Min(cw*.76f,(ch-80)*1.79f),ch-95);
                    Left(b,t.Count+" / "+t.Capacity+" 人", 9, ch-34,cw*.5f,30,fs-1,White);
                    Right(b,t.Full ? "已满座" : "空 "+(t.Capacity-t.Count)+" 席",cw*.5f,ch-34,cw*.5f-10,30,fs-1,t.Full?Muted:Mint,true);
                }
                if (offset > 0) scroll.schedule.Execute(() => scroll.scrollOffset = new Vector2(0,offset));
            }
            var details = Box(hall, portrait ? 0 : w-side, h-detailH, side, detailH, Panel, 13);
            Border(details, Line);
            if (selected != null) QuickDetails(details,selected,side,detailH);
            else Text(details,"暂无可选牌桌",0,0,side,detailH,Font,Muted);
        }

        void QuickFilter()
        {
            var keys = new List<int>{0};
            foreach (var table in quickTables) if (!keys.Contains(table.SmallBlind)) keys.Add(table.SmallBlind);
            keys.Sort();
            // Common blind levels should remain fully tappable on low
            // landscape viewports. Longer lists still scroll within the panel.
            int columns = compact ? 2 : 1;
            int rows = (keys.Count+columns-1)/columns;
            Dialog(compact?530:436, TitleH + 128 + rows*53, "筛选盲注与带入", Close);
            float width = pw - 2 * Pad;
            Left(panel,"带入筹码（可选）",Pad,TitleH+4,width,29,Font-2,Muted);
            var values = Box(panel,Pad,TitleH+36,width,48,Clear);
            RoomField(values,"buy","按带入筹码筛选",filterAmount,10,0,width-88,50,Font-1,true);
            Tap(values,"filter-reset","重置",width-80,0,80,44,Font-1,()=>{stakeFilter=buyFilter=0;Close();});
            Left(panel,"选择下方盲注后应用",Pad,TitleH+82,width,26,Font-3,Muted).name="buy-filter-help";
            Scroll(TitleH+112,ph-TitleH-120,width,out var list);
            list.style.height = rows*53;
            float slot = (width-18-6*(columns-1))/columns;
            for(int i=0; i<keys.Count; i++)
            {
                int sb = keys[i];
                Tap(list,"quick-filter-"+sb,sb == 0 ? "全部盲注" : sb.ToString("N0")+" / "+(sb*2).ToString("N0"),
                    (i%columns)*(slot+6),(i/columns)*53,slot,48,Font,()=>{
                        int value=0;
                        if (filterAmount.Length>0 && (!QuickTable.Positive(filterAmount,out value)||value>QuickTable.MaxBuyIn))
                        {
                            var warning=panel.Q<Label>("buy-filter-help");
                            warning.text="请输入有效的正整数筹码"; warning.style.color=Loss; return;
                        }
                        stakeFilter=sb; buyFilter=value; Close();
                    },sb == stakeFilter ? "selected" : "");
            }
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
            float pad = portrait || compact ? 12 : 21, inside = w-2*pad;
            var name = Left(box,t.Name,pad,portrait?1:10,inside*.65f,38,Font+1,White,true);
            FitNickname(name,t.Name,inside*.65f,Font+1,true);
            Right(box,"#"+t.Code,w-pad-inside*.38f,portrait?1:10,inside*.38f,38,Font-2,Muted);
            if (portrait)
            {
                string amounts = "盲注 "+t.Blinds+"    带入 "+t.Bounds;
                Left(box,amounts,pad,36,inside,26,Mathf.Min(15,inside/(amounts.Length*.66f+3)),Gold,true);
                Left(box,t.State+"   "+t.Count+" / "+t.Capacity+" 人   观战 "+t.Watchers,pad,62,inside,27,14,Mint);
            }
            else
            {
                float y = compact ? 51 : 67;
                float step = Mathf.Min(compact ? 38 : 57,(h-y-(compact?128:180))/3);
                if (!compact) Box(box,pad,y-7,inside,1,Line);
                string[] labels = { "盲注", "带入范围", "观战" };
                string[] values = { t.Blinds, t.Bounds, t.Watchers+" 人" };
                for (int i=0; i<3; i++)
                {
                    Left(box,labels[i],pad,y,inside*.34f,step,Font-2,Muted);
                    Right(box,values[i],pad+inside*.31f,y,inside*.69f,step,
                        Mathf.Min(Font,inside*.68f/(values[i].Length*.62f)),i==1?Gold:White,true);
                    y += step;
                }
                bool miniature = !compact && h-y > 300;
                if (miniature)
                {
                    float dw = Mathf.Min(inside*.79f,(h-y-193)*1.75f);
                    MiniDesk(box,t,w/2,y+dw*.34f,dw,dw*.50f);
                    y += dw*.67f;
                }
                Left(box,t.State,pad,y,inside*.41f,35,Font-1,Mint,true);
                Right(box,"在座 "+t.Count+" / "+t.Capacity,pad+inside*.4f,y,inside*.6f,35,Font-2,White);
                float d = Mathf.Min(35,(inside-4)/t.Capacity-3);
                if (!miniature && h - y > d+153)
                    for(int i = 0; i<t.Capacity; i++) QuickIcon(box,t.Seats[i],pad+(i+.5f)*(d+3),y+42+d/2,d);
            }
            float bh = compact?44:portrait?48:57, bottom = compact?32:portrait?34:49;
            float bx = (inside-8)*.46f, by = h-bh-bottom;
            bool allowed = string.IsNullOrEmpty(quickBlock);
            Tap(box,"quick-watch","观战",pad,by,bx,bh,Font,()=>ConnectQuick(t,false)).SetEnabled(allowed);
            Tap(box,"quick-seat",t.Full?"已满座":"入座",pad+bx+8,by,inside-bx-8,bh,Font,
                ()=>OpenBuy(t),"primary").SetEnabled(allowed && !t.Full);
            Text(box,!allowed?quickBlock:t.Full?"可先观战，有空位后再入座":t.Playing?"无需审批，入座后从下一手开始":"两名玩家入座后自动发牌",
                pad,h-bottom-2,inside,bottom,compact?12:14,Muted);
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
