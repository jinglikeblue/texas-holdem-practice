#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
using static Holdem.FlatUI;

namespace Holdem
{
    // Never send administration to the server in the player's address field.
    // The entire interaction is pinned to one verified local process and pipe.
    public sealed partial class PracticeGame
    {
        WindowsService tableService;
        QuickTable[] managedTables = Array.Empty<QuickTable>();
        QuickTable editingTable;
        Task<LocalStatus> tableTask;
        string tableJob, tableNote, draftName, draftSmall;
        int draftSeats;
        string draftMin, draftMax;
        bool manualMin, manualMax;
        bool draftAutoAway;
        string draftSeconds;
        int lastValidSeconds;
        bool confirmEdit;
        double nextTableRead;
        float tableScroll;

        void OpenTableManager(WindowsService item)
        {
            if (item.Info?.CanManageTables != true || Managing || tableTask != null) return;
            tableService = item;
            managedTables = Array.Empty<QuickTable>();
            tableNote = null;
            tableScroll = 0;
            Open(Window.QuickManage);
            ListManagedTables();
        }

        void BackFromTables()
        {
            if (tableTask != null && tableJob != "quickTables" && tableJob != "quickReport") return;
            if (modal == Window.QuickEdit && confirmEdit) { confirmEdit = false; dirty = true; return; }
            if (modal == Window.QuickReport && scoreDetail != null) { ShowScoreSummary(); return; }
            if (modal == Window.QuickReport) ClearScores();
            if (modal == Window.QuickManage)
            {
                nextLocalCheck = 0;
                Open(Window.LocalServices);
            }
            else { Open(Window.QuickManage); nextTableRead = 0; }
        }

        void ListManagedTables() => QueryTables(new LocalRequest { Op = "quickTables" });

        void QueryTables(LocalRequest request)
        {
            if (tableTask != null) return;
            string exe = ServiceExe, claim = webClaim;
            var service = tableService;
            tableJob = request.Op;
            // The pipe has a fixed message budget. Collect only pages from one
            // snapshot before updating the visible list or enabling export.
            tableTask = Task.Run(() => {
                var all = new List<QuickTable>();
                var entries = new List<RoomBuyIn>();
                var occupants = new Dictionary<int,RoomMember>();
                for (;;)
                {
                    var result = service.Send(request.Op,exe,claim,table:request);
                    if (result?.Ok != true) return result;
                    if (result.Tables != null) all.AddRange(result.Tables);
                    if (result.Entries != null) entries.AddRange(result.Entries);
                    if (result.Participants != null)
                        foreach (var p in result.Participants) occupants[p.Owner] = p;
                    if (result.NextOffset == 0)
                    {
                        result.Tables = all.ToArray();
                        result.Entries = entries.ToArray();
                        result.Participants = occupants.Values.ToArray();
                        return result;
                    }
                    if (result.NextOffset <= request.Offset) return null;
                    request.Offset = result.NextOffset;
                    request.TableStamp = result.TableStamp;
                }
            });
        }

        void PumpTableManager()
        {
            if (tableTask == null)
            {
                if (modal == Window.QuickManage && Application.isFocused && Now >= nextTableRead)
                    ListManagedTables();
                return;
            }
            if (!tableTask.IsCompleted) return;
            var result = tableTask.Status == TaskStatus.RanToCompletion ? tableTask.Result : null;
            tableTask = null;
            nextTableRead = Now + 3;
            if (modal != Window.QuickManage && modal != Window.QuickEdit &&
                modal != Window.QuickReport && modal != Window.QuickClose) return;
            if (tableJob == "quickTables" && modal != Window.QuickManage ||
                tableJob == "quickReport" && modal != Window.QuickReport) return;
            if (result?.Ok != true)
            {
                tableNote = result?.Message ?? "服务未响应，请返回本地服务器核对实例和操作结果";
                if (tableJob == "quickReport") ClearScores();
                if (modal != Window.QuickManage) { Open(Window.QuickManage); nextTableRead = 0; }
                dirty = true;
                return;
            }
            if (tableJob == "quickTables")
            {
                bool same = managedTables.Length == result.Tables.Length;
                for(int i=0;same && i<managedTables.Length;i++)
                {
                    var a=managedTables[i]; var b=result.Tables[i];
                    same = a.Code==b.Code && a.Stamp==b.Stamp && a.Closed==b.Closed &&
                        a.Playing==b.Playing && a.Revision==b.Revision;
                }
                bool first = managedTables.Length==0 && panel?.Q<Label>("table-loading")!=null;
                managedTables = result.Tables;
                if (!same || first) dirty = true;
                return;
            }
            if (tableJob == "quickReport")
            {
                editingTable = result.Table;
                fetchingScores = false;
                scores = new RoomScores(result.Table.Code, result.Table.Hand, result.Entries,
                    result.Participants.Where(p => !p.Spectating).ToArray(), result.Participants.Where(p => p.Spectating).ToArray());
                dirty = true;
                return;
            }
            tableNote = result.Message;
            tableScroll = 0;
            Open(Window.QuickManage);
            ListManagedTables();
        }

