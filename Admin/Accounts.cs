using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Holdem.Management;

namespace Holdem.Admin;

// Only salted password verifiers live on disk. The first-use account is
// restricted to the provisioned operator source, even if its password is known.
internal sealed record Credential(string Name, string Salt, string Verifier)
{
    public const int Iterations = 600000;
    public bool WellFormed => !string.IsNullOrWhiteSpace(Name) && Salt?.Length==32 &&
        Verifier?.Length==64 && Salt.All(Uri.IsHexDigit) && Verifier.All(Uri.IsHexDigit);
    static byte[] Derive(string password, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
    public static Credential Create(string name, string password)
    {
        byte[] salt=RandomNumberGenerator.GetBytes(16);
        return new Credential(name,Convert.ToHexString(salt),Convert.ToHexString(Derive(password,salt)));
    }
    public bool Matches(string password) => CryptographicOperations.FixedTimeEquals(
        Derive(password,Convert.FromHexString(Salt)),Convert.FromHexString(Verifier));
}

internal sealed record IdentityState(string Release, Credential Owner, string SetupSource, Credential Observer = null)
{
    public bool Initial => Owner.Name=="admin";
}
internal sealed record LoginInput(string Name,string Password,string Confirm);
internal sealed record Session(string Key,string Csrf,string Name,string Role,long Created)
{
    public long Seen { get; set; } = Created;
    public bool HasAccess => Role is "admin" or "observer";
}
internal sealed class Rejected(string reason,int code=400) : Exception(reason)
{
    public int Status => code;
}

internal sealed class Accounts
{
    readonly object gate = new();
    readonly string file;
    readonly Dictionary<string,Session> sessions = new();
    readonly Dictionary<string,(long Since,int Count)> failures = new();
    const string Cookie = "__Secure-holdem-console";
    static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);
    static readonly Version Version = typeof(Accounts).Assembly.GetName().Version;
    static string Id() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public Accounts(string dir)
    {
        file=Path.Combine(dir,"identity.json");
        try
        {
            var state=Read();
            // Upgrading never implicitly changes the account. Track the
            // highest deployed version to prevent a same-version reinitialisation.
            if (System.Version.Parse(state.Release)<Version)
                Wire.Save(file,state with {Release=Version.ToString()});
        }
        catch(Rejected) { Console.Error.WriteLine("账号存储未就绪，已阻止登录"); }
    }

