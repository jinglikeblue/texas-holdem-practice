using Process = System.Diagnostics.Process;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Holdem;
using Holdem.Management;

namespace Holdem.Server;

// A second, loopback-only listener exists only when an operator paired the
// services. It never serves static files, WebSocket traffic or general RPC.
internal sealed class Operations(ControlLink link, BootSettings network, string data, string web)
{
    public readonly BootSettings Boot = network;
    public readonly string Data = data, Web = web;
    public readonly long Started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    readonly string policyPath = Path.Combine(data,"room-policy.json");
    public RoomPolicy Policy { get; private set; } = Load(data,link!=null);
    public int Connections;

    static RoomPolicy Load(string dir, bool enabled)
    {
        string path = Path.Combine(dir,"room-policy.json");
        if (!enabled || !File.Exists(path)) return new();
        var stored = Wire.Read<RoomPolicy>(path);
        if (!stored.Valid || stored.Revision < 1) throw new InvalidDataException("房间策略无效");
        return stored;
    }
    public void Save(RoomPolicy policy)
    {
        Wire.Save(policyPath, policy, backup:true);
        Policy = policy;
    }

    public void Map(WebApplication app)
    {
        if (link == null) return;
        app.Use(async (ctx,next) =>
        {
            if (ctx.Connection.LocalPort != link.Port)
            {
                await next(ctx);
                return;
            }
            var key = ctx.Request.Headers["X-Holdem-Control"].ToString();
            ctx.Response.Headers.CacheControl = "no-store";
            if (ctx.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote) ||
                ctx.Request.Path != "/control" || !HttpMethods.IsPost(ctx.Request.Method) ||
                ctx.Request.Headers.ContainsKey("Origin") || ctx.Request.Headers.ContainsKey("X-Forwarded-For") ||
                key.Length != link.Key.Length || !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(link.Key), Encoding.UTF8.GetBytes(key)))
            {
                ctx.Response.StatusCode = 404;
                return;
            }
            if (ctx.Request.ContentLength is null or <=0 or > 32768)
            {
                ctx.Response.StatusCode=413;
                return;
            }
            try
            {
                var cmd = await JsonSerializer.DeserializeAsync<GameRequest>(ctx.Request.Body, Wire.Json,ctx.RequestAborted);
                var reply = app.Services.GetRequiredService<RoomHub>().Control(cmd);
                ctx.Response.StatusCode = reply.Status;
                await ctx.Response.WriteAsJsonAsync(reply, Wire.Json,ctx.RequestAborted);
            }
            catch (JsonException) { ctx.Response.StatusCode = 400; }
        });
    }
}

internal sealed partial class Room
{
    readonly long opened = Environment.TickCount64;
    public bool Occupied => !Persistent || hand != null || people.Count > 0 || observers.Count > 0;
    public Desk Summary()
    {
        var table=quick?.Details();
        return new Desk {
            Id=Code, Quick=Persistent, Name=table?.Name, Host=host?.Name ?? (!Persistent?people.FirstOrDefault()?.Name:null),
            Sb=table?.SmallBlind??Hand.SmallBlind, BuyMin=table?.Minimum??Hand.BuyIn,
            BuyMax=table?.Maximum??Hand.BuyIn, MinManual=table?.MinManual??false, MaxManual=table?.MaxManual??false,
            AutoAway=table?.AutoAway??false, AwaySeconds=table?.AwaySeconds??0,
            Seats=people.Count, Capacity=capacity, Online=Everyone.Count(p=>p.Link!=null),
            Watch=Persistent ? OnlineWatchers : observers.Count, Offline=people.Count(p=>p.Link==null),
            Queued=people.Count(p=>p.Link!=null && (p.Reserved||hand!=null&&!order.Contains(p))),
            Hand=number, Playing=hand!=null, Minutes=(int)((Environment.TickCount64-opened)/60000),
            Revision=table?.Revision??0, Stamp=TableStamp, Next=DeskInfo.From(quick?.Next),
            Positions=Persistent?QuickListing(true).Seats:null
        };
    }

    public static Desk ArchiveSummary(SavedTable s)
    {
        var t=s.Details();
        return new Desk {
            Id=s.Code, Name=s.Name, Quick=true, Closed=true, ClosedAt=s.ClosedAt,
            Capacity=t.Capacity, Sb=t.SmallBlind, BuyMin=t.Minimum, BuyMax=t.Maximum,
            MinManual=t.MinManual, MaxManual=t.MaxManual, Owners=s.Owners.Count, Hand=s.Hand,
            AutoAway=t.AutoAway, AwaySeconds=t.AwaySeconds,
            Revision=s.Revision, Closure=s.ClosedAt==0?null:new EndInfo(s.Cleared,s.Refund,s.PaidOut)
        };
    }
    public bool RetryQuick()
    {
        if (QuickSavePending) PersistQuick();
        return !QuickSavePending;
    }
    public void NotifyPolicy(string text)
    {
        foreach (var p in Everyone) p.Link?.Send(new RoomMessage {Type="notice",Message=text});
    }
}