        void TableManagerPanel()
        {
            Dialog(1010,708,"房间管理 · "+tableService.Port,Close);
            float w=pw-2*Pad, fs=Font-1;
            bool narrow=w<620;
            float createW=narrow?110:148, refreshW=narrow?75:92;
            float y=TitleH+10;
            int active=managedTables.Count(t=>!t.Closed);
            string count = "开放 "+active+"  ·  已关闭 "+(managedTables.Length-active);
            Left(panel,count,Pad,y,w-createW-refreshW-12,43,narrow?13:fs,Mint,true);
            Tap(panel,"tables-refresh","刷新",pw-Pad-createW-refreshW-7,y,refreshW,43,fs,()=>{
                tableNote = null; ListManagedTables(); dirty = true;
            });
            Tap(panel,"tables-new","创建房间",pw-Pad-createW,y,createW,43,fs,()=>EditTable(null),"primary");
            y+=51;
            if (!string.IsNullOrEmpty(tableNote))
            {
                var tip=Left(panel,tableNote,Pad,y,w,40,fs-1,Gold);
                tip.style.whiteSpace = WhiteSpace.Normal;
                y+=42;
            }
            if (managedTables.Length==0)
            {
                Text(panel,tableTask==null?"暂无常驻牌桌，点击「创建房间」上架":"正在读取常驻牌桌…",
                    Pad,y+20,w,65,fs,Muted).name=tableTask==null?"table-empty":"table-loading";
                return;
            }
            var scroll=Scroll(y,ph-y-14,w,out var list);
            scroll.name="tables-scroll";
            float offset=tableScroll;
            scroll.verticalScroller.valueChanged += value=>tableScroll=value;
            if (offset>0) scroll.schedule.Execute(()=>scroll.scrollOffset=new Vector2(0,offset));
            float width=w-18, top=0;
            foreach(var item in managedTables)
            {
                bool pending=!string.IsNullOrEmpty(item.Pending);
                float line=narrow?182:138;
                if (pending) line+=narrow?52:45;
                var row = Box(list,0,top,width,line-8,Back,10);
                float action=narrow?0:Mathf.Min(width*.45f,387);
                float tw=width-25-action;
                var title=Left(row,item.Name+"   #"+item.Code,12,6,tw-76,31,fs+1,White,true);
                FitNickname(title,title.text,tw-76,fs+1,true);
                Right(row,item.State,tw-65,6,76,31,fs-1,item.Closed?Muted:Mint,true);
                string info="盲注 "+item.Blinds+"   在座 "+item.Count+" / "+item.Capacity+"   观战 "+item.Watchers;
                Left(row,info,12,38,tw,31,Mathf.Min(fs-1,tw/(info.Length*.77f)),Muted);
                Left(row,"带入  "+item.Bounds,12,65,tw,29,Mathf.Min(fs-1,tw/20),Gold);
                Left(row,item.SupportsAwayTimer?item.AwayLabel:"请升级服务以设置行动限时",12,92,tw,25,fs-2,Mint);
                if (pending) Left(row,"本手后  "+item.Pending,12,116,tw,narrow?50:45,13,Gold).style.whiteSpace=WhiteSpace.Normal;
                float x=narrow?10:width-action-8, by=narrow?line-61:19;
                float col=((narrow?width-20:action)-12)/3;
                if (!item.Closed)
                {
                    Tap(row,"tables-edit-"+item.Code,"调整参数",x,by,col,44,fs-1,()=>EditTable(item));
                    Tap(row,"tables-close-"+item.Code,"关闭房间",x+2*(col+6),by,col,44,fs-1,()=>{
                        if(tableTask!=null)return;
                        editingTable=item;Open(Window.QuickClose);
                    },"danger");
                }
                Tap(row,"tables-report-"+item.Code,"房间统计",x+col+6,by,col,44,fs-1,()=>{
                    if(tableTask!=null)return;
                    editingTable=item;ClearScores();Open(Window.QuickReport);ReadTableReport();
                },"learn");
                top+=line;
            }
            list.style.height=top;
        }

