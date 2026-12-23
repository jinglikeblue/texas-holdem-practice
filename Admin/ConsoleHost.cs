using System.Net;
using System.Text.Json;
using Holdem.Management;

namespace Holdem.Admin;

internal sealed record AdminSettings(string Origin, int Port, string Directory, ControlLink Link);
internal sealed record Mutation
{
    public string Op { get; init; }
    public string Id { get; init; }
    public string Instance { get; init; }
    public string Confirmation { get; init; }
    public long Version { get; init; }
    public int BootRevision { get; init; }
    public LocalRequest Table { get; init; }
    public RoomPolicy Policy { get; init; }
    public BootSettings Boot { get; init; }
}

internal sealed record Dashboard(bool Connected,bool Running,string State,GameInfo Game,Reading Reading,Desk[] Rooms,
    BootSettings Config,int BootRevision,string Problem,long Updated);

internal sealed class ConsoleHost(AdminSettings settings,History history,UnitControl system) : BackgroundService
{
    readonly SemaphoreSlim gate=new(1,1);
    readonly Dictionary<string,(Mutation Request,string Message)> receipts=new();
    readonly ResourceSampler sampler=new();
    readonly HttpClient http=new(new SocketsHttpHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(5),MaxResponseContentBufferSize=4*1024*1024};
    readonly string bootFile=settings.Link.NetworkFile;
    readonly string contextFile=Path.Combine(settings.Directory,"last-game.json");
    volatile Dashboard latest;
    BootSettings desired;
    int bootRevision;
    string controlError;
    long lastSample;
    public int Port=>settings.Port;

    async Task<GameResponse> Send(GameRequest request)
    {
        // Only reach the paired local socket. Never derive a target from a
        // public host header, a room link or editable network settings.
        byte[] payload=JsonSerializer.SerializeToUtf8Bytes(request,Wire.Json);
        using var req=new HttpRequestMessage(HttpMethod.Post,"http://127.0.0.1:"+settings.Link.Port+"/control");
        req.Headers.Add("X-Holdem-Control",settings.Link.Key);
        req.Content=new ByteArrayContent(payload);
        req.Content.Headers.ContentType=new("application/json");
        using var r=await http.SendAsync(req);
        var response=await r.Content.ReadFromJsonAsync<GameResponse>(Wire.Json);
        if (response==null)throw new Rejected("管理通道无响应",503);
        if (!r.IsSuccessStatusCode || response.Error!=null)
            throw new Rejected(response.Error??"管理通道不可用",(int)r.StatusCode);
        return response;
    }

    async Task<Desk[]> DirectoryPages(string instance)
    {
        var list=new List<Desk>();
        for(int attempt=0; ;attempt++)
        {
            list.Clear();
            try
            {
                int offset=0;
                long version=0;
                do
                {
                    var result=await Send(new GameRequest{Op="directory",Instance=instance,Offset=offset,Version=version});
                    list.AddRange(result.Rooms);
                    version=result.Version;
                    offset=result.NextOffset;
                }while(offset!=0);
                return list.ToArray();
            }
            catch(Rejected e)when(e.Status==409&&attempt<2){}
        }
    }

    // Reports are assembled from one version. Discard a partial result and
    // retry from page zero if play advanced while reading later pages.
    public async Task<(Desk Table,RoomBuyIn[] Rows,RoomMember[] Participants)> Report(string code)
    {
        var frame=latest;
        if (!RoomProtocol.Digits(code,6,6))throw new Rejected("房间号格式错误");
        if(frame?.Connected!=true||!frame.Running)throw new Rejected("请等待房间服务恢复",503);
        var rows=new List<RoomBuyIn>();
        var members=new Dictionary<int,RoomMember>();
        for(int attempt=0;;attempt++)
        {
            rows.Clear();members.Clear();
            try
            {
                int offset=0;long version=0;
                GameResponse result;
                do
                {
                    result=await Send(new GameRequest{Op="report",Instance=frame.Game.Instance,Offset=offset,Version=version,Code=code});
                    rows.AddRange(result.Entries);
                    if(result.Participants!=null)foreach(var p in result.Participants)members[p.Owner]=p;
                    version=result.Version;
                    offset=result.NextOffset;
                }while(offset!=0);
                return(result.Desk,rows.ToArray(),members.Values.ToArray());
            }
            catch(Rejected e)when(e.Status==409&&attempt<2){}
        }
    }

