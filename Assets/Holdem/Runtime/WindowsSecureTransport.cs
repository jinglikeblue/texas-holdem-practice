#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Holdem
{
    // The Windows player uses a private x64 libcurl for HTTPS and WSS so
    // TLS 1.3 is available even on Windows 10. Trust comes from Windows.
    internal sealed class WindowsSecureTransport
    {
        const string Library = "HoldemCurl";
        const CallingConvention Abi = CallingConvention.Cdecl;
        const int Again = 81, Text = 1, Binary = 2, More = 4, Close = 8, Ping = 16, Pong = 64;
        const int MaxMessage = 2097152, MaxNotice = 1024;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        // These types follow curl.h and websockets.h for the Windows x64 ABI.
        // Windows long is 32 bits, curl_off_t and size_t are 64 bits here.
        enum Option
        {
            Url = 10002, Write = 20011, TlsVersion = 32, Follow = 52, VerifyPeer = 64,
            VerifyHost = 81, NoSignal = 99, MaxSize = 114, ConnectOnly = 141,
            TimeoutMs = 155, ConnectMs = 156, TlsOptions = 216, Protocols = 10318
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Frame { public int Age, Flags; public long Offset, Left; public ulong Length; }

        [UnmanagedFunctionPointer(Abi)]
        delegate ulong ReceiveBytes(IntPtr data, ulong size, ulong count, IntPtr state);

        [DllImport(Library, CallingConvention = Abi)] static extern int curl_global_init(int flags);
        [DllImport(Library, CallingConvention = Abi)] static extern IntPtr curl_easy_init();
        [DllImport(Library, CallingConvention = Abi)] static extern void curl_easy_cleanup(IntPtr h);
        [DllImport(Library, CallingConvention = Abi)] static extern int curl_easy_perform(IntPtr h);
        [DllImport(Library, CallingConvention = Abi, EntryPoint = "curl_easy_setopt")]
        static extern int Set(IntPtr h, Option key, int number);
        [DllImport(Library, CallingConvention = Abi, EntryPoint = "curl_easy_setopt")]
        static extern int Set(IntPtr h, Option key, [MarshalAs(UnmanagedType.LPStr)] string text);
        [DllImport(Library, CallingConvention = Abi, EntryPoint = "curl_easy_setopt")]
        static extern int Set(IntPtr h, Option key, ReceiveBytes write);
        [DllImport(Library, CallingConvention = Abi)]
        static extern int curl_easy_getinfo(IntPtr h, int key, out int status);
        [DllImport(Library, CallingConvention = Abi)]
        static extern int curl_ws_recv(IntPtr h, [Out] byte[] buffer, ulong length, out ulong got, out IntPtr meta);
        [DllImport(Library, CallingConvention = Abi)]
        static extern int curl_ws_send(IntPtr h, IntPtr data, ulong length, out ulong sent, long size, int flags);

        // Initialize once, on a worker. Concurrent calls use separate easy handles.
        static readonly Lazy<bool> Ready = new Lazy<bool>(() => IntPtr.Size == 8 && curl_global_init(3) == 0);
        static void Check(int code)
        {
            if (code != 0) throw new IOException("Secure transport error " + code);
        }

        static IntPtr Open(Uri address, bool socket, ReceiveBytes write)
        {
            string scheme = socket ? "wss" : "https";
            if (address.Scheme != scheme || !string.IsNullOrEmpty(address.UserInfo) ||
                !string.IsNullOrEmpty(address.Fragment) || !string.IsNullOrEmpty(address.Query) ||
                !Ready.Value) throw new IOException("Invalid secure endpoint");
            var handle = curl_easy_init();
            if (handle == IntPtr.Zero) throw new IOException("Secure transport unavailable");
            try
            {
                var target = new UriBuilder(scheme, address.IdnHost, address.Port, address.AbsolutePath);
                Check(Set(handle, Option.Protocols, scheme));
                Check(Set(handle, Option.Url, target.Uri.AbsoluteUri));
                Check(Set(handle, Option.NoSignal, 1));
                Check(Set(handle, Option.ConnectMs, 4500));
                Check(Set(handle, Option.TimeoutMs, 5000));
                Check(Set(handle, Option.Follow, 0));
                Check(Set(handle, Option.TlsVersion, 6)); // TLS 1.2 minimum, prefer 1.3.
                Check(Set(handle, Option.TlsOptions, 16)); // CURLSSLOPT_NATIVE_CA
                Check(Set(handle, Option.VerifyPeer, 1));
                Check(Set(handle, Option.VerifyHost, 2));
                Check(Set(handle, Option.Write, write));
                if (socket) Check(Set(handle, Option.ConnectOnly, 2));
                else Check(Set(handle, Option.MaxSize, MaxNotice));
                Check(curl_easy_perform(handle));
                Check(curl_easy_getinfo(handle, 0x200002, out int status)); // CURLINFO_RESPONSE_CODE
                if (status != (socket ? 101 : 200)) throw new IOException("Unexpected response");
                return handle;
            }
            catch { curl_easy_cleanup(handle); throw; }
            finally { GC.KeepAlive(write); }
        }

        // A failed request leaves the previous notice intact. An empty successful
        // response clears it. Never let an unmanaged callback throw into libcurl.
        public static string ReadText(Uri address)
        {
            var data = new byte[MaxNotice];
            int used = 0;
            ReceiveBytes copy = (src, size, count, _) =>
            {
                if (size != 1 || count > (ulong)(data.Length - used)) return 0;
                Marshal.Copy(src, data, used, (int)count);
                used += (int)count;
                return count;
            };
            try
            {
                var h = Open(address, false, copy);
                curl_easy_cleanup(h);
                return Utf8.GetString(data, 0, used);
            }
            catch (Exception) { return null; }
            finally { GC.KeepAlive(copy); }
        }

        readonly ConcurrentQueue<(byte[] Data, string Probe)> outgoing = new ConcurrentQueue<(byte[], string)>();
        public volatile bool Connected;

        public bool Queue(string json, string probe = null)
        {
            if (outgoing.Count >= 128 || string.IsNullOrEmpty(json) || json.Length > MaxMessage) return false;
            var data = Encoding.UTF8.GetBytes(json);
            if (data.Length > MaxMessage) return false;
            outgoing.Enqueue((data, probe));
            return true;
        }

        // Libcurl owns all framing. If a nonblocking send cannot finish, keep
        // the exact remaining payload until the same handle accepts it.
        static int Send(IntPtr handle, byte[] buffer, int offset)
        {
            var pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try
            {
                int result = curl_ws_send(handle, pin.AddrOfPinnedObject() + offset,
                    (ulong)(buffer.Length - offset), out ulong sent, 0, Text);
                if (result != Again) Check(result);
                if (sent > (ulong)(buffer.Length - offset)) throw new IOException();
                return offset + (int)sent;
            }
            finally { pin.Free(); }
        }

        // The worker is the sole owner of the handle. Close on the UI thread
        // signals cancellation, never disposing a socket while native I/O is in progress.
        static readonly ReceiveBytes RejectBody = (src, size, count, state) => 0;
        public void Run(string url, CancellationToken cancel, Action<string> sentProbe, Action<string> incoming)
        {
            var handle = Open(new Uri(url), true, RejectBody);
            try
            {
                Connected = true;
                var chunk = new byte[8192];
                byte[] writing = null;
                int offset = 0;
                using var message = new MemoryStream();
                while (!cancel.IsCancellationRequested)
                {
                    if (writing == null && outgoing.TryDequeue(out var packet))
                    {
                        writing = packet.Data;
                        offset = 0;
                        if (packet.Probe != null) sentProbe(packet.Probe);
                    }
                    if (writing != null)
                    {
                        offset = Send(handle, writing, offset);
                        if (offset == writing.Length) writing = null;
                    }
                    int code = curl_ws_recv(handle, chunk, (ulong)chunk.Length, out ulong bytes, out IntPtr meta);
                    if (code == Again)
                    {
                        if (writing != null || outgoing.IsEmpty) cancel.WaitHandle.WaitOne(5);
                        continue;
                    }
                    Check(code);
                    if (meta == IntPtr.Zero || bytes > (ulong)chunk.Length) break;
                    Frame frame = Marshal.PtrToStructure<Frame>(meta);
                    if ((frame.Flags & (Close | Binary)) != 0) break;
                    if ((frame.Flags & (Ping | Pong)) != 0) continue; // Automatic PONG is enabled.
                    if ((frame.Flags & Text) == 0 || frame.Left < 0 ||
                        message.Length + (long)bytes > MaxMessage - frame.Left) break;
                    message.Write(chunk, 0, (int)bytes);
                    if (frame.Left != 0 || (frame.Flags & More) != 0) continue;
                    incoming(Utf8.GetString(message.GetBuffer(), 0, (int)message.Length));
                    message.SetLength(0);
                }
            }
            finally { Connected = false; curl_easy_cleanup(handle); }
        }
    }
}
#endif