    public static void Provision(string directory)
    {
        // Deployment-time only. No reset route, temporary login codes or
        // automatic fallback exists. A reset needs an explicitly labelled
        // higher release and an offline operation with exclusive file access.
        string file=Path.Combine(directory,"identity.json");
        var seed=JsonSerializer.Deserialize<IdentityState>(Console.ReadLine()??"",Wire.Json);
        if (seed?.Owner?.WellFormed!=true || !seed.Initial || seed.Observer!=null ||
            !IPAddress.TryParse(seed.SetupSource,out _)) throw new InvalidDataException("初始化参数无效");
        string marker=Path.Combine(directory,"provisioned");
        if(File.Exists(file)||File.Exists(marker))
        {
            if (!File.Exists(file)||!File.Exists(marker)) throw new InvalidOperationException("存储不一致，请核查备份");
            var prior=Wire.Read<IdentityState>(file);
            var flag=typeof(Accounts).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(m=>m.Key=="ExplicitIdentityReset")?.Value;
            if (flag!=Version.ToString(3)||System.Version.Parse(prior.Release)>=Version)
                throw new InvalidOperationException("常规升级保留原账号，未重置");
        }
        else using(File.Open(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { }
        Wire.Save(file,seed with {Release=Version.ToString()});
    }

    IdentityState Read()
    {
        try
        {
            var state=Wire.Read<IdentityState>(file);
            if (!System.Version.TryParse(state.Release,out _) || state.Owner?.WellFormed!=true ||
                state.Initial && !IPAddress.TryParse(state.SetupSource,out _) ||
                state.Observer!=null && !state.Observer.WellFormed ||
                !File.Exists(Path.Combine(Path.GetDirectoryName(file)!,"provisioned")))
                throw new InvalidDataException();
            return state;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        { throw new Rejected("账号存储异常，暂不能登录",503); }
    }

    static bool Expired(Session s) => Now-s.Seen>=Idle.TotalSeconds ||
        Now-s.Created>=(s.Role=="setup"?600:s.HasAccess?43200:1800);

    Session Issue(HttpContext ctx,string name,string role)
    {
        foreach (var item in sessions.Where(p=>Expired(p.Value)).ToArray()) sessions.Remove(item.Key);
        if (sessions.Count>=4096) throw new Rejected("连接过多，请稍后重试",429);
        var session=new Session(Id(),Id(),name,role,Now);
        sessions.Add(session.Key,session);
        ctx.Response.Cookies.Append(Cookie,session.Key,new CookieOptions {
            Path="/admin/", Secure=true, HttpOnly=true, SameSite=SameSiteMode.Strict, IsEssential=true
        });
        return session;
    }

    public Session Identify(HttpContext ctx,bool issue)
    {
        lock (gate)
        {
            if (ctx.Request.Cookies.TryGetValue(Cookie,out var key) && sessions.TryGetValue(key,out var found))
            {
                if (!Expired(found))
                {
                    // Background monitor polling alone does not extend a session.
                    if (ctx.Request.Headers["X-Console-Active"]=="1" && found.HasAccess) found.Seen=Now;
                    return found;
                }
                sessions.Remove(key);
            }
            if (issue) return Issue(ctx,"","guest");
            throw new Rejected("请先登录",401);
        }
    }

    public object State(Session session,string source)
    {
        lock (gate)
        {
            var state=Read();
            bool allowed=!state.Initial||state.SetupSource==source;
            return new {
                session.Role,session.Csrf,session.Name, initial=state.Initial, allowed,
                observer=session.Role=="admin"?state.Observer?.Name:null,
                version=Version.ToString(3), protocol=RoomProtocol.Version
            };
        }
    }

    void Limit(string source)
    {
        long now=Now;
        if(failures.Count>4096)
            foreach(var k in failures.Where(p=>now-p.Value.Since>=300).ToArray())failures.Remove(k.Key);
        if(!failures.TryGetValue(source,out var item)||now-item.Since>=300) item=(now,0);
        if(item.Count>=8) throw new Rejected("连续失败次数过多，请五分钟后再试",429);
        failures[source]=(item.Since,item.Count+1);
    }

    static string Clean(string value) => (value??"").Normalize(NormalizationForm.FormKC).Trim();
    static void Validate(LoginInput input,string name)
    {
        if (name.Length is <1 or >40 || name.Equals("admin",StringComparison.OrdinalIgnoreCase) ||
            name.Any(c=>char.IsControl(c)||char.IsSurrogate(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format))
            throw new Rejected("请输入有效新用户名，不能使用 admin 或其大小写变体");
        if (string.IsNullOrWhiteSpace(input.Password) || input.Password.Length>256)
            throw new Rejected("请输入新密码");
        if (input.Password!=input.Confirm) throw new Rejected("两次输入的密码不一致");
    }

    public Session Change(HttpContext ctx,string action,Session session,LoginInput login,string source)
    {
        lock (gate)
        {
            if(!sessions.ContainsKey(session.Key)||Expired(session)) throw new Rejected("会话已失效，请重新登录",401);
            if(action=="logout")
            {
                sessions.Remove(session.Key);
                ctx.Response.Cookies.Delete(Cookie,new CookieOptions{Path="/admin/",Secure=true,HttpOnly=true,SameSite=SameSiteMode.Strict});
                return null;
            }
            if(login==null)throw new Rejected("缺少账号信息");
            var state=Read();
            string name=Clean(login.Name);
            if(action=="login")
            {
                if(session.Role!="guest")throw new Rejected("请先退出当前账号",403);
                if(state.Initial&&source!=state.SetupSource)throw new Rejected("初始化仅限指定运维来源",403);
                Limit(source);
                var check=state.Observer?.Name==name?state.Observer:state.Owner;
                if(string.IsNullOrEmpty(login.Password)||login.Password.Length>256||!check.Matches(login.Password)||check.Name!=name)
                    throw new Rejected("用户名或密码不正确",401);
                failures.Remove(source);
                sessions.Remove(session.Key);
                return Issue(ctx,name,state.Initial?"setup":check==state.Observer?"observer":"admin");
            }
            if(action=="setup")
            {
                if(!state.Initial||session.Role!="setup"||state.SetupSource!=source)
                    throw new Rejected("首次设置已结束或无权操作",403);
                Validate(login,name);
                if(state.Owner.Matches(login.Password))throw new Rejected("请勿沿用初始密码");
                // Persist both changes in a single atomic replacement. Revoke
                // every bootstrap session before issuing the new owner session.
                Wire.Save(file,new IdentityState(Version.ToString(),Credential.Create(name,login.Password),null));
                sessions.Clear();
                return Issue(ctx,name,"admin");
            }
            if(action=="observer")
            {
                if(session.Role!="admin")throw new Rejected("权限不足",403);
                if(state.Observer!=null)throw new Rejected("观察员账号已设置",409);
                Validate(login,name);
                if(name.Equals(state.Owner.Name,StringComparison.OrdinalIgnoreCase)) throw new Rejected("用户名已占用");
                if(state.Owner.Matches(login.Password))throw new Rejected("请使用独立的观察员密码");
                Wire.Save(file,state with {Observer=Credential.Create(name,login.Password)});
                return session;
            }
            throw new Rejected("操作不存在",404);
        }
    }
}
