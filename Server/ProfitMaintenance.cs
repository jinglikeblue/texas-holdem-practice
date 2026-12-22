using Holdem;

namespace Holdem.Server;

// A global maintenance reservation survives the local room lock. Every publisher
// checks it inside its own write transaction. Expensive backup work holds no room gate.
internal sealed partial class SharedBoard
{
    string Block(BoardDb db, string claim, bool import, bool reserved = false)
    {
        if (!Healthy) return Notice;
        var registrations = Registered(db);
        if (!test)
        {
            var known = Sources(db).Select(s => s.Port).Where(p => p > 0).ToHashSet();
            var ports = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            foreach (var listener in ports)
                if (known.Contains(listener.Port) && !registrations.Any(m => m.Port == listener.Port))
                    return $"{listener.Port} 的旧数据来源仍在监听，请先核对";
        }
        bool old = Sources(db).Any(Changed);
        if (old && !import) return "旧成绩待核对，暂不能清空共享榜";
        if (!old && import) return "没有新的旧成绩需要合并";
        foreach (var m in registrations)
        {
            if (Alive(m) != true) return $"{m.Port} 实例或待办未核实";
            if (m.Rooms > 0) return $"{m.Port} 仍有 {m.Rooms} 个房间，含断线保留";
            if (m.Pending > 0) return $"{m.Port} 有待写入结算";
            if (m.Shares > 1 || m.Shares == 1 && m.Web != claim || m.Holds > 1 || m.Holds == 1 && m.Manual != claim)
                return $"{m.Port} 仍被其他客户端保持";
            if (!reserved && !ProfitBook.Exists(Path.Combine(m.Queue, ".board"))) return $"{m.Port} 待办状态未知";
        }
        if (!import && db.Value<int>("SELECT count(*) FROM totals") == 0) return "没有可清空的累计记录";
        return null;
    }

    public void Describe(LocalStatus status, string claim)
    {
        status.Total = status.Ranked = -1;
        status.Pending = Pending;
        status.Directory = folder;
        try
        {
            using var db = Open();
            var stamp = ReadStamp(db);
            status.Board = stamp.Id;
            status.Epoch = stamp.Epoch;
            status.Content = stamp.Content;
            status.Members = stamp.Members;
            status.Ports = Registered(db).Select(r => r.Port).ToArray();
            status.Total = db.Value<int>("SELECT count(*) FROM totals");
            status.Ranked = db.Value<int>("SELECT min(100,count(*)) FROM totals WHERE profit>0");
            status.DataPresent = true;
            status.Backup = stamp.Backup;
            var sources = Sources(db);
            status.NeedsImport = sources.Any(Changed);
            int excluded = sources.Count(s => s.Result == "excluded");
            status.FileState = Notice ?? (status.NeedsImport ? "有旧成绩待预览" :
                excluded > 0 ? $"已接入 · 已排除 {excluded} 个旧来源" : "共享库正常");
            status.BoardBlock = Notice;
            status.ClearBlock = Block(db, claim, false);
            if (status.NeedsImport) status.ImportBlock = Block(db, claim, true);
        }
        catch (Exception e) when (BoardFiles.Error(e))
        {
            status.BoardBlock = status.ClearBlock = status.ImportBlock = status.FileState = "共享榜异常或正在维护，请检查数据和权限";
        }
    }

    void Validate(BoardDb db, LocalRequest request, bool reserved)
    {
        var stamp = ReadStamp(db);
        if (stamp.Id != request.Board || stamp.Epoch != request.Epoch || stamp.Content != request.Content ||
            stamp.Members != request.Members || stamp.Maintenance != (reserved ? request.Id : "") ||
            db.Value<int>("SELECT count(*) FROM members WHERE instance=$0", instance) != 1)
            throw new IOException("共享榜或接入服务已变化，请重新确认");
        if (Block(db, request.Claim, request.Op == "merge", reserved) is string why) throw new IOException(why);
    }

    static string Receipt(BoardDb db, string id, out string path)
    {
        path = db.Value<string>("SELECT path FROM receipts WHERE id=$0", id);
        return db.Value<string>("SELECT op FROM receipts WHERE id=$0", id);
    }

