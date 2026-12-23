using Holdem;

namespace Holdem.Server;

// Native Windows and all browser clients use the same room commands. Only the
// server selects storage. A failed Windows open must never create a private board.
internal sealed class RoomProfitStore : IDisposable
{
    readonly ProfitBook journal;
    long retryAt;
    public SharedBoard Shared { get; }
    public bool Ready => Shared?.Healthy ?? (journal?.Ready == true && journal.Pending == 0);
    public int Pending => Shared?.Pending ?? journal?.Pending ?? 0;
    public string Scope => Shared != null ? "machine" : journal != null ? "local" : "unavailable";
    public string Error => Shared?.Notice ?? (!Ready ? "入座即玩盈利榜待核查，暂缓发牌" : null);

    public RoomProfitStore(int port, string data, string testBoard)
    {
        if (!OperatingSystem.IsWindows())
        {
            var path = BoardFiles.QuickRoot(data);
            journal = new ProfitBook(path);
            if (journal.Ready) ArchiveFriends(data, path, false);
            return;
        }
        try
        {
            Shared = new SharedBoard(port, data, string.IsNullOrEmpty(testBoard) ? null :
                BoardFiles.QuickRoot(testBoard), quickOnly:true);
            ArchiveFriends(testBoard ?? BoardFiles.FriendRoot, Shared.Folder, true);
        }
        catch (Exception ex) when (BoardFiles.Error(ex))
        {
            Console.Error.WriteLine("共享榜启动失败，不会创建独立榜。请检查总榜、实例目录和权限。 " + ex.Message);
        }
    }

    // One separate, read-only-source snapshot. Do not mutate the friend store,
    // migrate its totals, or use a quick-table buy-in balance as an opening score.
    static void ArchiveFriends(string oldRoot, string current, bool sqlite)
    {
        string name = sqlite ? "board.sqlite" : "profits.jsonl";
        string old = Path.Combine(oldRoot, name);
        string backup = Path.Combine(current, "friends-before-quick-" + name);
        try
        {
            if (ProfitBook.Exists(backup) || !ProfitBook.Exists(old)) return;
            string temp = backup + "." + Guid.NewGuid().ToString("N") + ".partial";
            if (sqlite)
            {
                BoardFiles.CheckParents(oldRoot);
                using (var source = new BoardDb(old, snapshot:true))
                using (var copy = new BoardDb(temp, create:true, snapshot:true))
                    source.Connection.BackupDatabase(copy.Connection);
                using var verify = new BoardDb(temp, snapshot:true);
                if (verify.Value<string>("PRAGMA integrity_check") != "ok") throw new IOException("旧榜校验失败");
            }
            else File.Copy(old, temp);
            // Concurrent listeners share the same destination.
            if (ProfitBook.Exists(backup)) File.Delete(temp);
            else File.Move(temp, backup);
        }
        catch (Exception e) when (BoardFiles.Error(e))
        {
            Console.Error.WriteLine("旧榜备份未完成，原件已保留。下次启动将重试。 " + e.Message);
        }
    }

    // The table report stays per visitor. Only this public score aggregates
    // simultaneous visits by full, case-sensitive nickname before persistence.
    internal static SharedBoard.Delta[] Totals(TableView result) =>
        result.Seats.Select((s, i) => (Nick: result.PlayerName(i), s.Net))
            .GroupBy(row => row.Nick, StringComparer.Ordinal)
            .Select(g => new SharedBoard.Delta(g.Key, g.Sum(row => (long)row.Net))).ToArray();

    public long BeginDeal() => Shared?.BeginDeal() ?? (Ready ? 1 : 0);
    public bool Retry() => Shared?.Retry() ?? journal?.Retry() == true;

    public void RetryIfDue(long now)
    {
        if (Shared != null) Shared.RetryIfDue(now);
        else if (journal?.Pending > 0 && now >= retryAt)
        {
            retryAt = now + 3000;
            journal.Retry();
        }
    }

    public void Record(string key, TableView view, long when, long epoch)
    {
        if (Shared != null) Shared.Record(key, view, when, epoch);
        else journal?.Record(key, view, when);
    }

    public RoomMessage Rankings()
    {
        try
        {
            if (Shared != null) return Shared.Rankings();
            if (journal?.Top() is { } entries)
                return new RoomMessage { Type = "leaders", BoardScope = "local", Leaders = entries };
        }
        catch (Exception e) when (BoardFiles.Error(e)) { Console.Error.WriteLine("总榜查询失败 " + e.Message); }
        return new RoomMessage { Type = "error", BoardScope = Scope, Message = "总榜暂时不可用，请核查共享数据或稍后刷新" };
    }

    public bool ProtectExit(out string reason)
    {
        if (Shared != null) return Shared.ProtectExit(out reason);
        if (journal != null) return journal.ProtectExit(out reason);
        // The service never admitted a room or accepted an unpersisted result.
        reason = null;
        return true;
    }

    public void Dispose() { Shared?.Dispose(); journal?.Dispose(); }
}
