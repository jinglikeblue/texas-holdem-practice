using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Holdem;

namespace Holdem.Server;

// This is the only Windows leaderboard. The room port identifies a participant,
// never a score partition. SQLite is not linked into the Unity client.
internal sealed partial class SharedBoard : IDisposable
{
    internal sealed record Delta(string Nick, long Net);
    internal sealed record Deal(string Board, long Epoch, string Hand, long Time, Delta[] Results);
    internal sealed record Stamp(string Id, long Epoch, long Content, long Members, string Maintenance, string Backup);
    sealed record Registration(string Instance, int Port, int Pid, long Started, string Queue, int Rooms,
        int Shares, string Web, int Holds, string Manual, int Pending);
    sealed record Marker(string Id, string Identity, bool Test);
    readonly string folder, file, outbox;
    readonly int port;
    readonly bool test;
    readonly string instance = Guid.NewGuid().ToString("N");
    readonly Queue<Deal> pending = new();
    readonly FileStream lease, participation;
    readonly Marker marker;
    readonly long started;
    readonly string[] legacyInputs;
    string fault;
    long retryAt;
    bool registrationDirty, disposed;
    int roomCount, shareCount, holdCount;
    string shareOwner = "", holdOwner = "";
    public int Pending => pending.Count;
    public string Instance => instance;
    public string Folder => folder;
    string Backups => Path.Combine(folder, "Backups");
    string MarkerPath => Path.Combine(folder, ".board.identity");
    public bool Healthy => !disposed && fault == null && !registrationDirty && Pending == 0;
    public string Notice => fault ?? (registrationDirty ? "本机服务状态待同步" : Pending != 0 ? "结算待入账，暂缓发牌" : null);