    bool StorageFault(Exception e) => e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException;
    async Task<Dashboard> Poll()
    {
        var previous=latest;
        var now=History.Now;
        try
        {
            var game=(await Send(new GameRequest {Op="sample"})).Game;
            if (game?.Boot==null || game.Instance==null)throw new IOException();
            var rooms=await DirectoryPages(game.Instance);
            var read=sampler.Sample(now,game,rooms,false,game.Data);
            if(previous?.Game?.Instance!=game.Instance)Wire.Save(contextFile,game);
            if(desired==null)desired=File.Exists(bootFile)?Wire.Read<BootSettings>(bootFile):game.Boot;
            history.Sample(read,game);
            latest=new Dashboard(true,true,"active",game,read,rooms,desired,bootRevision,controlError,now);
            lastSample=now;
            return latest;
        }
        catch(Exception e) when(StorageFault(e)||e is HttpRequestException or OperationCanceledException or Rejected)
        {
            string status="unknown";
            try { status=await system.State(); } catch(Exception) { }
            if (status is "inactive" or "failed")
            {
                // A stopped game is not an administrative outage. The operator
                // can inspect its last startup settings and start it again.
                var fallback=previous?.Game;
                if (fallback==null && File.Exists(contextFile))fallback=Wire.Read<GameInfo>(contextFile);
                if (fallback!=null)fallback=fallback with { Waiting=null,Occupied=false,Players=0,WebSockets=0,Events=[] };
                var read=sampler.Sample(now,null,[],true,fallback?.Data);
                history.Sample(read,null);
                var rooms=previous?.Rooms.Where(r=>r.Quick).Select(r=>r with{
                    Seats=0,Online=0,Watch=0,Offline=0,Queued=0,Playing=false,Positions=null
                }).ToArray()??[];
                desired??=File.Exists(bootFile)?Wire.Read<BootSettings>(bootFile):fallback?.Boot;
                latest=new Dashboard(true,false,status,fallback,read,rooms,desired,bootRevision,controlError,now);
            }
            else
            {
                var msg="管理通道暂时不可用，已暂停写入。";
                latest=previous==null?new Dashboard(false,false,"unknown",null,null,[],desired,bootRevision,msg,now):
                    previous with { Connected=false,Problem=msg };
            }
            return latest;
        }
    }

    public async Task<Dashboard> Fetch(bool force)
    {
        if (!force && latest!=null) return latest;
        await gate.WaitAsync();
        try
        {
            if (latest!=null && History.Now-lastSample<700)return latest;
            return await Poll();
        }
        finally{gate.Release();}
    }

    // Systemd starts the game with the approved boot file. Only a responding
    // new instance with both stores healthy counts as a completed restart.
    async Task<string> StartVerified(string old)
    {
        await system.Start();
        for(int i=0;i<65;i++)
        {
            await Task.Delay(300);
            var report=await Poll();
            if(report.Connected && report.Running && report.Game.Instance!=old)
            {
                if(report.Game.Fault||report.Game.TableFault||report.Game.Protocol!=RoomProtocol.Version)
                    throw new Rejected("已启动，请核查协议与存储状态",503);
                return "房间服务已启动，已核对实例、协议和存储";
            }
        }
        throw new Rejected("未能核实启动结果，请刷新并检查服务",503);
    }

    async Task<string> Halt(Dashboard before,string op,long generation,string id,string confirm)
    {
        await Send(new GameRequest {Op="halt",Plan=op,Instance=before.Game.Instance,
            Version=generation,Id=id,Confirmation=confirm});
        // Allow final messages to reach players before requesting unit stop.
        await Task.Delay(1750);
        await system.Stop();
        string ended=await system.State();
        if(ended!="inactive")throw new Rejected("停止状态未确认，暂不再次启动",503);
        if(op=="restart")return await StartVerified(before.Game.Instance);
        await Poll();
        return "已停止房间服务，后台仍可使用";
    }

    async Task Drain()
    {
        var snap=latest;
        if(snap?.Connected!=true||!snap.Running||snap.Game.Waiting==null||snap.Game.Occupied||
            snap.Game.Fault||snap.Game.TableFault)return;
        string plan=snap.Game.Waiting;
        string message=await Halt(snap,plan,snap.Game.Generation,Guid.NewGuid().ToString("N"),null);
        history.Record("系统","维护",plan=="restart"?"空房后重启完成":message);
    }

