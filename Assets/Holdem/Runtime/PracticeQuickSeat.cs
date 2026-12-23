using System;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace Holdem
{
    public sealed partial class PracticeGame
    {
        QuickTable buyTable;
        string buyText;
        int buyAmount;
        bool buyChanged;
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void HoldemBuyValue(string value);
#endif

        void OpenBuy(QuickTable table, bool changed = false)
        {
            if (table == null || table.Full) return;
            buyTable = table;
            buyAmount = table.Maximum;
            buyText = buyAmount.ToString();
            buyChanged = changed;
            Open(Window.QuickBuy);
        }

        // An in-flight edit cannot silently accept a different price. Rebuild
        // against the new range and require another explicit confirmation.
        void CheckBuyTable(QuickTable current)
        {
            if (modal != Window.QuickBuy) return;
            string block = room == null ? quickBlock : room.EntryBlock;
            if (!string.IsNullOrEmpty(block)) { Close(); Notify(block); return; }
            if (current == null || current.Code != buyTable.Code || current.Full)
            {
                Close();
                Notify(current == null ? "房间已关闭" : "座位已满，可继续观战");
                return;
            }
            if (current.EntryChanged(buyTable)) OpenBuy(current,true);
            else if (current.Count != buyTable.Count || current.Revision != buyTable.Revision)
            {
                // An action clock edit does not change the price or erase typed chips.
                buyTable = current;
                dirty = true;
            }
        }

        void BuyPanel()
        {
            var t = buyTable;
            if (t.FixedBuy)
            {
                // Fixed stakes have no slider or keyboard. Confirmation still
                // carries the exact config revision used to display this price.
                Dialog(470,compact?305:355,"固定带入",Close);
                float space = pw-2*Pad, halfW = (space-10)/2;
                Text(panel,t.Name+"  ·  盲注 "+t.Blinds,Pad,TitleH,space,41,Font-1,Muted);
                Text(panel,t.Maximum.ToString("N0")+" 筹码",Pad,TitleH+41,space,62,Font+11,Gold,
                    TextAnchor.MiddleCenter,true).name="fixed-buy";
                Text(panel,buyChanged?"参数已更新，请重新确认":"首次发牌时计入带入",Pad,TitleH+102,space,36,Font-2,Muted);
                if (t.SupportsAwayTimer)
                    Text(panel,QuickTimeNote(t),Pad,TitleH+138,space,42,portrait?12:14,Mint).style.whiteSpace = WhiteSpace.Normal;
                Tap(panel,"cancel","取消",Pad,ph-65,halfW,50,Font,Close);
                Tap(panel,"quick-confirm","确认入座",Pad+halfW+10,ph-65,halfW,50,Font,ConfirmBuy,"primary")
                    .SetEnabled(!applyingSeat);
                return;
            }
            Dialog(512,compact ? 352 : 496,"选择带入筹码",Close);
            float w = pw-2*Pad, y = TitleH, fs = Font-1;
            string intro = t.Name + "  ·  盲注 " + t.Blinds + "  ·  空 " + (t.Capacity-t.Count) + " 席";
            Left(panel,intro,Pad,y,w,compact?32:45,Mathf.Min(fs,w/(intro.Length*.82f)),Muted);
            y += compact ? 32 : 46;
            var edit = Box(panel,Pad,y,w,compact?44:52,Clear);
            RoomField(edit,"buy","带入数量",buyText,10,0,w*.67f,compact?50:58,Font);
            Right(edit,"",w*.67f+2,0,w*.33f-3,compact?44:52,Font,Gold,true).name = "quick-bb";
            y += compact?44:54;
            Left(panel,"",Pad,y,w,compact?25:36,compact?13:14,Muted).name = "quick-amount-note";
            y += compact?24:36;
            var slider = At(panel,new SliderInt(t.Minimum,t.Maximum){ name="quick-amount" },Pad+4,y,w-8,43);
            var track = slider.Q(className:"unity-base-slider__tracker");
            if (track != null) Box(track,0,0,0,6,Gold,3).name = "quick-progress";
            slider.RegisterValueChangedCallback(e=>ChangeBuy(e.newValue.ToString(),true));
            y += 38;
            Left(panel,"最少 "+t.Minimum.ToString("N0"),Pad,y,w/2,25,fs-2,Muted);
            Right(panel,"最多 "+t.Maximum.ToString("N0"),Pad+w/2,y,w/2,25,fs-2,Muted);
            y += compact?29:35;
            var choices = t.BuyChoices();
            float slot = (w+6)/Mathf.Max(1,choices.Length)-6;
            if (choices.Length==0)
                Text(panel,"可拖动滑杆或输入带入数量",Pad,y,w,compact?40:49,fs,Muted);
            for(int i=0;i<choices.Length;i++)
            {
                int bb=choices[i];
                Tap(panel,"quick-bb-"+bb,bb+" BB",Pad+(slot+6)*i,y,slot,compact?40:49,fs,
                    ()=>ChangeBuy((bb*t.BigBlind).ToString(),true));
            }
            float bottom = ph-(compact?57:72);
            float bh = compact?46:54;
            if (t.SupportsAwayTimer)
            {
                float noteTop = y + (compact ? 41 : 52);
                Text(panel,QuickTimeNote(t),Pad,noteTop,w,compact?29:43,compact||portrait?12:14,Mint)
                    .style.whiteSpace = WhiteSpace.Normal;
            }
            if (!compact)
                Text(panel,"1 BB 为 1 个大盲。首次发牌时计入带入。",Pad,bottom-40,w,37,14,Muted);
            float half = (w-10)/2;
            Tap(panel,"cancel","取消",Pad,bottom,half,bh,Font,Close);
            Tap(panel,"quick-confirm","确认入座",Pad+half+10,bottom,half,bh,Font,ConfirmBuy,"primary");
            ChangeBuy(buyText,false);
        }

        void ChangeBuy(string raw, bool syncInput)
        {
            if (modal != Window.QuickBuy || panel == null || buyTable.FixedBuy) return;
            buyText = raw;
            var t = buyTable;
            bool valid = QuickTable.Positive(raw,out int amount) && t.Accepts(amount);
            buyAmount = valid ? amount : 0;
            if (syncInput)
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                HoldemBuyValue(raw);
#else
                panel.Q<TextField>("field-buy")?.SetValueWithoutNotify(raw);
#endif
            }
            var hint = panel.Q<Label>("quick-amount-note");
            if (hint == null) return;
            hint.text = !valid ? "请输入范围内的整数筹码" : buyChanged ?
                "参数已更新，请重新确认带入" : "带入范围  ·  "+t.Bounds;
            hint.style.color = !valid ? Loss : buyChanged ? Gold : Muted;
            var bbLabel=panel.Q<Label>("quick-bb");
            bbLabel.text = valid ? ((double)amount/t.BigBlind).ToString("0.##")+" BB" : "— BB";
            bbLabel.style.fontSize = Mathf.Min(Font,(pw-2*Pad)*.31f/Mathf.Max(1,bbLabel.text.Length*.62f));
            if (valid)
            {
                panel.Q<SliderInt>("quick-amount").SetValueWithoutNotify(amount);
                var progress = panel.Q("quick-progress");
                if (progress != null) progress.style.width = Length.Percent(100f*(amount-t.Minimum)/(t.Maximum-t.Minimum));
            }
            for(int n=40;n<=100;n+=20)
                panel.Q<Button>("quick-bb-"+n)?.EnableInClassList("selected",valid && amount == n*t.BigBlind);
            panel.Q<Button>("quick-confirm").SetEnabled(valid && !applyingSeat);
        }

        void ConfirmBuy()
        {
            if (modal != Window.QuickBuy || !buyTable.Accepts(buyAmount) || applyingSeat) return;
            if (room == null) { ConnectQuick(buyTable,true); return; }
            if (!QuickRoom || !CanSendMove || !room.CanApply) { Close(); Notify("当前无法入座"); return; }
            applyingSeat = true;
            quickSeatSync = false;
            quickSeatDeadline = Now + 6;
            SendRoom(new RoomCommand { Op = "quickSit", Code = room.Code, Id = Guid.NewGuid().ToString("N"),
                BuyIn = buyAmount, SmallBlind = buyTable.SmallBlind, TableRevision = buyTable.Revision });
            Close();
        }

        void QuickLeavePanel()
        {
            if (waitingForQuickExit)
            {
                Text(canvas, "正在退出房间…", 0, H / 2 - 24, W, 48, Font, White,
                    TextAnchor.MiddleCenter, true).name = "quick-exiting";
                return;
            }
            // Only a still-contesting player needs a destructive action prompt.
            // Never show the next hand's numbers under a previous confirmation.
            if (!OnlineTable || Watching || View.Settled || View.Seats[0].Folded)
                { Close(); return; }
            var seat = View.Seats[0];
            Dialog(490,compact?341:421,"确认退出房间？",Close);
            float w = pw-2*Pad, y=TitleH+4;
            var text = Left(panel,"退出将立即弃牌并释放座位，已跟注的筹码留在底池。",Pad,y,w,compact?40:55,Font-1,Red,true);
            text.style.whiteSpace = WhiteSpace.Normal;
            y += compact?46:63;
            string[] labels={"本次带入","本手已投入","预计带出"};
            int[] values={room.MyBuyIn,seat.Paid,seat.Chips};
            float step = compact?37:44;
            for(int i=0;i<labels.Length;i++)
            {
                Left(panel,labels[i],Pad+8,y,w*.55f,step,Font-1,Muted);
                Right(panel,values[i].ToString("N0"),Pad+w*.55f,y,w*.45f-9,step,Font,i==2?Gold:White,true);
                y += step;
            }
            Text(panel,"未被跟注的超额投入在结算后退回。",Pad,y,w,compact?37:46,Font-3,Muted);
            float half=(w-10)/2;
            Tap(panel,"cancel","取消",Pad,ph-65,half,50,Font,Close);
            Tap(panel,"confirm","弃牌并退出",Pad+half+10,ph-65,half,50,Font,LeaveRoom,"danger");
        }

        // Between deals there is still a desk to watch. Show real reservations
        // and vacancies without manufacturing a dummy hand or a private card.
        void QuickIdle(VisualElement parent, float w, float h)
        {
            var t = room.Table;
            float fs=Font-1, buttonH=compact?43:52, top=compact?45:55;
            float members = compact || portrait ? 78 : 107;
            string header = t.Name+"  ·  "+t.Blinds;
            float titleWidth = w - members - 8;
            if (CanInviteDesk)
            {
                titleWidth -= members + 8;
                Tap(parent,"desk-invite","邀请",w-2*members-8,1,members,top-5,fs,
                    ()=>CopyRoomValue(inviteUrl),"learn").tooltip="复制本桌观战邀请链接";
            }
            FitNickname(Left(parent,header,0,0,titleWidth,top,Font,Gold,true),header,titleWidth,Font,true);
            Tap(parent,"room-members","成员",w-members,1,members,top-5,fs,()=>Open(Window.Members));
            float fieldH = h-top-buttonH-(compact?36:55);
            var mat = Box(parent,0,top,w,fieldH,Clear);
            FeltView(mat,w,fieldH);
            string status = room.Members.Length+" / "+t.Capacity+" 人  ·  观战 "+(room.Observers?.Length ?? t.Watchers);
            Text(mat,"等待玩家入座",w*.14f,fieldH*.5f-30,w*.72f,32,Font+1,Gold,TextAnchor.MiddleCenter,true);
            Text(mat,status,w*.14f,fieldH*.5f+4,w*.72f,25,fs-1,Mint);
            ReadQuickOccupants();
            BeginIdleReactions(mat, w, fieldH);
            float d = Mathf.Min(w * .182f, fieldH * (portrait ? .178f : .249f), 102);
            for (int id = 1; id <= t.Capacity; id++)
            {
                int physical = PhysicalSlot(id, t.Capacity);
                var member = currentOccupants[physical];
                int relative = RoomProtocol.DisplaySlot(physical, quickAnchor);
                var center = TableLayout.IdlePosition(relative, w, fieldH, portrait);
                var area = DrawOpenSeat(mat, id, physical, member, center, d, idle:true);
                if (member != null) BindIdleReactionFace(member.Visit, area);
            }
            EndIdleReactions();
            string hint=AwayNow?"暂离中，点击「我回来了」恢复":room.Reserved?"等待下一把  ·  首次发牌时计入筹码":
                room.Watching?"观战中  ·  不占座，不扣盲注":"两名在线玩家入座后自动发牌";
            if (ShowExpiredNotice) hint = AwayNotice;
            Text(parent,hint,0,top+fieldH,w,h-top-fieldH-buttonH,fs-1,Muted).name="room-status";
            int count = 1+(room.CanScore?1:0)+(room.Watching&&!room.Reserved?1:0)+(AwayNow?1:0);
            float bw = (w-(count-1)*8)/count, x0=0, by=h-buttonH;
            if (AwayNow)
            {
                Tap(parent,"quick-away-back",Returning?"正在回来…":"我回来了",x0,by,bw,buttonH,fs,ToggleAway,"primary")
                    .SetEnabled(!Returning);
                x0+=bw+8;
            }
            if(room.Watching&&!room.Reserved)
            {
                Tap(parent,"watch-apply",!string.IsNullOrEmpty(room.EntryBlock)?"暂停入座":t.Full?"已满座":"入座",x0,by,bw,buttonH,fs,RequestSeat,"primary")
                    .SetEnabled(!applyingSeat&&room.CanApply);
                x0+=bw+8;
            }
            if(room.CanScore)
            {
                Tap(parent,"room-scores","房间积分",x0,by,bw,buttonH,fs,OpenScores,"learn");
                x0+=bw+8;
            }
            Tap(parent,"room-out","退出房间",x0,by,bw,buttonH,fs,ExitOnline);
        }
    }
}