        void ReadTableReport()
        {
            fetchingScores = true;
            QueryTables(new LocalRequest { Op="quickReport", Code=editingTable.Code });
            dirty = true;
        }

        void EditTable(QuickTable item)
        {
            if(tableTask!=null)return;
            editingTable=item;
            draftSeats=item?.Capacity??6;
            draftSmall=(item?.SmallBlind??5).ToString();
            draftName=item?.Name??"";
            draftMin=(item?.Minimum??400).ToString();
            draftMax=(item?.Maximum??1000).ToString();
            manualMin=item?.MinManual==true;
            manualMax=item?.MaxManual==true;
            draftAutoAway=item==null || !item.SupportsAwayTimer || item.AutoAway;
            lastValidSeconds=item!=null && item.ValidAway ? item.AwaySeconds : QuickTable.DefaultAwaySeconds;
            draftSeconds=lastValidSeconds.ToString();
            confirmEdit=false;
            Open(Window.QuickEdit);
        }

        void TableEditPanel()
        {
            bool creatingTable=editingTable==null;
            if(confirmEdit)
            {
                int sb=int.Parse(draftSmall);
                Confirm("确认调整房间？",draftName+" · "+draftSeats+" 人桌 · 盲注 "+sb+" / "+(sb*2)+"\n"+
                    "带入 "+draftMin+" – "+draftMax+" · "+(draftAutoAway?draftSeconds+" 秒自动暂离":"自动暂离已关闭")+"\n"+
                    (editingTable.Playing?"本手结束后生效，保留原有筹码。":"调整将立即生效。")+
                    (editingTable.SmallBlind==sb && editingTable.Minimum==int.Parse(draftMin) &&
                        editingTable.Maximum==int.Parse(draftMax)?"":"等候者需重新确认带入。"),
                    "确认调整",SaveTable,Close);
                return;
            }
            Dialog(compact?650:605,compact?353:646,creatingTable?"创建常驻房间":"调整参数 · "+editingTable.Code,Close);
            float w=pw-2*Pad, fs=Font-1, y=TitleH+(compact?5:9);
            float firstRow=y;
            float fh=compact?34:48, label=compact?87:92;
            Left(panel,"房间名称",Pad,y,label,fh,fs,Muted);
            var name=At(panel,new TextField { value=draftName, maxLength=10, name="table-name" },Pad+label,y,
                (compact?w*.5f:w)-label,fh);
            name.AddToClassList("room-input");
            name.style.fontSize=Font;
            y+=fh+(compact?5:13);
            Left(panel,"最大人数",Pad,y,label,fh,fs,Muted);
            float start=portrait?Pad:Pad+label;
            if(portrait)y+=fh-9;
            float slot=(pw-Pad-start-7*4)/8;
            for(int n=2;n<=9;n++)
            {
                int cap=n;
                Tap(panel,"table-cap-"+cap,cap.ToString(),start+(cap-2)*(slot+4),y,slot,fh,fs,
                    ()=>{draftSeats=cap;ValidateTable();},cap==draftSeats?"selected":"");
            }
            y+=fh+(compact?5:13);
            float bx=compact?Pad+w*.5f+12:Pad, byBlind=compact?firstRow:y;
            float blindLabel=compact?42:label;
            Left(panel,"小盲",bx,byBlind,blindLabel,fh,fs,Muted);
            float sw=compact?116:(w-label)*.42f;
            var blind=At(panel,new TextField { value=draftSmall, maxLength=10, name="table-small" },bx+blindLabel,byBlind,sw,fh);
            blind.AddToClassList("room-input");
            blind.style.fontSize=Font;
            float bigX=bx+blindLabel+sw+3;
            Right(panel,"",bigX,byBlind,pw-Pad-bigX,fh,fs,Mint,true).name="table-big";
            if(!compact)y+=fh+9;
            float by=ph-(compact?51:72), bh=compact?43:53;
            float rangeW=(w-10)*.5f;
            void Bound(bool low, float boundX)
            {
                string suffix = low ? "min" : "max";
                var caption=Left(panel,"",boundX,y,rangeW,compact?22:31,compact?12:14,Muted);
                caption.name="table-source-"+suffix;
                var box=At(panel,new TextField { value=low?draftMin:draftMax, maxLength=10, name="table-"+suffix },
                    boundX,y+(compact?22:31),rangeW,fh);
                box.AddToClassList("room-input");box.style.fontSize=Font;
                box.RegisterValueChangedCallback(e=>{
                    if(low){manualMin=true;draftMin=e.newValue;}
                    else{manualMax=true;draftMax=e.newValue;}
                    ValidateTable();
                });
            }
            Bound(true,Pad);Bound(false,Pad+rangeW+10);
            y+=fh+(compact?24:35);
            Left(panel,"",Pad,y,w-100,compact?27:40,compact?12:portrait?12:15,Gold).name="table-bounds";
            Tap(panel,"table-recommend","恢复推荐",pw-Pad-95,y,95,compact?27:38,compact?12:14,()=>{
                manualMin=manualMax=false;
                ValidateTable();
            },"learn");
            y+=compact?28:43;
            // In compact landscape, put the clock and its switch on one line.
            float clockH=compact?42:49;
            float blockH=compact?clockH:portrait?102:76;
            var group=Box(panel,Pad,y,w,blockH,Hex(0x20493F),10);
            Border(group,Hex(0x53806D));
            SwitchRow(group,"table-auto-away","超时自动暂离",draftAutoAway,10,0,
                portrait?w-22:w*.49f-15,clockH,fs,()=>{
                    if(tableTask!=null)return;
                    draftAutoAway=!draftAutoAway;
                    draftSeconds=lastValidSeconds.ToString();
                    dirty=true;
                });
            if(draftAutoAway)
            {
                float rowX=portrait?11:w*.52f, rowY=portrait?clockH:0;
                Left(group,"每次行动限时",rowX,rowY,w-rowX-125,clockH,fs-1,White);
                var seconds=At(group,new TextField {value=draftSeconds,name="table-away-seconds"},
                    w-116,rowY+4,76,clockH-8);
                seconds.AddToClassList("room-input");
                seconds.style.fontSize=Font;
                seconds.RegisterValueChangedCallback(evt=>{
                    draftSeconds=evt.newValue;
                    if(ValidSeconds(out int validSeconds))lastValidSeconds=validSeconds;
                    ValidateTable();
                });
                Right(group,"秒",w-38,rowY,25,clockH,fs,Muted);
            }
            if(!compact && !portrait)
                Left(group,"单次暂离超过 5 分钟转观战，回来后重新计时。",11,clockH-1,w-18,23,14,Muted);
            y+=blockH;
            Left(panel,"",Pad,y,w,by-y-2,compact?12:fs-2,Muted).name="table-error";
            float half=(w-10)/2;
            Tap(panel,"cancel","取消",Pad,by,half,bh,Font,Close);
            Tap(panel,"table-save",creatingTable?"创建并上架":"保存调整",Pad+half+10,by,half,bh,Font,()=>{
                if(!ValidateTable())return;
                if(!creatingTable && (editingTable.Playing || editingTable.SmallBlind!=int.Parse(draftSmall) ||
                    editingTable.Minimum!=int.Parse(draftMin) || editingTable.Maximum!=int.Parse(draftMax)))
                    {confirmEdit=true;dirty=true;}
                else SaveTable();
            },"primary");
            name.RegisterValueChangedCallback(e=>{draftName=e.newValue;ValidateTable();});
            blind.RegisterValueChangedCallback(e=>{draftSmall=e.newValue;ValidateTable();});
            ValidateTable();
        }