    internal string Snapshot(string operation)
    {
        BoardFiles.PrivateDirectory(Backups);
        string name = Path.Combine(Backups, $"board-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{operation}.sqlite");
        string temporary = name + ".partial";
        if (ProfitBook.Exists(temporary) || ProfitBook.Exists(name)) throw new IOException("备份编号重复");
        using var source = Open(maintenance:true);
        var stamp = ReadStamp(source);
        string summary = Summary(source);
        using (var copy = new BoardDb(temporary, create:true, snapshot:true))
            source.Connection.BackupDatabase(copy.Connection);
        using (var verify = new BoardDb(temporary, snapshot:true))
        {
            if (verify.Value<string>("PRAGMA integrity_check") != "ok" || ReadStamp(verify) != stamp ||
                Summary(verify) != summary || verify.Value<long>("SELECT count(*) FROM seen") != source.Value<long>("SELECT count(*) FROM seen"))
                throw new IOException("整库备份校验失败");
        }
        File.Move(temporary, name);
        BoardFiles.Save(name + ".sha256", System.Text.Encoding.ASCII.GetBytes(FileHash(name)));
        return name;
    }

    void FinishClear(BoardDb db, Stamp stamp, string backup)
    {
        if (stamp.Content != 0 || stamp.Backup != backup || db.Value<int>("SELECT count(*) FROM totals") != 0 ||
            db.Value<int>("SELECT count(*) FROM events") != 0 || Top(db).Length != 0 ||
            !ProfitBook.Exists(backup) || db.Value<string>("PRAGMA integrity_check") != "ok")
            throw new IOException("提交后复查未通过，保留维护状态");
        using var prior = new BoardDb(backup, snapshot:true);
        var saved = ReadStamp(prior);
        if (saved.Id != stamp.Id || saved.Epoch + 1 != stamp.Epoch || prior.Value<string>("PRAGMA integrity_check") != "ok" ||
            saved.Maintenance != stamp.Maintenance) throw new IOException("备份与回执不符，保留维护状态");
        db.Run("UPDATE board SET maintenance='',owner=''");
    }

    static void ReleaseUncommitted(BoardDb db, string id)
    {
        db.Run("UPDATE board SET maintenance='',owner='' WHERE maintenance=$0 AND NOT EXISTS(SELECT 1 FROM receipts WHERE id=$0)", id);
    }

    void RecoverMaintenance(BoardDb db, List<Registration> registrations)
    {
        var stamp = ReadStamp(db);
        if (stamp.Maintenance == "") return;
        string owner = db.Value<string>("SELECT owner FROM board");
        var row = registrations.SingleOrDefault(m => m.Instance == owner);
        if (row == null || Alive(row) != false) throw new IOException("共享榜正在维护或维护者状态未知");
        if (Receipt(db, stamp.Maintenance, out string path) == "clearShared") FinishClear(db, stamp, path);
        else ReleaseUncommitted(db, stamp.Maintenance);
    }

    public bool Completed(string id, out string backup, out string op)
    {
        using var db = Open();
        op = Receipt(db, id, out backup);
        return op != null;
    }

    public string Maintain(LocalRequest request, out string backup)
    {
        if (request.Op is not ("clearShared" or "merge") || !Guid.TryParseExact(request.Id, "N", out _) ||
            request.Op == "clearShared" && request.Confirmation != "清空共享榜")
            throw new IOException("必须核对并确认整机操作");
        using (var reserve = Open(true))
        {
            var done = Receipt(reserve, request.Id, out backup);
            if (done != null)
            {
                if (done != request.Op) throw new IOException("操作编号已被使用");
                return "此操作已完成，未重复执行";
            }
            Validate(reserve, request, false);
            reserve.Run("UPDATE board SET maintenance=$0,owner=$1", request.Id, instance);
            reserve.Commit();
        }
        try
        {
            backup = Snapshot(request.Id);
            if (request.Op == "merge") return Import(request, backup);
            using (var write = Open(true, maintenance:true))
            {
                Validate(write, request, true);
                write.Run("DELETE FROM totals; DELETE FROM events");
                write.Run("UPDATE board SET epoch=epoch+1,content=0,backup=$0", backup);
                write.Run("INSERT INTO receipts VALUES($0,'clearShared',$1,$2)", request.Id, request.Epoch, backup);
                write.Commit();
            }
            using var check = Open(true, maintenance:true);
            FinishClear(check, ReadStamp(check), backup);
            check.Commit();
            return "本机共享榜已清空";
        }
        catch
        {
            // Never publish a partial reset. A committed but unverified operation
            // stays frozen until its original receipt and snapshot can be checked.
            using var abort = Open(true, maintenance:true);
            ReleaseUncommitted(abort, request.Id);
            abort.Commit();
            throw;
        }
    }
}
