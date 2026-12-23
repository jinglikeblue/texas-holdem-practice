using System.Diagnostics;
using Activity = Holdem.Management.Activity;
using System.Runtime.InteropServices;
using System.Text.Json;
using Holdem.Management;

namespace Holdem.Admin;

// Read host and process usage at the same boundary as the room sample.
internal sealed record Capacity(long Used, long Total, long Free);
internal sealed record Reading(long At,int? Online,int? Rooms,int? Sockets,double? Cpu,Capacity Ram,Capacity Disk);
internal sealed class ResourceSampler
{
    long lastCpu, lastAt, lastStart;

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryInfo
    {
        public uint Size, Load;
        public ulong Total, Available, Page, FreePage, Virtual, FreeVirtual, Extended;
    }
    [DllImport("kernel32.dll")]
    static extern bool GlobalMemoryStatusEx(ref MemoryInfo result);

    static Capacity Memory()
    {
        if (OperatingSystem.IsLinux())
        {
            long total=0,free=0;
            foreach (string line in File.ReadLines("/proc/meminfo"))
            {
                if(!line.StartsWith("MemTotal:")&&!line.StartsWith("MemAvailable:"))continue;
                if(!long.TryParse(line.Split(' ',StringSplitOptions.RemoveEmptyEntries)[1],out long k))return null;
                if(line.StartsWith("MemTotal:"))total=k*1024;else free=k*1024;
            }
            return total>0 && free>0? new(total-free,total,free):null;
        }
        if(OperatingSystem.IsWindows())
        {
            var m=new MemoryInfo{Size=(uint)Marshal.SizeOf<MemoryInfo>()};
            if(GlobalMemoryStatusEx(ref m)&&m.Total>0)
                return new((long)(m.Total-m.Available),(long)m.Total,(long)m.Available);
        }
        return null;
    }

    static Capacity Disk(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        // The data directory can be a separate mount with restricted contents.
        // Find the longest enclosing mount without enumerating player files.
        string full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path))+Path.DirectorySeparatorChar;
        var drive=DriveInfo.GetDrives().Where(d=>full.StartsWith(d.Name,StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(d=>d.Name.Length).FirstOrDefault();
        if (drive==null||drive.TotalSize<=0) return null;
        long total=drive.TotalSize,free=drive.TotalFreeSpace;
        return new(total-free,total,free);
    }

    public Reading Sample(long now,GameInfo info,Desk[] rooms,bool stopped,string data)
    {
        Capacity ram=null,disk=null;
        try { ram=Memory(); } catch(Exception e) when(e is IOException or UnauthorizedAccessException) { }
        try { disk=Disk(data); } catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException) { }
        double? cpu=null;
        if(info!=null)
        {
            if (lastStart==info.Started && now-lastAt>=1000 && info.CpuMs>=lastCpu)
                cpu=Math.Round(Math.Clamp(100d*(info.CpuMs-lastCpu)/((now-lastAt)*Math.Max(1,info.Processors)),0,100),2);
            if(lastStart!=info.Started || now-lastAt>=1000)
            {
                lastAt=now;
                lastCpu=info.CpuMs;
                lastStart=info.Started;
            }
        }
        return new Reading(now,stopped?0:info?.Players,stopped?0:rooms?.Count(t=>!t.Closed),stopped?0:info?.WebSockets,cpu,ram,disk);
    }
}

internal sealed record AuditEntry(long At,string Who,string Kind,string Message,bool Ok);
internal sealed class History
{
    readonly object gate=new();
    readonly Queue<Reading> samples=new();
    readonly Queue<AuditEntry> audit=new();
    readonly Queue<Activity> events=new();
    readonly string dir;
    string source;
    long lastGameEvent;
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public History(string state)
    {
        dir=state;
        foreach (var row in Tail<Reading>("samples",17280).Where(t=>Now-t.At<=86400000))samples.Enqueue(row);
        foreach (var row in Tail<AuditEntry>("audit",1000))audit.Enqueue(row);
        foreach (var row in Tail<Activity>("events",500))events.Enqueue(row);
        if(events.Count>0)lastGameEvent=events.Max(x=>x.At);
    }