        bool ValidSeconds(out int value) => QuickTable.Positive(draftSeconds,out value) &&
            value<=QuickTable.MaxAwaySeconds;

        bool ValidateTable()
        {
            bool valid=QuickTable.Positive(draftSmall,out int sb)&&QuickTable.ValidBlind(sb);
            var t = new QuickTable { SmallBlind=sb };
            panel.Q<Label>("table-big").text=valid?"大盲  "+t.BigBlind.ToString("N0"):"大盲  —";
            // Each endpoint follows the blind until that endpoint alone is edited.
            if (!manualMin) draftMin = valid ? t.Minimum.ToString() : "";
            if (!manualMax) draftMax = valid ? t.Maximum.ToString() : "";
            panel.Q<TextField>("table-min").SetValueWithoutNotify(draftMin);
            panel.Q<TextField>("table-max").SetValueWithoutNotify(draftMax);
            panel.Q<Label>("table-source-min").text="最小带入 · "+(manualMin?"手动":"跟随盲注");
            panel.Q<Label>("table-source-max").text="最大带入 · "+(manualMax?"手动":"跟随盲注");
            panel.Q<Button>("table-recommend").SetEnabled(valid && (manualMin||manualMax));
            bool lowOK=QuickTable.Positive(draftMin,out int low)&&low<=QuickTable.MaxBuyIn;
            bool highOK=QuickTable.Positive(draftMax,out int high)&&high<=QuickTable.MaxBuyIn;
            string bounds=valid?"推荐 "+t.Bounds:"推荐 —";
            if(valid && lowOK && highOK && low<=high && !portrait)
                bounds+=(low==high?" · 固定带入 ":" · 默认 ")+high.ToString("N0");
            var display=panel.Q<Label>("table-bounds");
            display.text=bounds;
            display.style.fontSize=Mathf.Min(compact?12:15,(pw-2*Pad-101)/Mathf.Max(1,bounds.Length*.74f));
            for(int cap=2;cap<=9;cap++)panel.Q<Button>("table-cap-"+cap).EnableInClassList("selected",draftSeats==cap);
            string error=!valid?"请输入可计算范围内的正整数小盲":
                !QuickTable.ValidTitle(draftName.Trim())?"请填写 1 至 10 字的房间名称":
                !lowOK || !highOK ? "带入需为 1 至 "+QuickTable.MaxBuyIn.ToString("N0")+" 之间的整数" :
                low>high ? "最小带入不能大于最大带入" :
                draftAutoAway&&!ValidSeconds(out _)?"请输入 1 至 3600 之间的整数秒数":
                editingTable!=null && editingTable.Count>draftSeats?"在座及保座共 "+editingTable.Count+" 人，不能缩桌":null;
            var note=panel.Q<Label>("table-error");
            note.style.whiteSpace=WhiteSpace.Normal;
            note.style.color=error==null?Muted:Loss;
            string applies=editingTable==null?"满两人自动发牌。":
                editingTable.Playing?"本手结束后生效。":"保存后立即生效。";
            note.text=error??applies+(portrait||compact?"单次暂离超过 5 分钟转观战。":"空桌和配置会保留。");
            bool enabled=error==null && tableTask==null && (editingTable==null||editingTable.Name!=draftName.Trim()||
                editingTable.SmallBlind!=sb||editingTable.Capacity!=draftSeats||
                editingTable.Minimum!=low||editingTable.Maximum!=high||
                editingTable.MinManual!=manualMin||editingTable.MaxManual!=manualMax||
                editingTable.AutoAway!=draftAutoAway||editingTable.AwaySeconds!=lastValidSeconds);
            panel.Q<Button>("table-save").SetEnabled(enabled);
            return enabled;
        }

