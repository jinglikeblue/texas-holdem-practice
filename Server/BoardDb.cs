using Microsoft.Data.Sqlite;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace Holdem.Server;

// Each operation opens a bounded, short-lived connection. BEGIN IMMEDIATE
// serializes writers across processes; a read sees one committed generation.
internal sealed class BoardDb : IDisposable
{
    internal readonly SqliteConnection Connection;
    readonly SqliteTransaction transaction;
    static BoardDb()
    {
        if (OperatingSystem.IsWindows())
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());
    }

    public BoardDb(string path, bool write = false, bool create = false, bool snapshot = false)
    {
        Connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = path, Mode = create ? SqliteOpenMode.ReadWriteCreate :
                snapshot ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private, Pooling = false, DefaultTimeout = 1
        }.ConnectionString);
        try
        {
            Connection.Open();
            Connection.CreateCollation("ORDINAL_TEXT", StringComparer.Ordinal.Compare);
            Run("PRAGMA trusted_schema=OFF; PRAGMA foreign_keys=ON; PRAGMA synchronous=FULL;");
            if (!snapshot) transaction = Connection.BeginTransaction(deferred: !write);
        }
        catch { Connection.Dispose(); throw; }
    }

    SqliteCommand Prepare(string sql, params object[] args)
    {
        var cmd = Connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        for (int i = 0; i < args.Length; ++i) cmd.Parameters.AddWithValue("$" + i, args[i] ?? DBNull.Value);
        return cmd;
    }

    public int Run(string sql, params object[] args)
    {
        using var cmd = Prepare(sql, args);
        return cmd.ExecuteNonQuery();
    }

    public T Value<T>(string sql, params object[] args)
    {
        using var cmd = Prepare(sql, args);
        var result = cmd.ExecuteScalar();
        if (result is null or DBNull) return default;
        return (T)Convert.ChangeType(result, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
    }

    public List<T> Rows<T>(string sql, Func<SqliteDataReader, T> read, params object[] args)
    {
        using var cmd = Prepare(sql, args);
        using var reader = cmd.ExecuteReader();
        var items = new List<T>();
        while (reader.Read()) items.Add(read(reader));
        return items;
    }

    public void Commit() => transaction.Commit();
    public void Dispose()
    {
        transaction?.Dispose();
        Connection.Dispose();
    }
}

// Protect the machine-wide store and outbox. Do not silently adopt an arbitrary
// database, reparse point, network path, or a new empty file at an existing site.
internal static class BoardFiles
{
    // The friend-room database and its identity must stay intact for backups
    // and rollback. Never open either generation as the other generation's board.
    static readonly string Parent = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HoldemPractice");
    public static readonly string FriendRoot = Path.Combine(Parent, "Leaderboard");
    public static readonly string DefaultRoot = Path.Combine(Parent, "QuickLeaderboard");
    public static string QuickRoot(string testRoot) => string.IsNullOrEmpty(testRoot)
        ? DefaultRoot : Path.GetFullPath(Path.Combine(testRoot, "QuickLeaderboard"));
    public static bool Error(Exception ex) => ex is IOException or SqliteException or UnauthorizedAccessException or
        InvalidOperationException or JsonException or ArgumentException or OverflowException or FormatException or
        System.Security.SecurityException or NotSupportedException or System.ComponentModel.Win32Exception;

    public static void CheckParents(string folder)
    {
        var directory = new DirectoryInfo(folder);
        if (directory.FullName.StartsWith(@"\\") || new DriveInfo(directory.Root.FullName).DriveType != DriveType.Fixed)
            throw new IOException("共享榜必须位于本机固定磁盘");
        for (; directory != null; directory = directory.Parent) ProfitBook.Exists(directory.FullName, true);
    }

    public static void PrivateDirectory(string path)
    {
        CheckParents(path);
        if (ProfitBook.Exists(path, true)) return;
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var user = WindowsIdentity.GetCurrent();
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { user.User, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ObjectInherit | InheritanceFlags.ContainerInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(path).Create(security);
        CheckParents(path);
    }

    public static void Save(string path, byte[] content, bool overwrite = false)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(content);
            stream.Flush(true);
        }
        File.Move(temp, path, overwrite);
    }

    public static string Identity(string path)
    {
        if (!ProfitBook.Exists(path)) throw new IOException("共享榜文件缺失");
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ProfitBook.Identity(stream);
    }

    public static FileStream Lock(string path, int attempts = 1)
    {
        ProfitBook.Exists(path);
        while (true)
        {
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (--attempts > 0) { Thread.Sleep(75); }
        }
    }
}
