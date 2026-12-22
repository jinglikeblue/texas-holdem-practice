using System.Text.Json;
using Holdem;

namespace Holdem.Server;

// A line is one completed deal, including the absolute new totals for every
// participant. The server never stores pockets, invitation keys or resume tokens here.
// The hub serializes updates and lookups. Each entry is flushed before it can rank.
internal sealed partial class ProfitBook : IDisposable
{
    internal sealed record Standing(string Nick, long Profit, long Reached);
    sealed record Change(string Hand, Standing[] Players);

    readonly string file;
    Dictionary<string, Standing> standings = new(StringComparer.Ordinal);
    HashSet<string> hands = new(StringComparer.Ordinal);
    // Queue only names and net deltas on storage failure, not private hands.
    sealed record Deal(string Key, long Time, (string Nick, int Net)[] Results);
    readonly Queue<Deal> pending = new();
    bool loaded;
    long written;

    public ProfitBook(string directory)
    {
        folder = Path.GetFullPath(directory);
        file = Path.Combine(folder, "profits.jsonl");
        try
        {
            Acquire();
            Load();
        }
        catch (Exception e) when (StorageError(e))
        {
            // A failed load is never an empty leaderboard. Keep the file untouched.
            problem = lease == null ? "无法独占数据目录" : "需要处理，无法核实流水或备份";
            Console.Error.WriteLine(problem + " " + e.Message);
        }
    }

    // The path survives Windows player upgrades. A different listening port
    // is a separate service unless an explicit data directory is supplied.
    public static string DefaultDirectory(int port)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(local))
            local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
        return Path.Combine(local, "HoldemPractice", "RoomServer", port.ToString());
    }

    void Load()
    {
        CheckLease();
        using var input = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        changed = File.GetLastWriteTimeUtc(file);
        long end = input.Length;
        if (end > 0)
        {
            input.Position = end - 1;
            if (input.ReadByte() != '\n') throw new IOException("盈利流水末尾不完整");
        }
        input.Position = 0;
        using var reader = new StreamReader(input, new System.Text.UTF8Encoding(false, true), false);
        var rows = new Dictionary<string, Standing>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is string line)
        {
            var change = JsonSerializer.Deserialize<Change>(line);
            if (change == null || string.IsNullOrEmpty(change.Hand) || change.Players == null ||
                change.Players.Length < 2 || change.Players.Length > RoomProtocol.MaxSeats ||
                change.Players.Any(s => s == null || !RoomProtocol.ValidName(s.Nick)) ||
                change.Players.Select(p => p.Nick).Distinct(StringComparer.Ordinal).Count() != change.Players.Length)
                throw new JsonException("无效的盈利记录");
            if (!seen.Add(change.Hand)) throw new JsonException("重复的盈利记录");
            foreach (var player in change.Players) rows[player.Nick] = player;
        }
        input.Position = 0;
        digest.GetHashAndReset();
        var bytes = new byte[64 * 1024];
        int count;
        while ((count = input.Read(bytes)) != 0) digest.AppendData(bytes.AsSpan(0, count));
        written = end;
        identity = Identity(input);
        standings = rows;
        hands = seen;
        loaded = true;
    }

    // Never replay deltas from a client. Award, refund and contribution all
    // belong to the same unrotated authoritative settlement snapshot.
    public void Record(string key, TableView result, long at)
    {
        if (!result.Settled || string.IsNullOrEmpty(key) || (loaded && hands.Contains(key))) return;
        var deltas = new (string, int)[result.Seats.Length];
        for (int i = 0; i < deltas.Length; i++) deltas[i] = (result.PlayerName(i), result.Seats[i].Net);
        pending.Enqueue(new Deal(key, at, deltas));
        Flush();
    }

    bool Flush()
    {
        if (!loaded || problem != null) return false;
        if (pending.Count == 0) return true;
        try
        {
            CheckLease();
            using var output = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            CheckJournal(output, false);
            output.Position = written;
            while (pending.TryPeek(out var deal))
            {
                if (hands.Contains(deal.Key)) { pending.Dequeue(); continue; }
                var updates = new Standing[deal.Results.Length];
                for (int i = 0; i < updates.Length; i++)
                {
                    var (nick, net) = deal.Results[i];
                    standings.TryGetValue(nick, out var old);
                    long total = checked((old?.Profit ?? 0) + net);
                    long reached = net == 0 && old != null ? old.Reached : deal.Time;
                    updates[i] = new Standing(nick, total, reached);
                }
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new Change(deal.Key, updates));
                output.Write(bytes);
                output.WriteByte((byte)'\n');
                output.Flush(true);
                digest.AppendData(bytes);
                digest.AppendData("\n"u8);
                written = output.Position;
                hands.Add(deal.Key);
                foreach (var row in updates) standings[row.Nick] = row;
                pending.Dequeue();
            }
            output.Dispose();
            changed = File.GetLastWriteTimeUtc(file);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException)
        {
            // A temporary file lock can be retried. Refuse a partial append or a replacement.
            Console.Error.WriteLine("盈利榜写入失败，稍后重试 " + ex.Message);
            return false;
        }
    }

    public ProfitEntry[] Top()
    {
        if (!Flush()) return null;
        return standings.Values.Where(p => p.Profit > 0)
            .OrderByDescending(p => p.Profit).ThenBy(p => p.Reached)
            .ThenBy(p => p.Nick, StringComparer.Ordinal).Take(RoomProtocol.RankingLimit)
            .Select(p => new ProfitEntry { Nick = p.Nick, Profit = p.Profit }).ToArray();
    }
}
