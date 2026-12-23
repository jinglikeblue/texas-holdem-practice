using System.Net;
using System.Text;
using System.Text.Json;
using Holdem;
using Holdem.Admin;
using Holdem.Management;

// No automatic initial account is compiled into or served with this binary.
// Provisioning is a local publish step; a normal start never resets identity.
var builder=WebApplication.CreateBuilder(new WebApplicationOptions {Args=args,ContentRootPath=AppContext.BaseDirectory});
var cfg=builder.Configuration;
var state=Path.GetFullPath(cfg["state-dir"]??"/var/lib/holdem-admin");
if(!Directory.Exists(state))throw new DirectoryNotFoundException("管理服务数据目录不存在");
using var exclusive=new FileStream(Path.Combine(state,"instance.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
if (cfg["provision"]=="first-release")
{
    Accounts.Provision(state);
    return;
}
var origin=(cfg["site"]??"").TrimEnd('/');
if(!BootSettings.Site(origin)||!origin.StartsWith("https://",StringComparison.Ordinal))
    throw new InvalidOperationException("管理服务需要受信任的 HTTPS 站点根地址");
var options=new AdminSettings(origin,cfg.GetValue("port",18789),state,ControlLink.Read(cfg["control-link"]));
if (options.Port==options.Link.Port) throw new InvalidOperationException("管理与控制端口冲突");
builder.WebHost.ConfigureKestrel(k=>{
    k.Listen(IPAddress.Loopback,options.Port);
    k.Limits.MaxRequestBodySize=24576;
    k.AddServerHeader=false;
});
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(_=>new History(state));
builder.Services.AddSingleton(_=>new Accounts(state));
builder.Services.AddSingleton<UnitControl>();
builder.Services.AddSingleton<ConsoleHost>();
builder.Services.AddHostedService(sp=>sp.GetRequiredService<ConsoleHost>());
await using var app=builder.Build();
var history=app.Services.GetRequiredService<History>();
var users=app.Services.GetRequiredService<Accounts>();
var engine=app.Services.GetRequiredService<ConsoleHost>();
history.Record("系统","服务","管理服务已启动");
// Browser responses include anonymous projections with read-only properties.
// RoomServer IPC uses fields and omits computed properties.
var publicJson=new JsonSerializerOptions(Wire.Json){IgnoreReadOnlyProperties=false};

app.Use(async(ctx,next)=>{
    var request=ctx.Request;
    var response=ctx.Response;
    response.Headers.CacheControl="no-store, private";
    response.Headers.Pragma="no-cache";
    response.Headers["X-Frame-Options"]="DENY";
    response.Headers["X-Content-Type-Options"]="nosniff";
    response.Headers["Referrer-Policy"]="no-referrer";
    response.Headers["Content-Security-Policy"]="default-src 'none'; connect-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
    string ip=request.Headers["X-Forwarded-For"].ToString();
    try
    {
        if(ctx.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote) ||
            !string.Equals("https://"+request.Host.Value,origin,StringComparison.OrdinalIgnoreCase) ||
            request.Headers["X-Forwarded-Proto"]!="https" || !IPAddress.TryParse(ip,out var real))
            throw new Rejected("请通过指定的 HTTPS 管理入口访问",403);
        if (request.Path=="/admin")
        {
            response.StatusCode=308; response.Headers.Location="/admin/"; return;
        }
        if(!request.Path.StartsWithSegments("/admin/api",out var tail))
        {
            await next(ctx);
            return;
        }

        string op=tail.Value.Trim('/');
        bool post=HttpMethods.IsPost(request.Method);
        if(!post && !HttpMethods.IsGet(request.Method)) throw new Rejected("请求方法无效",405);
        Session user=users.Identify(ctx,!post&&op=="session");
        if(post)
        {
            if(!string.Equals(request.Headers.Origin,origin,StringComparison.OrdinalIgnoreCase)||
                request.Headers["X-CSRF-Token"]!=user.Csrf || !request.HasJsonContentType())
                throw new Rejected("来源或请求校验失败，请刷新",403);
        }
        string source=real.ToString();
        Task Reply(object data)=>response.WriteAsJsonAsync(data,publicJson);
        if(!post && op=="session"){await Reply(users.State(user,source));return;}
        if(post&&op is "login" or "setup" or "logout" or "observer")
        {
            try
            {
                var input=op=="logout"?null:await request.ReadFromJsonAsync<LoginInput>(Wire.Json);
                var current=users.Change(ctx,op,user,input,source);
                string action=op switch {
                    "logout"=>"已退出","login"=>"登录成功","observer"=>"已创建观察员",_=>"完成首次设置，已停用初始账号"};
                history.Record(current?.Name??user.Name,"访问",action);
                if(current==null)await Reply(new {ok=true});
                else await Reply(users.State(current,source));
            }
            catch(Rejected e)
            {
                if(e.Status!=429)history.Record(user.HasAccess?user.Name:"访客","访问","登录或账号操作被拒绝",false);
                throw;
            }
            return;
        }
        if(!user.HasAccess) throw new Rejected("请先完成登录与账号设置",user.Role=="setup"?403:401);
        bool owner=user.Role=="admin";
        if(!post && op=="snapshot")
        {
            var result=await engine.Fetch(request.Query["refresh"]=="1");
            int hours=int.TryParse(request.Query["hours"],out int range)&&range is 1 or 6 or 24?range:1;
            if(!owner)
            {
                // No boot paths, audit details, mutation stamps or accounts
                // are needed to inspect the observer's public summaries.
                result=result with {
                    Config=null, Game=result.Game is null?null:result.Game with{
                        Boot=null,Policy=null,Instance=null,Events=null,Data=null,Web=null
                    },
                    Rooms=result.Rooms.Select(d=>d with{Stamp=0,Closure=null}).ToArray()
                };
            }
            await Reply(new { snapshot=result,history=history.Trend(hours),host=Environment.MachineName,
                platform=System.Runtime.InteropServices.RuntimeInformation.OSDescription,port=options.Port });
            return;
        }
        if(!owner)throw new Rejected("观察员只有查看权限",403);
        switch(op)
        {
            case "execute" when post:
                var mutation=await request.ReadFromJsonAsync<Mutation>(Wire.Json);
                await Reply(new {message=await engine.Execute(user.Name,mutation)});
                return;
            case "events" when !post: await Reply(history.Events());return;
            case "audit" when !post: await Reply(history.Audit());return;
            case "report" or "export" when !post:
                var (desk,rows,participants)=await engine.Report(request.Query["code"]);
                if(op=="export")
                {
                    var report=new RoomScores(desk.Id,desk.Hand,rows,
                        participants.Where(p=>!p.Spectating).ToArray(),participants.Where(p=>p.Spectating).ToArray());
                    var csv=Encoding.UTF8.GetBytes("\uFEFF"+report.ToCsv());
                    history.Record(user.Name,"导出","导出常驻桌 #"+desk.Id+" 的积分明细");
                    response.Headers.ContentDisposition="attachment; filename=room-"+desk.Id+".csv";
                    response.ContentType="text/csv; charset=utf-8";
                    await response.Body.WriteAsync(csv);return;
                }
                await Reply(new {desk,rows,participants});return;
            default:throw new Rejected("接口不存在",404);
        }
    }
    catch(Exception e) when(!response.HasStarted)
    {
        int status=e is Rejected error?error.Status:e is JsonException or BadHttpRequestException?400:503;
        response.StatusCode=status;
        await response.WriteAsJsonAsync(new {error=e is Rejected?e.Message:status==400?"提交格式无效":"管理服务暂不可用，请检查配置与存储"},publicJson);
    }
});
// Serve only the explicit public UI files. No generic directory or SPA fallback.
app.MapGet("/admin/",()=>Results.File(Path.Combine(AppContext.BaseDirectory,"wwwroot","index.html"),"text/html; charset=utf-8"));
app.MapGet("/admin/assets/{asset}",(string asset)=>asset is "app.js" or "app.css" ?
    Results.File(Path.Combine(AppContext.BaseDirectory,"wwwroot","assets",asset),
        asset.EndsWith(".js")?"text/javascript; charset=utf-8":"text/css; charset=utf-8"):Results.NotFound());
await app.RunAsync();
