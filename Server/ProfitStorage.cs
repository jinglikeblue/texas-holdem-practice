using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Holdem.Server;

// The room gate serializes normal access. During an administrative transaction the
// hub reserves an empty table service, then performs these disk operations off-gate.
internal sealed partial class ProfitBook
{
    readonly string folder;
    string LeasePath => Path.Combine(folder, ".profit.writer");
    readonly IncrementalHash digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    FileStream lease;
    string identity, problem;
    DateTime changed;
    bool disposed;
    public int Pending => pending.Count;
    public bool Ready => loaded && problem == null && !disposed;
    public bool Retry() => Flush();

    static bool StorageError(Exception ex) => ex is IOException or UnauthorizedAccessException or
        JsonException or FormatException or ArgumentException or NotSupportedException or System.Security.SecurityException;

    // An NTFS file ID distinguishes a different file renamed over an identical one.
    [StructLayout(LayoutKind.Sequential)]
    struct FileInfoNative
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Access, Written;
        public uint Volume, High, Low, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoNative info);

    internal static string Identity(FileStream stream)
    {
        if (!OperatingSystem.IsWindows()) return "";
        if (!GetFileInformationByHandle(stream.SafeFileHandle, out var info) || info.Links != 1)
            throw new IOException("无法验证文件身份");
        return $"{info.Volume}/{info.IndexHigh}/{info.IndexLow}";
    }

    // File.Exists alone conflates absent files with access failures. Never follow
    // directory junctions, symlinks or a path substituted for the expected file.
    internal static bool Exists(string path, bool directory = false)
    {
        FileAttributes value;
        try { value = File.GetAttributes(path); }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
        if (value.HasFlag(FileAttributes.ReparsePoint) || value.HasFlag(FileAttributes.Directory) != directory)
            throw new IOException("数据路径异常");
        return true;
    }

    bool CheckPath()
    {
        for (var current = new DirectoryInfo(folder); current != null; current = current.Parent)
            Exists(current.FullName, true);
        return Exists(folder, true);
    }

    void Acquire()
    {
        if (!CheckPath()) Directory.CreateDirectory(folder);
        CheckPath();
        Exists(LeasePath);
        lease = new FileStream(LeasePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete);
        try
        {
            lease.SetLength(0);
            lease.Write(Guid.NewGuid().ToByteArray());
            lease.Flush(true);
            CheckLease();
        }
        catch { lease.Dispose(); lease = null; throw; }
    }

    void CheckLease()
    {
        if (lease == null || !CheckPath() || !Exists(LeasePath)) throw new IOException("未持有数据目录");
        using var probe = new FileStream(LeasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> mine = stackalloc byte[16], theirs = stackalloc byte[16];
        lease.Position = 0;
        lease.ReadExactly(mine);
        probe.ReadExactly(theirs);
        if (!mine.SequenceEqual(theirs) || probe.Length != mine.Length || Identity(probe) != Identity(lease))
            throw new IOException("数据目录已被替换");
        Exists(file);
    }

    void CheckJournal(FileStream stream, bool deep)
    {
        if (stream.Length != written || identity != Identity(stream)) throw new IOException("流水被替换或长度改变");
        if (deep || changed != File.GetLastWriteTimeUtc(file))
        {
            stream.Position = 0;
            if (!SHA256.HashData(stream).AsSpan().SequenceEqual(digest.GetCurrentHash()))
                throw new IOException("流水内容与内存不一致");
        }
    }

    // Non-Windows installations retain their local journal. It never serves as
    // a fallback if the Windows shared database cannot be verified.
    public bool ProtectExit(out string error)
    {
        error = "无法确认待入账成绩，请核查原始流水";
        if (!Flush()) return false;
        try
        {
            CheckLease();
            using var current = File.OpenRead(file);
            CheckJournal(current, true);
            error = null;
            return true;
        }
        catch (Exception ex) when (StorageError(ex)) { return false; }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lease?.Dispose();
        digest.Dispose();
    }
}
