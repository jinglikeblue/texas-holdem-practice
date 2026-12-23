using System.Security.Cryptography;
using System.Text.Json;
using Holdem;

namespace Holdem.Server;

// One independent, atomically replaced file per room instance. The snapshot
// contains accounting and configuration only, never cards or client secrets.
internal sealed class SavedTable
{
    public string Code, Name;
    public int SmallBlind, Capacity, Hand, LastVisit, Revision = 1;
    public int BuyMin, BuyMax;
    public bool MinManual, MaxManual;
    // Only configuration survives a restart, never a live player's deadline.
    public bool AutoAway = true;
    public int AwaySeconds = QuickTable.DefaultAwaySeconds;
    public long ClosedAt, Refund, PaidOut;
    public int Cleared;
    public long Created;
    public bool Closed;
    public QuickTable Next;
    public Dictionary<string, int> Owners = new();
    public RoomBuyIn[] Rows = [];

    public QuickTable Details() => new() {
        Name = Name, Code = Code, SmallBlind = SmallBlind, Capacity = Capacity,
        Revision = Revision, Closed = Closed, Hand = Hand,
        BuyMin = MinManual ? BuyMin : SmallBlind * 80, BuyMax = MaxManual ? BuyMax : SmallBlind * 200,
        MinManual = MinManual, MaxManual = MaxManual,
        SupportsAwayTimer = true, AutoAway = AutoAway, AwaySeconds = AwaySeconds
    };

    // Configuration writes use a copy so no observer can see a proposed
    // setting before the complete snapshot is durably replaced.
    public SavedTable Copy() => (SavedTable)MemberwiseClone();

    public void Configure(QuickTable settings)
    {
        Name = settings.Name;
        Capacity = settings.Capacity;
        SmallBlind = settings.SmallBlind;
        BuyMin = settings.Minimum;
        BuyMax = settings.Maximum;
        MinManual = settings.MinManual;
        MaxManual = settings.MaxManual;
        AutoAway = settings.AutoAway;
        AwaySeconds = settings.AwaySeconds;
    }

    // No live connections survive a restart. Folded and active players alike
    // recover pending chips from an unfinished deal, with no invented winner.
    public bool Recover()
    {
        bool changed = false;
        if (Next != null)
        {
            Configure(Next);
            Next = null;
            Revision++;
            changed = true;
        }
        foreach (ref var row in Rows.AsSpan())
        {
            if (row.ClosedAt != 0 && row.Status != BuyInStatus.Departing) continue;
            row.CashOut += row.Balance + row.Pending;
            row.Balance = row.Pending = 0;
            if (row.ClosedAt == 0) row.ClosedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            row.Status = BuyInStatus.Restarted;
            changed = true;
        }
        return changed;
    }
}

// Per-service data, outside the web root and independent of the machine-wide
// quick-play leaderboard. A corrupt table must not silently become an empty desk.
internal sealed class QuickStore(string root) : IDisposable
{
    readonly string folder = Path.Combine(root, "QuickTables");
    readonly Dictionary<string, SavedTable> saved = new();
    byte[] signingKey;
    FileStream lease;
    public string Problem { get; private set; }
    public IEnumerable<SavedTable> Tables => saved.Values;
    public SavedTable Find(string code) => saved.GetValueOrDefault(code ?? "");
    public static bool StorageError(Exception e) => e is IOException or UnauthorizedAccessException or JsonException or
        InvalidDataException or NotSupportedException;

    public void Load()
    {
        // A friend-only service need not allocate any table data.
        if (!Directory.Exists(folder)) return;
        try
        {
            Acquire();
            foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
            {
                var table = JsonSerializer.Deserialize<SavedTable>(File.ReadAllBytes(file), Peer.Json);
                if (table == null || !RoomProtocol.Digits(table.Code, 6, 6) ||
                    Path.GetFileNameWithoutExtension(file) != table.Code || !QuickTable.ValidTitle(table.Name) ||
                    table.Capacity is < 2 or > RoomProtocol.MaxSeats || !QuickTable.ValidBlind(table.SmallBlind) ||
                    !table.Details().ValidRange || !table.Details().ValidAway ||
                    table.Next != null && (!table.Next.ValidRange || !table.Next.ValidAway ||
                        !QuickTable.ValidTitle(table.Next.Name) || table.Next.Capacity is < 2 or > 9) ||
                    table.Rows == null || table.Owners == null || table.Rows.Sum(r => r.Net) != 0)
                    throw new InvalidDataException("常驻牌桌数据异常");
                // Write already registers the recovered copy. A restart during
                // a hand must reopen that table exactly once.
                if (table.Recover()) Write(table);
                else saved.Add(table.Code, table);
            }
        }
        catch (Exception e) when (StorageError(e))
        {
            Problem = "常驻牌桌存储不可用，请检查实例目录和数据";
            saved.Clear();
            Console.Error.WriteLine(Problem + " " + e.Message);
        }
    }

    void Acquire()
    {
        if (signingKey != null) return;
        Directory.CreateDirectory(folder);
        lease ??= new FileStream(Path.Combine(folder, "instance.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        string file = Path.Combine(folder, "visitors.key");
        if (!File.Exists(file))
        {
            if (Directory.EnumerateFiles(folder, "*.json").Any()) throw new InvalidDataException("缺少访客身份文件");
            using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(RandomNumberGenerator.GetBytes(32));
            output.Flush(true);
        }
        byte[] key = File.ReadAllBytes(file);
        if (key.Length != 32) throw new InvalidDataException("访客身份文件无效");
        signingKey = key;
    }

    public void Write(SavedTable data)
    {
        Acquire();
        string file = Path.Combine(folder, data.Code + ".json");
        string tmp = file + ".new";
        using (var output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(output, data, Peer.Json);
            output.Flush(true);
        }
        File.Move(tmp, file, true);
        saved[data.Code] = data;
    }

    // The service signs a random guest identifier. Only the identifier is kept
    // in the ledger. A copied public seat or report number cannot claim a visit.
    public string NewGuest()
    {
        var id = Guid.NewGuid().ToByteArray();
        return Convert.ToHexString(id) + Convert.ToHexString(HMACSHA256.HashData(signingKey, id));
    }

    public string Verify(string token)
    {
        if (token?.Length != 96 || signingKey == null) return null;
        Span<byte> raw = stackalloc byte[48];
        if (Convert.FromHexString(token, raw, out _, out int length) != System.Buffers.OperationStatus.Done ||
            length != 48 || !CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(signingKey, raw[..16]), raw[16..]))
            return null;
        return Convert.ToHexString(raw[..16]);
    }

    // A maintenance operation checks the actual storage volume before
    // releasing any connections, including when no hand just settled.
    public bool CanFlush()
    {
        if (Problem!=null) return false;
        if (saved.Count==0) return true;
        try
        {
            using var stream=new FileStream(Path.Combine(folder,Guid.NewGuid().ToString("N")+".check"),
                FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose);
            stream.WriteByte(0);
            stream.Flush(true);
            return true;
        }
        catch(Exception e) when(StorageError(e)) { return false; }
    }
    public void Dispose() => lease?.Dispose();
}