        void SaveTable()
        {
            if (tableTask!=null) return;
            QueryTables(new LocalRequest {
                Op=editingTable==null?"quickCreate":"quickEdit", Code=editingTable?.Code,
                TableRevision=editingTable?.Revision??0, Capacity=draftSeats,
                TableName=draftName.Trim(), SmallBlind=int.Parse(draftSmall),
                AutoAway=draftAutoAway, AwaySeconds=lastValidSeconds,
                BuyMin=int.Parse(draftMin), BuyMax=int.Parse(draftMax), MinManual=manualMin, MaxManual=manualMax
            });
            panel.Query<Button>().ForEach(b=>b.SetEnabled(false));
        }

        void TableClosePanel()
        {
            var t=editingTable;
            Confirm("关闭并清退所有人？",t.Name+"  #"+t.Code+"\n在座 "+t.Count+" 人（含等候、保座），观战 "+t.Watchers+
                " 人。\n取消重连，未结算手退回本手投入，保留已结算积分。","确认关闭并清退",()=>{
                QueryTables(new LocalRequest { Op="quickClose", Code=t.Code, TableRevision=t.Revision,
                    TableStamp=t.Stamp, Confirmation="关闭并清退" });
                panel.Query<Button>().ForEach(b=>b.SetEnabled(false));
            },Close,true);
            var cancel=panel.Q<Button>("cancel");
            cancel.schedule.Execute(()=>cancel.Focus());
        }
    }
}
#endif