internal sealed partial class RoomHub
{
    readonly Queue<Activity> events = new();
    readonly Dictionary<string,(string Request,GameResponse Result)> managementReceipts = new();
    string draining;
    long directoryRevision;
    bool TableProblem => tables.Problem != null || rooms.Values.Any(r=>r.QuickSavePending);
    bool ProfitProblem => !profits.Ready || profits.Pending!=0 || profits.Error!=null;
    bool MustWait => rooms.Values.Any(r=>r.Occupied);
    string Announcement => draining!=null ? "即将维护，暂停新开房及入座，已在桌玩家可继续本局。" :
        ops.Policy.Notice ? ops.Policy.Message : null;

    string EntryBlock(bool quick) => draining!=null ? "等待空房维护，暂时停止新进入" :
        (quick?ops.Policy.Quick:ops.Policy.Join) ? null : "管理员已暂停新进入";
    void RefreshAdmission()
    {
        foreach(var room in rooms.Values)room.RestrictEntry(EntryBlock(room.Persistent));
    }

    void LogEvent(string label,string message)
    {
        if (events.Count >= 250) events.Dequeue();
        events.Enqueue(new Activity(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),label,message));
    }

    GameInfo Snapshot()
    {
        var counts = new LocalStatus();
        foreach (var room in rooms.Values) room.CountPresence(counts);
        using var process = Process.GetCurrentProcess();
        return new GameInfo {
            Instance = instance, Version=typeof(RoomHub).Assembly.GetName().Version.ToString(3),
            Protocol=RoomProtocol.Version, Generation=generation, Policy=ops.Policy, Boot=ops.Boot,
            Started=ops.Started, Data=ops.Data, Web=ops.Web, Scope=profits.Scope,
            CpuMs=(long)process.TotalProcessorTime.TotalMilliseconds, Rss=process.WorkingSet64,
            Processors=Environment.ProcessorCount, Players=counts.Online, WebSockets=Volatile.Read(ref ops.Connections),
            Fault=ProfitProblem, Pending=profits.Pending, TableFault=TableProblem,
            Occupied=MustWait, Waiting=draining, Events=events.Reverse().ToArray()
        };
    }

    // Gate is shared with player actions, expiry and both desktop and web
    // management. All projections returned to background writers are copies.
    public GameResponse Control(GameRequest q)
    {
        lock (gate)
        {
            if (q==null || string.IsNullOrWhiteSpace(q.Op)) return GameResponse.Fail("操作无效",400);
            if (q.Op=="sample") return new GameResponse {Game=Snapshot()};
            if (q.Instance!=instance || maintenance || shuttingDown) return GameResponse.Fail("服务实例或状态已变化，请刷新");
            if (q.Op=="directory")
            {
                const int limit=48;
                long version=generation+directoryRevision;
                if (q.Offset<0 || q.Offset>900000 || q.Offset>0 && q.Version!=version)
                    return GameResponse.Fail("房间列表已更新");
                var list=rooms.Values.Select(r=>r.Summary())
                    .Concat(tables.Tables.Where(t=>t.Closed).OrderByDescending(t=>t.ClosedAt).Select(Room.ArchiveSummary))
                    .Skip(q.Offset).Take(limit+1).ToArray();
                return new GameResponse {Rooms=list.Take(limit).ToArray(),Version=version,
                    NextOffset=list.Length>limit?q.Offset+limit:0};
            }
            if (q.Op=="report")
            {
                var result = ManageQuick(new LocalRequest {Instance=instance, Op="quickReport",
                    Code=q.Code, Offset=q.Offset, TableStamp=q.Version},new LocalStatus{Ok=true});
                if(!result.Ok)return GameResponse.Fail(result.Message);
                var entity = result.Table.Closed ? Room.ArchiveSummary(tables.Find(q.Code)) : rooms[q.Code].Summary();
                return new GameResponse { Desk=entity, Entries=result.Entries, Participants=result.Participants,
                    Version=result.TableStamp, NextOffset=result.NextOffset };
            }
            if(!Guid.TryParseExact(q.Id,"N",out _)) return GameResponse.Fail("需要操作编号",400);
            string serialized=JsonSerializer.Serialize(q,Wire.Json);
            if(managementReceipts.TryGetValue(q.Id, out var receipt))
                return serialized==receipt.Request
                    ?receipt.Result:GameResponse.Fail("操作编号已使用");
            GameResponse reply;
            try { reply=Mutate(q); }
            catch(Exception e) when(QuickStore.StorageError(e))
            {
                reply=GameResponse.Fail("写入失败，请检查服务器存储",503);
            }
            LogEvent(reply.Error==null?"管理":"警告",reply.Message??reply.Error);
            if(managementReceipts.Count>=1024) managementReceipts.Remove(managementReceipts.Keys.First());
            managementReceipts.Add(q.Id,(serialized,reply));
            return reply;
        }
    }

    GameResponse Mutate(GameRequest q)
    {
        if(q.Op=="retry")
        {
            bool good=tables.Problem==null;
            foreach(var room in rooms.Values) good &= room.RetryQuick();
            if(!profits.Retry() || !good || ProfitProblem || TableProblem)
                return GameResponse.Fail("仍有未保存数据，请检查存储",503);
            return new GameResponse { Message="两类数据均已核对" };
        }
        if(q.Op=="cancel")
        {
            if(draining==null || q.Plan!=draining) return GameResponse.Fail("维护计划已变化");
            draining=null;
            RefreshAdmission();
            foreach(var room in rooms.Values) room.NotifyPolicy("维护计划已取消，恢复原房间策略");
            generation++;
            return new GameResponse { Message="已取消维护计划" };
        }
        if(q.Op=="policy")
        {
            var p=q.Policy;
            if (p==null || !p.Valid || p.Max<rooms.Count)
                return GameResponse.Fail("请核对公告内容和房间数量上限",400);
            if (p.Revision!=ops.Policy.Revision) return GameResponse.Fail("策略已被其他人修改，请刷新");
            if(draining!=null && (p.Create!=ops.Policy.Create||p.Join!=ops.Policy.Join||p.Quick!=ops.Policy.Quick))
                return GameResponse.Fail("维护期间暂停开放操作");
            ops.Save(p with { Revision=p.Revision+1 });
            RefreshAdmission();
            if (p.Notice) foreach(var room in rooms.Values) room.NotifyPolicy(p.Message);
            return new GameResponse { Message="策略已保存并生效" };
        }
        if(q.Op is "quickCreate" or "quickEdit" or "quickClose")
        {
            if (q.Table==null) return GameResponse.Fail("缺少牌桌参数",400);
            if (draining!=null || TableProblem) return GameResponse.Fail("正在维护或常驻桌存储异常，暂不能操作");
            var request=q.Table;
            request.Instance=instance;
            request.Op=q.Op;
            request.Id=q.Id;
            // Derive routing and instance from the trusted envelope only.
            var status=ManageQuick(request,new LocalStatus{Ok=true});
            if(!status.Ok) return GameResponse.Fail(status.Message);
            directoryRevision++;
            return new GameResponse { Message=status.Message, Desk=status.Table.Closed ?
                Room.ArchiveSummary(tables.Find(status.Table.Code)):rooms[status.Table.Code].Summary() };
        }
        if(q.Op is not ("plan" or "halt")) return GameResponse.Fail("未知操作",400);
        if(ProfitProblem || TableProblem) return GameResponse.Fail("仍有待保存数据，暂不能停止或重启");
        if(q.Op=="plan")
        {
            if(q.Plan is not ("stop" or "restart") || draining!=null) return GameResponse.Fail("维护计划无效或已存在");
            draining=q.Plan;
            RefreshAdmission();
            generation++;
            foreach(var room in rooms.Values)room.NotifyPolicy(Announcement);
            return new GameResponse { Message="已暂停新进入，等待房间清空" };
        }
        bool force=q.Plan=="force";
        if (force)
        {
            if(q.Confirmation!="强制停服" || draining!=null || q.Version!=generation)
                return GameResponse.Fail("人数、连接或维护状态已变化，请重新核对");
        }
        else if (MustWait || draining!=q.Plan || q.Plan is not ("stop" or "restart"))
            return GameResponse.Fail("仍有玩家、房间或未结束的牌局");
        if (!profits.ProtectExit(out _) || !tables.CanFlush()) return GameResponse.Fail("存储核查失败，服务未停止");
        StopConfirmed();
        return new GameResponse {Message=force?"已确认强制停止":"已完成停服前核查"};
    }
}
