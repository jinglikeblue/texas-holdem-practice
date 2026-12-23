using Holdem;

namespace Holdem.Server;

// The local tray and the authenticated pipe reserve a stop under the same
// lock as Create/Join, room expiry and web/manual holds. No network commands.
internal sealed partial class RoomHub
{
    readonly string instance = Guid.NewGuid().ToString("N");
    readonly Dictionary<int, (string Id, string Claim)> manual = new();
    bool maintenance;
    readonly HashSet<Peer> departing = new();
    long stopDeadline;
    public bool WaitForRestart { get; private set; }
    long generation = 1;
    string exitError;
    (bool Ready, int Pending) observed;

    void FinishIdle()
    {
        bool ok = profits.ProtectExit(out string reason);
        lock (gate)
        {
            maintenance = false;
            shuttingDown = ok;
            exitError = reason;
            if (!ok)
            {
                idleUntil = Environment.TickCount64 + IdleMs;
                Console.Error.WriteLine(reason);
            }
        }
    }

    public void ReleaseHold(int owner, string id)
    {
        lock (gate)
        {
            if (manual.GetValueOrDefault(owner).Id != id) return;
            manual.Remove(owner);
            Publish();
            generation++;
            idleUntil = Environment.TickCount64 + IdleMs;
        }
    }

    public void StopConfirmed(bool keepTray = false)
    {
        // Leave the service reserved until the acknowledgement is written.
        lock (gate)
        {
            WaitForRestart = keepTray;
            shuttingDown = true;
            foreach (var room in rooms.Values)
            {
                if (room.Persistent)
                {
                    try { room.CloseQuick(false, departing); continue; }
                    catch (Exception ex) when (QuickStore.StorageError(ex))
                    {
                        // Recovery uses the last durable hand boundary on next launch.
                        Console.Error.WriteLine("常驻桌将从上次保存点恢复 " + ex.Message);
                    }
                }
                room.CloseForShutdown(departing);
            }
            rooms.Clear();
            foreach (var peer in webHosts.Keys) peer.Send(new RoomMessage { Type = "webStopped" });
            // Give connected clients a bounded opportunity to consume the final
            // message and leave, even if one client has stopped responding.
            stopDeadline = Environment.TickCount64 + 1500;
        }
    }

    // Never hold the game lock during an interactive prompt. Both entry
    // points revalidate the same snapshot under the lock on submission.
    public LocalStatus TrayStatus(bool countsOnly = false)
    {
        lock (gate)
        {
            // Opening the menu should not access the database just to show counts.
            if (!countsOnly) return Describe(new LocalRequest(), 0, false, tray:true);
            var counts = new LocalStatus { Rooms = rooms.Count };
            foreach (var room in rooms.Values) room.CountPresence(counts);
            return counts;
        }
    }

    public string StopFromTray(bool exit, LocalStatus snapshot, bool forceConfirmed)
    {
        var result = Manage(new LocalRequest {
            Op = "stop", Instance = snapshot.Instance, Revision = snapshot.Revision,
            Confirmation = forceConfirmed ? LocalRequest.ForceStop : null
        }, 0, false, tray:true);
        if (!result.Ok) return result.Message;
        StopConfirmed(!exit);
        return null;
    }

    LocalStatus Describe(LocalRequest request, int owner, bool hasWeb, bool tray = false)
    {
        var status = new LocalStatus {
            Ok = true, Port = request.Port, Instance = instance, Id = request.Id, Pid = Environment.ProcessId,
            Version = typeof(RoomHub).Assembly.GetName().Version.ToString(3), WebReady = hasWeb,
            Rooms = rooms.Count, Shares = webHosts.Count, Holds = manual.Count,
            Holding = tray ? manual.Count == 1 && (webHosts.Count == 0 || webHosts.Values.Contains(manual.Values.First().Claim)) :
                manual.ContainsKey(owner),
            Sharing = tray ? webHosts.Count == 1 && webHosts.Keys.First().CanPauseWeb :
                webHosts.Values.Contains(request.Claim), Message = exitError
        };
        foreach (var room in rooms.Values) room.CountPresence(status);
        if (maintenance || shuttingDown)
        {
            status.Busy = true;
            status.Total = status.Ranked = -1;
            status.StopBlock = status.ClearBlock = status.Message = shuttingDown ? "服务正在关闭" : "正在维护，请稍后重试";
            return status;
        }
        if (profits.Shared != null) profits.Shared.Describe(status, request.Claim);
        else
        {
            status.Total = status.Ranked = -1;
            status.Pending = profits.Pending;
            status.ClearBlock = status.BoardBlock = status.FileState = profits.Error ?? "未接入本机共享榜";
        }
        // The stop token concerns only this instance. Shared writes use the
        // independent board, epoch, content and membership counters instead.
        var seen = (profits.Ready, profits.Pending);
        if (seen != observed) { observed = seen; generation++; }
        status.Revision = generation;
        string block = webHosts.Count > (status.Sharing ? 1 : 0) ? (tray ? "请先在电脑端关闭自动共享，再重试。" : "其他客户端正在共享") :
            manual.Count > (status.Holding ? 1 : 0) ? "其他客户端正在手动保持" :
            status.Pending > 0 ? $"有 {status.Pending} 笔结算待写入，请重试" :
            profits.Error ?? status.BoardBlock;
        status.StopBlock = rooms.Values.Any(r => r.QuickSavePending) ? "常驻牌桌积分待保存，请稍后重试" : block;
        return status;
    }

