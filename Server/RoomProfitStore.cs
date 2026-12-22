using Holdem;

namespace Holdem.Server;

// Native Windows and all browser clients use the same room commands. Only the
// server selects storage. A failed Windows open must never create a private board.
internal sealed class RoomProfitStore : IDisposable
{
    readonly ProfitBook journal;
    public SharedBoard Shared { get; }
    public bool Ready => Shared?.Healthy ?? journal?.Ready == true;
    public int Pending => Shared?.Pending ?? journal?.Pending ?? 0;
    public string Scope => Shared != null ? "machine" : journal != null ? "local" : "unavailable";
    public string Error => Shared?.Notice ?? (!Ready ? "无法核实共享榜，已暂停入账和发牌" : null);

    public RoomProfitStore(int port, string data, string testBoard, string[] legacy)
    {
        if (!OperatingSystem.IsWindows()) { journal = new ProfitBook(data); return; }
        try { Shared = new SharedBoard(port, data, testBoard, legacy); }
        catch (Exception ex) when (BoardFiles.Error(ex))
        {
            Console.Error.WriteLine("共享榜启动失败，不会创建独立榜。请检查总榜、实例目录和权限。 " + ex.Message);
        }
    }

    public long BeginDeal() => Shared?.BeginDeal() ?? (Ready ? 1 : 0);
    public bool Retry() => Shared?.Retry() ?? journal?.Retry() == true;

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
