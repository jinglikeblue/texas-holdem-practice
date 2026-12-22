using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Holdem.Server;

// Offline recovery is a separate, explicit local startup mode. The public server
// and the live maintenance pipe have no restore operation or caller-supplied path.
internal sealed partial class SharedBoard
{
    static string FileHash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    public static void Restore(string folder, string source, bool test)
    {
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        source = Path.GetFullPath(source);
        BoardFiles.CheckParents(folder);
        string backups = Path.Combine(folder, "Backups");
        if (!ProfitBook.Exists(backups, true) || !string.Equals(Path.GetDirectoryName(source), backups,
            StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(source).StartsWith("board-", StringComparison.Ordinal) ||
            !source.EndsWith(".sqlite", StringComparison.Ordinal) || !ProfitBook.Exists(source))
            throw new IOException("请选择本机 Backups 下已经核实的总榜快照");
        using var start = BoardFiles.Lock(Path.Combine(folder, ".startup"));
        using var offline = BoardFiles.Lock(Path.Combine(folder, ".online"));
        string meta = Path.Combine(folder, ".board.identity");
        if (!ProfitBook.Exists(meta)) throw new IOException("无法确认原始共享库标识");
        var expected = JsonSerializer.Deserialize<Marker>(File.ReadAllBytes(meta));
        if (expected == null || test != expected.Test || !ProfitBook.Exists(source + ".sha256") ||
            FileHash(source) != File.ReadAllText(source + ".sha256")) throw new IOException("快照校验失败");
        string file = Path.Combine(folder, "board.sqlite");
        string id = Guid.NewGuid().ToString("N");
        string staged = Path.Combine(folder, ".restore-" + id);
        string previous = Path.Combine(backups, "before-restore-" + id + ".sqlite");
        long floor = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (ProfitBook.Exists(file))
        {
            try
            {
                using var current = new BoardDb(file, snapshot:true);
                var stamp = ReadStamp(current);
                if (expected.Id != stamp.Id || Registered(current).Any(m => Alive(m) != false || m.Pending > 0))
                    throw new IOException("仍有实例或待处理结算，请先核对");
                floor = Math.Max(floor, checked(stamp.Epoch + 1));
            }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode is 11 or 26)
            {
                // A corrupt DB is still preserved byte for byte before replacement.
            }
        }
        foreach (string suffix in new[] { "-wal", "-journal", "-shm" })
            if (ProfitBook.Exists(file + suffix)) throw new IOException("请先核查并另存现有日志文件");
        string totals;
        long next;
        using (var saved = new BoardDb(source, snapshot:true))
        {
            var state = ReadStamp(saved);
            if (state.Id != expected.Id || saved.Value<string>("PRAGMA integrity_check") != "ok")
                throw new IOException("快照不属于当前总榜或数据损坏");
            totals = Summary(saved);
            next = Math.Max(floor, checked(state.Epoch + 1));
            using var target = new BoardDb(staged, create:true, snapshot:true);
            saved.Connection.BackupDatabase(target.Connection);
        }
        using (var repair = new BoardDb(staged, true))
        {
            repair.Run("DELETE FROM members");
            repair.Run("UPDATE board SET epoch=$0,members=members+1,maintenance='',owner='',backup=$1", next, source);
            repair.Commit();
        }
        using (var confirm = new BoardDb(staged, snapshot:true))
        {
            if (ReadStamp(confirm).Epoch != next || Summary(confirm) != totals ||
                confirm.Value<string>("PRAGMA integrity_check") != "ok" || Registered(confirm).Count != 0)
                throw new IOException("还原后核对失败");
        }
        if (File.Exists(file)) File.Replace(staged, file, previous);
        else File.Move(staged, file);
        try
        {
            var updated = expected with { Identity = BoardFiles.Identity(file) };
            BoardFiles.Save(meta, JsonSerializer.SerializeToUtf8Bytes(updated), true);
        }
        catch
        {
            if (File.Exists(previous)) File.Replace(previous, file, staged);
            else File.Move(file, staged);
            throw;
        }
    }
}