    public LocalStatus Manage(LocalRequest request, int owner, bool hasWeb, bool tray = false)
    {
        LocalStatus status;
        LocalStatus Fail(string reason)
        {
            status.Ok = false;
            status.Message = reason;
            return status;
        }
        lock (gate)
        {
            status = Describe(request, owner, hasWeb, tray);
            if (request.Op == "status") return status;
            if (status.Busy) return Fail(status.Message);
            if (!tray && LocalRequest.IsTableAction(request.Op))
                return ManageQuick(request, status);
            if (request.Op == "result" || request.Op is "clearShared" or "merge")
            {
                if (profits.Shared == null || request.Board != status.Board) return Fail("无法确认共享榜身份");
                try
                {
                    if (profits.Shared.Completed(request.Id, out var backup, out string done))
                    {
                        status.Backup = backup;
                        status.Message = done == "merge" ? "合并已完成" : "共享榜已清空";
                        return status;
                    }
                }
                catch (Exception e) when (BoardFiles.Error(e)) { return Fail("无法确认操作回执"); }
                if (request.Op == "result") return Fail("未查到已提交的操作，请核查");
            }
            if (request.Instance != instance || request.Revision != generation) return Fail("服务或状态已变化，请重新核对");
            if (request.Op == "directory")
                return status.DataPresent && status.Board == request.Board ? status : Fail("总榜目录或身份无法确认");
            if (request.Op == "hold")
            {
                if (!manual.TryAdd(owner, (request.Id, request.Claim))) return Fail("本客户端已经持有服务");
                if (!Publish(reserve:true)) { manual.Remove(owner); return Fail("共享榜正在维护或登记失败"); }
                generation++;
                status.Holding = true;
                return status;
            }
            if (request.Op == "retry")
            {
                if (!profits.Retry()) return Fail("仍无法写入，请检查数据目录");
                exitError = null;
                idleUntil = Environment.TickCount64 + IdleMs;
                return Describe(request, owner, hasWeb);
            }
            if (request.Op == "stop")
            {
                if (status.StopBlock != null) return Fail(status.StopBlock);
                if (status.NeedsStopConfirmation && request.Confirmation != LocalRequest.ForceStop)
                    return Fail($"仍有 {status.Online} 人在线，请确认强制关闭");
            }
            else if (request.Op == "clearShared")
            {
                if (status.ClearBlock != null) return Fail(status.ClearBlock);
                if (request.Confirmation != "清空共享榜") return Fail("请输入清空共享榜");
            }
            else if (request.Op is "preview" or "merge")
            {
                if (!status.NeedsImport || profits.Shared == null) return Fail("没有待核对的旧成绩");
                if (request.Op == "merge" && status.ImportBlock != null) return Fail(status.ImportBlock);
            }
            else return Fail("不支持此操作");
            maintenance = true;
            generation++;
        }

        bool stop = false;
        try
        {
            if (request.Op == "preview")
            {
                profits.Shared.Preview(status);
                status.Revision = generation;
            }
            else if (request.Op is "merge" or "clearShared")
            {
                status.Message = profits.Shared.Maintain(request, out status.Backup);
            }
            else
            {
                if (!profits.ProtectExit(out string error)) return Fail(error);
                stop = true;
                status.Message = "正在停止";
            }
            return status;
        }
        catch (Exception e) when (BoardFiles.Error(e))
        {
            Console.Error.WriteLine("共享榜操作失败 " + e.Message);
            return Fail(e.GetType() == typeof(IOException) ? e.Message : "操作未确认，请核查总榜、目录权限与备份");
        }
        finally
        {
            lock (gate)
            {
                if (!stop) maintenance = false;
                idleUntil = Environment.TickCount64 + IdleMs;
                if (request.Op == "stop") exitError = status.Ok ? null : status.Message;
            }
        }
    }
}