    string PathFor(string name)=>Path.Combine(dir,name+".jsonl");
    IEnumerable<T> Tail<T>(string key, int count) where T:class
    {
        string path=PathFor(key);
        if(!File.Exists(path))yield break;
        foreach(string line in File.ReadLines(path).TakeLast(count))
        {
            T item=null;
            try{item=JsonSerializer.Deserialize<T>(line,Wire.Json);}catch(JsonException){}
            if(item!=null)yield return item;
        }
    }

    void Write<T>(string key,T data,Queue<T> queue,int keep)
    {
        var path=PathFor(key);
        if(File.Exists(path)&&new FileInfo(path).Length>12*1024*1024)
        {
            var previous=path+".previous";
            File.Move(path,previous,true);
            if (key=="samples")File.WriteAllLines(path,queue.Select(s=>JsonSerializer.Serialize(s,Wire.Json)));
        }
        File.AppendAllText(path,JsonSerializer.Serialize(data,Wire.Json)+"\n");
        queue.Enqueue(data);
        while(queue.Count>keep)queue.Dequeue();
    }

    public void Sample(Reading r,GameInfo game)
    {
        lock(gate)
        {
            if(samples.Count==0||r.At-samples.Last().At>=4500)Write("samples",r,samples,17280);
            if(game==null)return;
            if(source!=null&&source!=game.Instance) lastGameEvent=0;
            source=game.Instance;
            long cursor=lastGameEvent;
            foreach(var row in game.Events.Reverse())
            {
                if(row.At<=cursor)continue;
                Write("events",row,events,500);
                lastGameEvent=Math.Max(lastGameEvent,row.At);
            }
        }
    }

    public void Record(string actor,string category,string message,bool success=true)
    {
        // Only allowlisted summaries reach the audit store. Never record
        // request bodies, attempted passwords, card frames or session data.
        lock(gate)Write("audit",new AuditEntry(Now,actor,category,message,success),audit,1000);
    }

    public Reading[] Trend(int hours)
    {
        lock(gate)
        {
            long min=Now-hours*3600000L;
            return samples.Where(s=>s.At>=min).GroupBy(s=>s.At/(hours*15000L)).Select(g=>g.Last()).ToArray();
        }
    }
    public AuditEntry[] Audit() { lock(gate)return audit.Reverse().ToArray(); }
    public Activity[] Events() { lock(gate)return events.Reverse().ToArray(); }
}

// Only fixed commands on one systemd unit can be invoked. There is no API
// for service names, shell commands, arguments or arbitrary file paths.
internal class UnitControl
{
    public const string Unit="holdem.service";
    public virtual Task<string> State() => Run("is-active");
    public virtual Task<string> Stop() => Run("stop");
    public virtual Task<string> Start() => Run("start");
    static async Task<string> Run(string verb)
    {
        if (!OperatingSystem.IsLinux()) return "unknown";
        bool inspect=verb=="is-active";
        var options=new ProcessStartInfo(inspect?"/usr/bin/systemctl":"/usr/bin/sudo"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        if(!inspect){options.ArgumentList.Add("-n");options.ArgumentList.Add("/usr/bin/systemctl");}
        options.ArgumentList.Add(verb);
        options.ArgumentList.Add(Unit);
        using var p=Process.Start(options);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var task=p.StandardOutput.ReadToEndAsync(deadline.Token);
        await p.WaitForExitAsync(deadline.Token);
        var output=(await task).Trim();
        if(!inspect&&p.ExitCode!=0)throw new Rejected("系统服务操作未完成，请核对服务权限与运行日志",503);
        return output;
    }
}