    public async Task<string> Execute(string user,Mutation m)
    {
        if(m==null||!Guid.TryParseExact(m.Id,"N",out _))throw new Rejected("需要有效的操作编号");
        string key=user+"/"+m.Id;
        await gate.WaitAsync();
        string label=m.Op switch {
            "quickCreate"=>"创建常驻桌","quickEdit"=>"调整常驻桌","quickClose"=>"关闭常驻桌",
            "policy"=>"保存房间策略","boot"=>"保存启动参数","retry"=>"重试写入",
            "stop"=>"空房后停服","restart"=>"空房后重启","start"=>"启动服务",
            "force"=>"强制停服","cancel"=>"取消维护",_=>"未知操作"
        };
        try
        {
            if(receipts.TryGetValue(key,out var prior))
            {
                if (JsonSerializer.Serialize(prior.Request,Wire.Json)!=JsonSerializer.Serialize(m,Wire.Json))
                    throw new Rejected("操作编号冲突",409);
                return prior.Message;
            }
            controlError=null;
            var snap=await Poll();
            if(!snap.Connected)throw new Rejected("管理连接中断，禁止写入",503);
            if(snap.Game?.Instance!=m.Instance)throw new Rejected("服务实例已变化，请刷新",409);
            string message;
            // Record which settings changed. Do not copy addresses, announcement
            // bodies or any request payload into the audit log.
            string change = "";
            if (m.Op=="policy" && m.Policy!=null && snap.Game!=null)
            {
                var p=snap.Game.Policy;
                var diff=new List<string>();
                if(p.Create!=m.Policy.Create)diff.Add("建房 "+(m.Policy.Create?"开":"关"));
                if(p.Join!=m.Policy.Join)diff.Add("加入好友房 "+(m.Policy.Join?"开":"关"));
                if(p.Quick!=m.Policy.Quick)diff.Add("入座即玩 "+(m.Policy.Quick?"开":"关"));
                if(p.Notice!=m.Policy.Notice)diff.Add("维护公告 "+(m.Policy.Notice?"开":"关"));
                if(p.Message!=m.Policy.Message)diff.Add("公告内容已修改");
                if(p.Max!=m.Policy.Max)diff.Add($"上限 {p.Max} → {m.Policy.Max}");
                change=string.Join("、",diff);
            }
            if (m.Op=="boot")
            {
                if(m.Boot==null||!m.Boot.Valid||m.Boot.Port==settings.Port||m.Boot.Port==settings.Link.Port||
                    m.Boot.Port==80||m.Boot.Port==443)
                    throw new Rejected("端口冲突或站点格式错误，请核对监听与 HTTP(S) 根地址");
                if(m.BootRevision!=bootRevision)throw new Rejected("启动参数已变化，请刷新",409);
                var diff=new List<string>();
                if(desired?.Port!=m.Boot.Port)diff.Add($"端口 {desired?.Port} → {m.Boot.Port}");
                if(desired?.Lan!=m.Boot.Lan)diff.Add("局域网监听 "+(m.Boot.Lan?"开":"关"));
                if(desired?.Url!=m.Boot.Url)diff.Add("游戏公开地址已修改");
                if(desired?.Origin!=m.Boot.Origin)diff.Add("额外来源已修改");
                change=string.Join("、",diff);
                if (!File.Exists(bootFile) && desired!=null)Wire.Save(bootFile,desired,shared:true);
                Wire.Save(bootFile,m.Boot,backup:true,shared:true);
                desired=m.Boot;
                bootRevision++;
                message="已保存启动配置，下次启动生效";
            }
            else if(m.Op=="start")
            {
                if(snap.Running)throw new Rejected("服务已经运行",409);
                message=await StartVerified(snap.Game?.Instance);
            }
            else
            {
                if(!snap.Running)throw new Rejected("服务已停止",409);
                if(m.Op=="force")message=await Halt(snap,"force",m.Version,m.Id,m.Confirmation);
                else
                {
                    if(m.Op is not ("quickCreate" or "quickEdit" or "quickClose" or "policy" or "retry" or "restart" or "stop" or "cancel"))
                        throw new Rejected("不支持的操作");
                    var request=new GameRequest {
                        Op=m.Op is "stop" or "restart" ? "plan":m.Op, Instance=m.Instance,
                        Id=m.Id, Plan=m.Op=="cancel"?snap.Game.Waiting:m.Op, Table=m.Table,Policy=m.Policy,
                        Version=m.Version
                    };
                    var result=await Send(request);
                    message=result.Message;
                    if(result.Desk!=null)
                    {
                        var d=result.Desk;
                        message+=" #"+d.Id;
                        if(d.Closure!=null)change=$"清退 {d.Closure.Count} 人，退回 {d.Closure.Refund}，结清 {d.Closure.Payout}";
                        else if(m.Table!=null)change=$"{m.Table.Capacity} 人，小盲 {m.Table.SmallBlind}，带入 "+
                            $"{(m.Table.MinManual?m.Table.BuyMin:m.Table.SmallBlind*80)}–{(m.Table.MaxManual?m.Table.BuyMax:m.Table.SmallBlind*200)}，"+
                            (m.Table.AutoAway?$"超时自动暂离 {m.Table.AwaySeconds} 秒":"超时自动暂离已关闭");
                    }
                }
            }
            if(receipts.Count>=1024)receipts.Remove(receipts.Keys.First());
            receipts[key]=(m,message);
            history.Record(user,"管理",label+" · "+message+(change.Length>0?" · "+change:""));
            await Poll();
            return message;
        }
        catch(Exception e)
        {
            string problem=e is Rejected reason?reason.Message:"操作未完成，请核对服务与存储";
            history.Record(user,"管理",label+" · "+problem,false);
            if(e is Rejected)throw;
            throw new Rejected(problem,503);
        }
        finally {gate.Release();}
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        do
        {
            await gate.WaitAsync(stop);
            try { await Poll(); await Drain(); }
            catch(Exception e)
            {
                controlError=e is Rejected r?r.Message:"后台采样或维护未完成，请检查服务与存储";
                if(latest!=null)latest=latest with {Problem=controlError};
                try{history.Record("系统","维护",controlError,false);}catch(IOException){}
            }
            finally{gate.Release();}
            await Task.Delay(5000,stop);
        }while(!stop.IsCancellationRequested);
    }
    public override void Dispose(){http.Dispose();base.Dispose();}
}
