using Holdem;
using System.Security.Cryptography;

namespace Holdem.Server;

// Only listing and game operations are exposed on the player socket. All
// mutations below are reached from the authenticated local management pipe.
internal sealed partial class RoomHub
{
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        tables.Load();
        LogEvent("服务", "房间服务已启动");
        foreach (var saved in tables.Tables.Where(t => !t.Closed)) RestoreTable(saved);
        return base.StartAsync(cancellationToken);
    }

    Room RestoreTable(SavedTable saved)
    {
        var room = new Room(saved, tables, profits, () => { generation++; Publish(); });
        room.RestrictEntry(EntryBlock(true));
        rooms.Add(saved.Code, room);
        generation++;
        return room;
    }

    void QuickDirectory(Peer peer, RoomCommand cmd)
    {
        if (tables.Problem != null) { peer.Error(tables.Problem); return; }
        var list = rooms.Values.Where(m => m.Persistent).Select(m => m.QuickListing(true)).ToArray();
        peer.Send(new RoomMessage {
            Type = "quickTables", Tables = list, Announcement=Announcement, EntryBlock=EntryBlock(true),
            Guest = list.Length == 0 || tables.Verify(cmd.Guest) != null ? null : tables.NewGuest()
        });
    }

    // Snapshot pages stay below the pipe's 64 KiB budget, including names
    // encoded as JSON escapes. Recheck the selected room, not unrelated games.
    LocalStatus ManageQuick(LocalRequest req, LocalStatus result)
    {
        LocalStatus Reject(string error)
        {
            result.Ok = false;
            result.Message = error;
            return result;
        }
        if (req.Instance != instance) return Reject("服务已重启，请刷新");
        if (tables.Problem != null) return Reject(tables.Problem);
        if (req.Offset < 0) return Reject("页码无效");
        try
        {
            if (req.Op == "quickTables")
            {
                const int page = 48;
                var list = tables.Tables.OrderBy(t => t.Closed).ThenByDescending(t => t.Created).ThenBy(t => t.Code)
                    .Skip(req.Offset).Take(page + 1).ToArray();
                result.Tables = list.Take(page).Select(t => t.Closed ? t.Details() : rooms[t.Code].QuickListing()).ToArray();
                if (list.Length > page) result.NextOffset = req.Offset + page;
                return result;
            }
            SavedTable saved = tables.Find(req.Code);
            if (req.Op != "quickCreate" && saved == null) return Reject("牌桌不存在，请刷新");
            var room = saved == null || saved.Closed ? null : rooms[saved.Code];
            result.Table = room?.QuickListing() ?? saved?.Details();
            if (req.Op == "quickReport")
            {
                const int page = 48;
                result.TableStamp = room?.ReportStamp ?? -1;
                if (req.Offset > 0 && req.TableStamp != result.TableStamp)
                    return Reject("统计数据已更新，请重新查看");
                var data = room?.QuickRows() ?? saved.Rows;
                result.Entries = data.Skip(req.Offset).Take(page).ToArray();
                result.Participants = room?.QuickParticipants(result.Entries);
                if (data.Length - req.Offset > page) result.NextOffset = req.Offset + page;
                return result;
            }
            if (req.Op != "quickCreate" && (room == null || saved.Revision != req.TableRevision))
                return Reject("房间已关闭或参数已变化，请重新查看");
            if (req.Op == "quickClose")
            {
                if (req.Confirmation != "关闭并清退" || req.TableStamp != room.TableStamp)
                    return Reject("房间成员有变化，请重新确认清退人数");
                room.CloseQuick(true, null);
                rooms.Remove(saved.Code);
                Publish();
                generation++;
                result.Table = saved.Details();
                result.Message = "房间已关闭，统计已归档";
            }
            else if (req.Op is "quickCreate" or "quickEdit")
            {
                string name = req.TableName?.Trim();
                if (!QuickTable.ValidTitle(name)) return Reject("请填写 1 至 10 字的房间名称");
                if (req.Capacity is < 2 or > RoomProtocol.MaxSeats) return Reject("最大人数应为 2 至 9 人");
                if (!QuickTable.ValidBlind(req.SmallBlind)) return Reject("请输入筹码可计算范围内的正整数小盲");
                var settings = new QuickTable {
                    Name = name, Capacity = req.Capacity, SmallBlind = req.SmallBlind,
                    SupportsAwayTimer = true, AutoAway = req.AutoAway, AwaySeconds = req.AwaySeconds,
                    MinManual = req.MinManual, MaxManual = req.MaxManual, BuyMin = req.BuyMin, BuyMax = req.BuyMax
                };
                if (!settings.ValidAway) return Reject("行动限时须为 1 至 " + QuickTable.MaxAwaySeconds + " 的整数秒数");
                if (!settings.ValidRange) return Reject("带入上下限须为正整数，最小值不得大于最大值，最高 " + QuickTable.MaxBuyIn);
                settings.BuyMin = settings.Minimum;
                settings.BuyMax = settings.Maximum;
                if (req.Op == "quickCreate")
                {
                    if (rooms.Count >= MaxRooms || tables.Tables.Count() >= 900000)
                        return Reject("房间数量已达上限");
                    string code;
                    do code = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
                    while (rooms.ContainsKey(code) || tables.Find(code) != null);
                    saved = new SavedTable {
                        Name = name, SmallBlind = req.SmallBlind, Capacity = req.Capacity, Code = code,
                        Created = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    };
                    saved.Configure(settings);
                    tables.Write(saved);
                    room = RestoreTable(saved);
                    result.Message = "常驻牌桌已创建";
                }
                else
                {
                    if (room.ChangeQuick(settings, Environment.TickCount64) is string error) return Reject(error);
                    result.Message = result.Table.Playing ? "已通知全桌，本手结束后生效" : "参数已更新";
                }
                result.Table = room.QuickListing();
            }
            else return Reject("不支持的房间管理操作");
            result.Rooms = rooms.Count;
            result.Revision = generation;
            return result;
        }
        catch (Exception ex) when (QuickStore.StorageError(ex))
        {
            Console.Error.WriteLine("常驻牌桌操作失败 " + ex.Message);
            return Reject("常驻牌桌保存失败，请检查目录后重试");
        }
    }
}
