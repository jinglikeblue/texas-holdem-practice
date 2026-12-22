using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Holdem;

namespace Holdem.Server;

// Older JSONL lines are absolute balances, not independent deltas. Each source
// gets its own running balance before any cross-file duplicate test is made.
internal sealed partial class SharedBoard
{
    sealed record OldHand(string Hand, ProfitBook.Standing[] Players);
    sealed record Source(string Path, int Port, string Identity, long Bytes, string Digest, string Result, string Reason);
    sealed record Plan(Source[] Sources, List<Deal> Deals, string Token, string Result, string Text, bool Exclusions, string Block);

    string[] LegacyInputs(string data, string[] additional)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string dir)
        {
            string path = Path.GetFullPath(dir);
            if (path.Split(Path.DirectorySeparatorChar).Any(p => p.Equals("Backups", StringComparison.OrdinalIgnoreCase))) return;
            BoardFiles.CheckParents(path);
            paths.Add(Path.Combine(path, "profits.jsonl"));
        }
        // Never enumerate backups, arbitrary test ports or other users' profiles.
        if (!test)
            foreach (int p in new[] { 18763, 18788, 18789, 18790 })
            {
                string path = ProfitBook.DefaultDirectory(p);
                if (Directory.Exists(path) && !Directory.Exists(Path.Combine(path, "Pending")) ||
                    File.Exists(Path.Combine(path, "profits.jsonl"))) Add(path);
            }
        if (File.Exists(Path.Combine(data, "profits.jsonl")) || Directory.Exists(Path.Combine(data, "Backups"))) Add(data);
        foreach (var dir in additional)
            if (!string.IsNullOrWhiteSpace(dir)) Add(dir);
        return paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    static List<Source> Sources(BoardDb db) => db.Rows(
        "SELECT path,port,identity,bytes,digest,result,reason FROM legacy ORDER BY path",
        r => new Source(r.GetString(0), r.GetInt32(1), r.GetString(2), r.GetInt64(3), r.GetString(4), r.GetString(5), r.GetString(6)));

    static void SaveSource(BoardDb db, Source s) => db.Run("INSERT OR REPLACE INTO legacy VALUES($0,$1,$2,$3,$4,$5,$6)",
        s.Path, s.Port, s.Identity, s.Bytes, s.Digest, s.Result, s.Reason);

    void RegisterLegacy(BoardDb db)
    {
        var rows = Sources(db);
        foreach (var path in legacyInputs)
        {
            if (rows.Any(s => string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
            int.TryParse(Path.GetFileName(Path.GetDirectoryName(path)), out int p);
            if (string.Equals(Path.GetDirectoryName(path), Path.GetDirectoryName(Path.GetDirectoryName(outbox)), StringComparison.OrdinalIgnoreCase)) p = port;
            bool empty = ProfitBook.Exists(path) && new FileInfo(path).Length == 0 &&
                !Directory.Exists(Path.Combine(Path.GetDirectoryName(path), "Backups"));
            SaveSource(db, new Source(path, p, "", 0, "", empty ? "empty" : "pending", ""));
        }
    }

    static bool Changed(Source s)
    {
        if (s.Result == "pending") return true;
        if (!ProfitBook.Exists(s.Path)) return s.Result != "excluded" || s.Bytes != -1;
        var file = new FileInfo(s.Path);
        if (file.Length != s.Bytes) return true;
        if (s.Result == "empty") return false;
        return SourceIdentity(s.Path) != s.Identity;
    }

    static string SourceIdentity(string path) => BoardFiles.Identity(path) + "/" + File.GetLastWriteTimeUtc(path).Ticks;
    static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    static List<Deal> ParseLegacy(byte[] bytes, Stamp stamp)
    {
        if (bytes.Length == 0 || bytes[^1] != (byte)'\n') throw new IOException("流水截断或上次清空边界不明");
        using var input = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true));
        var balances = new Dictionary<string, ProfitBook.Standing>(StringComparer.Ordinal);
        var deals = new List<Deal>();
        while (input.ReadLine() is string line)
        {
            var hand = JsonSerializer.Deserialize<OldHand>(line);
            if (hand?.Players == null || string.IsNullOrWhiteSpace(hand.Hand) ||
                hand.Players.Length is < 2 or > RoomProtocol.MaxSeats) throw new IOException("旧流水手牌无效");
            var entries = new List<Delta>();
            long? when = null;
            foreach (var row in hand.Players)
            {
                if (row == null || !RoomProtocol.ValidName(row.Nick) || row.Reached < 0)
                    throw new IOException("旧昵称或达成时间无效");
                balances.TryGetValue(row.Nick, out var before);
                long net = checked(row.Profit - (before?.Profit ?? 0));
                if (net is < -2147483648L or > 2147483647L) throw new IOException("缺少起始余额");
                if (net != 0 || before == null)
                {
                    if (when.HasValue && row.Reached != when.Value) throw new IOException("结算时间冲突或缺少起始余额");
                    when = row.Reached;
                }
                else if (row.Reached != before.Reached) throw new IOException("零净额达成时间异常");
                entries.Add(new Delta(row.Nick, net));
                balances[row.Nick] = row;
            }
            var deal = new Deal(stamp.Id, stamp.Epoch, hand.Hand, when ?? 0, entries.ToArray());
            Fingerprint(deal);
            deals.Add(deal);
        }
        return deals;
    }

    static string Summary(BoardDb db)
    {
        var rows = db.Rows("SELECT nick,profit,reached FROM totals ORDER BY nick",
            r => new ProfitBook.Standing(r.GetString(0), r.GetInt64(1), r.GetInt64(2)));
        if (rows.Sum(r => (decimal)r.Profit) != 0) throw new IOException("余额核对失败");
        return Sha(JsonSerializer.SerializeToUtf8Bytes(new { Rows = rows, Top = Top(db),
            Count = db.Value<long>("SELECT count(*) FROM events") }));
    }

    // Lock all source files until the final comparison and write transaction.
    // Exclusions are recorded individually, never inferred from an empty top 100.
    Plan PlanImport(BoardDb db, List<FileStream> locked)
    {
        var stamp = ReadStamp(db);
        var members = Registered(db);
        var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(p => p.Port).ToHashSet();
        var lines = new List<string>();
        var items = new List<Source>();
        var deals = new List<Deal>();
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        int repeats = 0;
        string block = null;
        foreach (var source in Sources(db))
        {
            if (!Changed(source)) continue;
            string directory = Path.GetDirectoryName(source.Path)!;
            string identity = "", label = source.Port > 0 ? source.Port.ToString() : Path.GetFileName(directory);
            byte[] bytes = null;
            if (source.Port > 0 && listeners.Contains(source.Port) && members.All(m => m.Port != source.Port))
            {
                block = "旧服务仍在运行，请先核实并关闭旧服务";
                lines.Add(label + " · 仍在监听，禁止合并");
                continue;
            }
            try
            {
                BoardFiles.CheckParents(directory);
                if (!ProfitBook.Exists(source.Path)) throw new IOException("缺少逐手流水，暂不能自动合并");
                var read = new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                locked.Add(read);
                identity = SourceIdentity(source.Path);
                bytes = new byte[checked((int)read.Length)];
                read.ReadExactly(bytes);
                if (File.Exists(Path.Combine(directory, ".clear.pending")) ||
                    source.Result == "excluded" ||
                    source.Bytes > 0 && (bytes.Length < source.Bytes || Sha(bytes[..(int)source.Bytes]) != source.Digest))
                    throw new IOException("历史清榜边界不明");
                var parsed = ParseLegacy(bytes, stamp);
                foreach (var deal in parsed)
                {
                    string hash = Fingerprint(deal);
                    string previous = known.GetValueOrDefault(deal.Hand) ??
                        db.Value<string>("SELECT fingerprint FROM seen WHERE hand=$0", deal.Hand);
                    if (previous != null)
                    {
                        if (previous != hash) block = "同一手牌编号内容冲突，请核实来源";
                        else repeats++;
                    }
                    else { known.Add(deal.Hand, hash); deals.Add(deal); }
                }
                int names = parsed.SelectMany(d => d.Results).Select(p => p.Nick).Distinct(StringComparer.Ordinal).Count();
                lines.Add($"{label} · 已锁定核对 · {parsed.Count} 手 / {names} 个昵称");
                items.Add(source with { Identity = identity, Bytes = bytes.Length, Digest = Sha(bytes), Result = "included", Reason = "" });
            }
            catch (Exception e) when (BoardFiles.Error(e))
            {
                // File-in-use and uncertain access are never excludable as an idle source.
                if (bytes == null && File.Exists(source.Path) || e is UnauthorizedAccessException)
                { block = "旧文件仍被占用或无法核验"; lines.Add(label + " · " + block); continue; }
                string reason = e is IOException ? e.Message : "缺少完整有效流水";
                lines.Add(label + " · 待排除 · " + reason);
                items.Add(source with { Identity = identity, Bytes = bytes?.Length ?? -1, Digest = bytes == null ? "" : Sha(bytes),
                    Result = "excluded", Reason = reason });
            }
        }
        var sorted = deals.OrderBy(d => d.Time).ThenBy(d => d.Hand, StringComparer.Ordinal).ToList();
        using var preview = new BoardDb(":memory:", create:true, snapshot:true);
        db.Connection.BackupDatabase(preview.Connection);
        foreach (var deal in sorted) Apply(preview, deal);
        int total = preview.Value<int>("SELECT count(*) FROM totals");
        var positive = preview.Rows("SELECT profit FROM totals WHERE profit>0", r => r.GetInt64(0)).Sum(v => (decimal)v);
        lines.Add($"新增 {sorted.Count} 手 · 重复 {repeats} 手 · 合并后 {total} 个昵称 · 正盈利合计 {positive:N0}");
        string token = Sha(JsonSerializer.SerializeToUtf8Bytes(new { stamp.Id, stamp.Epoch, stamp.Content, stamp.Members,
            Items = items, Result = Summary(preview) }));
        return new Plan(items.ToArray(), sorted, token, Summary(preview), string.Join("\n", lines),
            items.Any(s => s.Result == "excluded"), block);
    }

    public void Preview(LocalStatus status)
    {
        List<FileStream> locked = new();
        try
        {
            using var db = Open();
            var plan = PlanImport(db, locked);
            status.Preview = plan.Text;
            status.Sources = plan.Token;
            status.Exclusions = plan.Exclusions;
            status.ImportBlock = plan.Block;
        }
        finally { foreach (var file in locked) file.Dispose(); }
    }

    string Import(LocalRequest request, string backup)
    {
        List<FileStream> locked = new();
        try
        {
            Plan plan;
            using (var db = Open(maintenance:true)) plan = PlanImport(db, locked);
            if (plan.Block != null || plan.Sources.Length == 0 || plan.Token != request.Sources ||
                request.Confirmation != (plan.Exclusions ? "确认排除并合并" : "确认合并"))
                throw new IOException("来源有变化或未确认，请重新预览");
            foreach (var source in plan.Sources.Where(s => s.Bytes >= 0))
            {
                string copy = Path.Combine(Backups, $"legacy-{request.Id}-{Sha(Encoding.UTF8.GetBytes(source.Path))[..12]}.jsonl");
                File.Copy(source.Path, copy);
                if (Sha(File.ReadAllBytes(copy)) != source.Digest || SourceIdentity(source.Path) != source.Identity)
                    throw new IOException("旧流水备份校验失败");
            }
            using var write = Open(true, maintenance:true);
            Validate(write, request, true);
            foreach (var source in plan.Sources)
            {
                if (source.Bytes == -1 ? ProfitBook.Exists(source.Path) :
                    SourceIdentity(source.Path) != source.Identity || Sha(File.ReadAllBytes(source.Path)) != source.Digest)
                    throw new IOException("旧流水变化，请重新预览");
                SaveSource(write, source);
            }
            foreach (var deal in plan.Deals) Apply(write, deal);
            if (Summary(write) != plan.Result) throw new IOException("总榜与预览不一致");
            write.Run("UPDATE board SET backup=$0,maintenance='',owner=''", backup);
            write.Run("INSERT INTO receipts VALUES($0,'merge', $1,$2)", request.Id, request.Epoch, backup);
            write.Commit();
            return plan.Exclusions ? "已合并可核实成绩，已记录排除项" : "旧成绩已核对并合并";
        }
        finally { foreach (var input in locked) input.Dispose(); }
    }
}