    public SharedBoard(int port, string data, string testRoot = null, string[] legacy = null, bool quickOnly = true)
    {
        this.port = port;
        test = !string.IsNullOrEmpty(testRoot);
        if (!test && !quickOnly) throw new IOException("入座即玩榜不能导入好友房成绩");
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(test ? testRoot : BoardFiles.DefaultRoot));
        file = Path.Combine(folder, "board.sqlite");
        if (test && new[] { BoardFiles.DefaultRoot, BoardFiles.FriendRoot }.Any(root =>
            folder.Equals(root, StringComparison.OrdinalIgnoreCase) ||
            folder.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("隔离测试不得使用正式总榜路径");
        data = Path.GetFullPath(data);
        string live = Path.GetDirectoryName(ProfitBook.DefaultDirectory(port))!;
        if (test && (data.Equals(live, StringComparison.OrdinalIgnoreCase) ||
            data.StartsWith(live + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("隔离测试不得写入正式实例目录");
        // Old deal IDs, outboxes and journals belong exclusively to friend rooms.
        outbox = Path.Combine(data, quickOnly ? "PendingQuick" : "Pending", port.ToString());
        legacyInputs = quickOnly ? [] : LegacyInputs(data, legacy ?? Array.Empty<string>());
        using var self = Process.GetCurrentProcess();
        started = self.StartTime.ToUniversalTime().Ticks;
        string parent = Path.GetDirectoryName(folder);
        if (!test) BoardFiles.PrivateDirectory(parent);
        BoardFiles.PrivateDirectory(folder);
        BoardFiles.PrivateDirectory(data);
        BoardFiles.PrivateDirectory(Path.GetDirectoryName(outbox)!);
        BoardFiles.PrivateDirectory(outbox);
        try
        {
            lease = BoardFiles.Lock(Path.Combine(outbox, ".writer"));
            using var guard = BoardFiles.Lock(Path.Combine(folder, ".startup"), 45);
            string origin = Path.Combine(outbox, ".board");
            bool known = ProfitBook.Exists(origin);
            // A machine marker outside the DB directory also protects an entirely
            // removed Leaderboard folder when a previously unused port starts.
            string machine = Path.Combine(parent, ".quickleaderboard.origin");
            bool existing = !test && ProfitBook.Exists(machine);
            if (ProfitBook.Exists(MarkerPath))
            {
                marker = JsonSerializer.Deserialize<Marker>(File.ReadAllBytes(MarkerPath));
                if (marker == null || marker.Test != test || marker.Identity != BoardFiles.Identity(file) ||
                    known && File.ReadAllText(origin) != marker.Id || existing && File.ReadAllText(machine) != marker.Id)
                    throw new IOException("共享榜身份不符，禁止覆盖");
            }
            else
            {
                if (known || existing || Directory.EnumerateFileSystemEntries(folder).Any(p => Path.GetFileName(p) != ".startup"))
                    throw new IOException("共享榜初始化标记缺失，请核查备份和现有文件");
                string id = Guid.NewGuid().ToString("N");
                using (var create = new BoardDb(file, write:true, create:true))
                {
                    Schema(create, id);
                    create.Commit();
                }
                marker = new Marker(id, BoardFiles.Identity(file), test);
                BoardFiles.Save(MarkerPath, JsonSerializer.SerializeToUtf8Bytes(marker));
            }
            if (!test && !existing) BoardFiles.Save(machine, Encoding.UTF8.GetBytes(marker.Id));
            if (!known) BoardFiles.Save(origin, Encoding.UTF8.GetBytes(marker.Id));
            string active = Path.Combine(folder, ".online");
            if (!ProfitBook.Exists(active)) BoardFiles.Save(active, Array.Empty<byte>());
            participation = File.Open(active, FileMode.Open, FileAccess.Read, FileShare.Read);
            foreach (var path in Directory.EnumerateFiles(outbox, "*.json").OrderBy(p => p))
            {
                if (!ProfitBook.Exists(path)) throw new IOException("待办记录异常");
                var item = JsonSerializer.Deserialize<Deal>(File.ReadAllBytes(path));
                if (item == null || item.Board != marker.Id || Path.GetFileName(path) != item.Hand + ".json")
                    throw new IOException("待办记录身份不符");
                pending.Enqueue(item);
            }
            Register();
            if (Pending > 0) Retry();
        }
        catch { participation?.Dispose(); lease?.Dispose(); throw; }
    }

    static void Schema(BoardDb db, string id)
    {
        db.Run("""
            CREATE TABLE board(id TEXT PRIMARY KEY, schemaNo INTEGER NOT NULL, epoch INTEGER NOT NULL,
              content INTEGER NOT NULL, members INTEGER NOT NULL, maintenance TEXT NOT NULL, owner TEXT NOT NULL,
              backup TEXT NOT NULL);
            CREATE TABLE members(instance TEXT PRIMARY KEY, port INTEGER UNIQUE NOT NULL, pid INTEGER NOT NULL,
              started INTEGER NOT NULL, queue TEXT NOT NULL, rooms INTEGER NOT NULL, shares INTEGER NOT NULL,
              web TEXT NOT NULL, holds INTEGER NOT NULL, manual TEXT NOT NULL, pending INTEGER NOT NULL);
            CREATE TABLE totals(nick TEXT PRIMARY KEY, profit INTEGER NOT NULL, reached INTEGER NOT NULL);
            CREATE TABLE seen(hand TEXT PRIMARY KEY, fingerprint TEXT NOT NULL);
            CREATE TABLE events(hand TEXT PRIMARY KEY REFERENCES seen(hand), moment INTEGER NOT NULL, deltas TEXT NOT NULL);
            CREATE TABLE receipts(id TEXT PRIMARY KEY, op TEXT NOT NULL, epoch INTEGER NOT NULL, path TEXT NOT NULL);
            CREATE TABLE legacy(path TEXT PRIMARY KEY COLLATE NOCASE, port INTEGER NOT NULL, identity TEXT NOT NULL,
              bytes INTEGER NOT NULL, digest TEXT NOT NULL, result TEXT NOT NULL, reason TEXT NOT NULL);
            INSERT INTO board VALUES($0,1,1,0,0,'','','');
            """, id);
    }

    static Stamp ReadStamp(BoardDb db) => db.Rows(
        "SELECT id,epoch,content,members,maintenance,backup FROM board WHERE schemaNo=1",
        r => new Stamp(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetString(4), r.GetString(5))).Single();

    internal BoardDb Open(bool write = false, bool maintenance = false)
    {
        BoardFiles.CheckParents(folder);
        if (!ProfitBook.Exists(MarkerPath) || JsonSerializer.Deserialize<Marker>(File.ReadAllBytes(MarkerPath)) != marker ||
            BoardFiles.Identity(file) != marker.Identity) throw new IOException("共享榜文件缺失或已被替换");
        var db = new BoardDb(file, write);
        try
        {
            var stamp = ReadStamp(db);
            if (stamp.Id != marker.Id || BoardFiles.Identity(file) != marker.Identity)
                throw new IOException("共享榜身份变化");
            if (!maintenance && stamp.Maintenance.Length != 0) throw new IOException("共享榜正在维护，请稍后重试");
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    static List<Registration> Registered(BoardDb db) => db.Rows(
        "SELECT instance,port,pid,started,queue,rooms,shares,web,holds,manual,pending FROM members ORDER BY port",
        r => new Registration(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetInt64(3), r.GetString(4),
            r.GetInt32(5), r.GetInt32(6), r.GetString(7), r.GetInt32(8), r.GetString(9), r.GetInt32(10)));

    static bool? Alive(Registration row)
    {
        try
        {
            using var owner = Process.GetProcessById(row.Pid);
            return !owner.HasExited && owner.StartTime.ToUniversalTime().Ticks == row.Started;
        }
        catch (ArgumentException) { return false; }
        catch (Exception ex) when (BoardFiles.Error(ex)) { return null; }
    }

    void Register()
    {
        using var db = Open(true, maintenance:true);
        if (db.Value<string>("PRAGMA quick_check") != "ok") throw new IOException("共享榜完整性异常");
        var rows = Registered(db);
        RecoverMaintenance(db, rows);
        foreach (var row in rows)
        {
            bool ownQueue = row.Queue.Equals(outbox, StringComparison.OrdinalIgnoreCase);
            // A tray restart reuses the OS process, but has already relinquished
            // its writer handle. The new exclusive lease proves the local handoff.
            bool restarting = ownQueue && row.Port == port && row.Pid == Environment.ProcessId && row.Started == started;
            if (!restarting && Alive(row) != false) continue;
            // Never infer death from an expired timer. Verify the exact process,
            // durable outbox and exclusive writer before retiring a stale entry.
            if (!CanRetire(row, ownQueue)) continue;
            db.Run("DELETE FROM members WHERE instance=$0", row.Instance);
        }
        db.Run("INSERT INTO members VALUES($0,$1,$2,$3,$4,0,0,'',0,'',$5)",
            instance, port, Environment.ProcessId, started, outbox, Pending);
        db.Run("UPDATE board SET members=members+1");
        RegisterLegacy(db);
        db.Commit();
    }

    bool CanRetire(Registration row, bool own)
    {
        try
        {
            BoardFiles.CheckParents(row.Queue);
            if (!ProfitBook.Exists(Path.Combine(row.Queue, ".board")) ||
                File.ReadAllText(Path.Combine(row.Queue, ".board")) != marker.Id) return false;
            using var other = own ? null : BoardFiles.Lock(Path.Combine(row.Queue, ".writer"));
            if (Directory.EnumerateFiles(row.Queue, "*.tmp").Any()) return false;
            var entries = Directory.EnumerateFiles(row.Queue, "*.json").Count();
            if (own) return row.Pending <= entries && entries == Pending;
            return row.Pending == 0 && entries == 0;
        }
        catch (Exception ex) when (BoardFiles.Error(ex)) { return false; }
    }

    // The caller reserves before admitting a new room/holder. For a release,
    // remove the local resource first; failure leaves a conservative blocker.
    public bool Publish(int rooms, int shares, string web, int holds, string manual, bool reserve)
    {
        try
        {
            using var db = Open(true);
            SaveMember(db, rooms, shares, web, holds, manual, Pending);
            db.Commit();
            registrationDirty = false;
        }
        catch (Exception e) when (BoardFiles.Error(e))
        {
            if (reserve) return false;
            registrationDirty = true;
        }
        roomCount = rooms;
        shareCount = shares;
        holdCount = holds;
        shareOwner = web ?? "";
        holdOwner = manual ?? "";
        return !registrationDirty;
    }

    void SaveMember(BoardDb db, int rooms, int shares, string web, int holds, string manual, int due)
    {
        if (db.Run("UPDATE members SET rooms=$0,shares=$1,web=$2,holds=$3,manual=$4,pending=$5 WHERE instance=$6",
            rooms, shares, web ?? "", holds, manual ?? "", due, instance) != 1)
            throw new IOException("共享榜服务登记已变化");
        db.Run("UPDATE board SET members=members+1");
    }

    public long BeginDeal()
    {
        if (!Healthy) return 0;
        try
        {
            using var db = Open();
            if (Sources(db).Any(Changed)) return 0;
            return ReadStamp(db).Epoch;
        }
        catch (Exception e) when (BoardFiles.Error(e))
        {
            fault = "入座即玩盈利榜暂时不可用，暂停发牌";
            retryAt = Environment.TickCount64 + 3000;
            return 0;
        }
    }

    public void Record(string key, TableView result, long when, long epoch)
    {
        if (!result.Settled) return;
        var players = RoomProfitStore.Totals(result);
        Enqueue(new Deal(marker.Id, epoch, key, when, players));
    }

    internal void Enqueue(Deal deal)
    {
        if (!Guid.TryParseExact(deal.Hand, "N", out _)) throw new ArgumentException("无效手牌编号");
        pending.Enqueue(deal);
        Retry();
    }

    static string Fingerprint(Deal deal)
    {
        // Two visitors with the identical name can yield a single zero-net entry.
        if (deal.Results == null || deal.Results.Length is < 1 or > RoomProtocol.MaxSeats ||
            deal.Results.Any(p => p == null || !RoomProtocol.ValidName(p.Nick)) ||
            deal.Results.Select(p => p.Nick).Distinct(StringComparer.Ordinal).Count() != deal.Results.Length ||
            deal.Results.Sum(p => (decimal)p.Net) != 0 || deal.Time < 0 || string.IsNullOrWhiteSpace(deal.Hand))
            throw new IOException("结算不平衡或昵称无效");
        // A zero-sum tie in the old journal may have no verifiable settlement time.
        var canonical = new { Time = deal.Results.Any(p => p.Net != 0) ? deal.Time : 0,
            Players = deal.Results.OrderBy(p => p.Nick, StringComparer.Ordinal) };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical)));
    }

    // Called with a write transaction. Keep the fingerprint when clearing so an
    // old hand cannot return through a copied journal or a delayed retry.
    internal static bool Apply(BoardDb db, Deal deal)
    {
        var stamp = ReadStamp(db);
        if (deal.Board != stamp.Id || deal.Epoch != stamp.Epoch) throw new IOException("拒绝旧代次或其他总榜的结算");
        string fingerprint = Fingerprint(deal);
        var known = db.Value<string>("SELECT fingerprint FROM seen WHERE hand=$0", deal.Hand);
        if (known != null)
        {
            if (known != fingerprint) throw new IOException("同一手牌编号的结算内容冲突");
            return false;
        }
        db.Run("INSERT INTO seen VALUES($0,$1)", deal.Hand, fingerprint);
        db.Run("INSERT INTO events VALUES($0,$1,$2)", deal.Hand, deal.Time, JsonSerializer.Serialize(deal.Results));
        foreach (var delta in deal.Results)
        {
            var old = db.Rows("SELECT profit,reached FROM totals WHERE nick=$0",
                r => (Amount: r.GetInt64(0), Time: r.GetInt64(1)), delta.Nick);
            long balance = checked(old.FirstOrDefault().Amount + delta.Net);
            long reached = old.Count == 0 ? deal.Time : delta.Net == 0 ? old[0].Time : Math.Max(old[0].Time, deal.Time);
            db.Run("INSERT OR REPLACE INTO totals VALUES($0,$1,$2)", delta.Nick, balance, reached);
        }
        db.Run("UPDATE board SET content=content+1");
        return true;
    }

    // Persist before acknowledging a settlement. The original epoch, ID and
    // deltas survive process death. Disk or SQLite failure pauses subsequent deals.
    public bool Retry()
    {
        try
        {
            if (!ProfitBook.Exists(Path.Combine(outbox, ".board")) || File.ReadAllText(Path.Combine(outbox, ".board")) != marker.Id)
                throw new IOException("待办目录异常，成绩未保存");
            // Persist all newly settled rooms even if a previous event is blocked.
            foreach (var item in pending)
            {
                string path = Path.Combine(outbox, item.Hand + ".json");
                var encoded = JsonSerializer.SerializeToUtf8Bytes(item);
                if (!ProfitBook.Exists(path)) BoardFiles.Save(path, encoded);
                if (!File.ReadAllBytes(path).SequenceEqual(encoded)) throw new IOException("待入账记录内容冲突");
            }
            while (pending.TryPeek(out var deal))
            {
                string path = Path.Combine(outbox, deal.Hand + ".json");
                using (var db = Open(true))
                {
                    Apply(db, deal);
                    SaveMember(db, roomCount, shareCount, shareOwner, holdCount, holdOwner, pending.Count - 1);
                    db.Commit();
                }
                File.Delete(path);
                pending.Dequeue();
            }
            if (registrationDirty) Publish(roomCount, shareCount, shareOwner, holdCount, holdOwner, false);
            using var check = Open();
            fault = null;
            return !registrationDirty;
        }
        catch (Exception e) when (BoardFiles.Error(e))
        {
            fault = e is SqliteException ? "共享榜暂时不可写，结算待入账" : "成绩未确认，暂停发牌并核查共享榜和待办目录";
            Console.Error.WriteLine(fault + " " + e.Message);
            if (Pending > 0) Publish(roomCount, shareCount, shareOwner, holdCount, holdOwner, false);
            retryAt = Environment.TickCount64 + 3000;
            return false;
        }
    }

    public void RetryIfDue(long now)
    {
        if (!Healthy && now >= retryAt)
        {
            retryAt = now + 3000;
            Retry();
        }
    }

    public bool ProtectExit(out string reason)
    {
        if (!Healthy && !Retry()) { reason = Notice; return false; }
        try
        {
            using var db = Open();
            if (Directory.EnumerateFiles(outbox, "*.json").Any() || Directory.EnumerateFiles(outbox, "*.tmp").Any())
                throw new IOException("待入账数据需要核对");
            reason = null;
            return true;
        }
        catch (Exception e) when (BoardFiles.Error(e))
        {
            reason = "无法核实共享榜与待写成绩，暂缓退出";
            return false;
        }
    }

    public RoomMessage Rankings()
    {
        using var db = Open();
        if (Sources(db).Any(Changed))
            return new RoomMessage { Type = "error", BoardScope = "machine", Message = "本机旧成绩待核对，请先完成合并预览" };
        var stamp = ReadStamp(db);
        var rows = Top(db);
        return new RoomMessage { Type = "leaders", BoardScope = "machine", BoardEpoch = stamp.Epoch,
            BoardVersion = stamp.Content, Leaders = rows };
    }

    static ProfitEntry[] Top(BoardDb db) => db.Rows(
        "SELECT nick,profit FROM totals WHERE profit>0 ORDER BY profit DESC,reached,nick COLLATE ORDINAL_TEXT LIMIT $0",
        r => new ProfitEntry { Nick = r.GetString(0), Profit = r.GetInt64(1) }, RoomProtocol.RankingLimit).ToArray();

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try
        {
            if (Pending > 0 || registrationDirty) return;
            using var db = Open(true);
            db.Run("DELETE FROM members WHERE instance=$0", instance);
            db.Run("UPDATE board SET members=members+1");
            db.Commit();
        }
        catch (Exception e) when (BoardFiles.Error(e)) { Console.Error.WriteLine("保留服务登记供下次核对 " + e.Message); }
        finally { participation?.Dispose(); lease?.Dispose(); }
    }
}
