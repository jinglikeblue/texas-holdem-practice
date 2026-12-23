#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace Holdem
{
    // Worker tasks can finish after Unity starts unloading. Keep health and
    // pipe serialization entirely managed, including the last probe at exit.
    // A healthy website alone cannot authorize local control commands.
    internal sealed class WindowsService
    {
        public int Port, Pid, Protocol;
        public string Scope, Version, State, Reason, BoardScope;
        public long Started;
        public LocalStatus Info;
        public bool Running => State == "运行中";
        public bool Known => State != "无法确认";
        public bool Managed => Running && Info != null && !Info.Busy;
        public bool CanMaintain => Managed && Info.CanMaintain;
        public bool Stopped => State == "已停止";
        public bool Free => State == "未运行";
        public bool Same(WindowsService other) => other != null && Port == other.Port &&
            Pid == other.Pid && Started == other.Started && Info?.Instance == other.Info?.Instance;

        [Serializable]
        sealed class Health
        {
            public string service = null, version = null, boardScope = null;
            public bool quickRanks = false;
            public int protocol = 0;
        }

        [DllImport("iphlpapi.dll")]
        static extern uint GetExtendedTcpTable(IntPtr table, ref int bytes, bool sorted, int family, int type, int reserved);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr value);
        [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);
        [DllImport("kernel32.dll")]
        static extern bool GetProcessTimes(IntPtr process, out long creation, out long end, out long kernel, out long user);
        [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
        [DllImport("advapi32.dll")]
        static extern bool GetTokenInformation(IntPtr token, int type, IntPtr info, int length, out int needed);
        [DllImport("advapi32.dll")] static extern bool EqualSid(IntPtr a, IntPtr b);

        static bool TokenUser(IntPtr process, IntPtr memory)
        {
            if (!OpenProcessToken(process, 8, out var token)) return false;
            try { return GetTokenInformation(token, 1, memory, 512, out _); }
            finally { CloseHandle(token); }
        }

        // Hold the process handle while comparing start time, installation path
        // and account. PID recycling or failure to inspect any field fails closed.
        static long ProcessIdentity(int pid, string expected = null)
        {
            IntPtr process = OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return 0;
            try
            {
                if (!GetProcessTimes(process, out long created, out long ended, out _, out _) || ended != 0) return 0;
                if (expected == null) return created;
                int length = 32768;
                var path = new StringBuilder(length);
                if (!QueryFullProcessImageName(process, 0, path, ref length) ||
                    !string.Equals(path.ToString(), expected, StringComparison.OrdinalIgnoreCase)) return 0;
                var buffer = Marshal.AllocHGlobal(1024);
                try
                {
                    var other = IntPtr.Add(buffer, 512);
                    if (!TokenUser(process, buffer) || !TokenUser(GetCurrentProcess(), other) ||
                        !EqualSid(Marshal.ReadIntPtr(buffer), Marshal.ReadIntPtr(other))) return 0;
                }
                finally { Marshal.FreeHGlobal(buffer); }
                return created;
            }
            finally { CloseHandle(process); }
        }

        // MIB_TCPTABLE_OWNER_PID. Only a unique IPv4 loopback/wildcard listener
        // is eligible. A listener on another adapter still blocks a LAN launch.
        static int Listener(int port, out string scope)
        {
            scope = "未知";
            int length = 0;
            const int ipv4 = 2, listening = 3;
            GetExtendedTcpTable(IntPtr.Zero, ref length, false, ipv4, listening, 0);
            if (length < 4 || length > 16 * 1024 * 1024) return -1;
            var memory = Marshal.AllocHGlobal(length);
            try
            {
                if (GetExtendedTcpTable(memory, ref length, false, ipv4, listening, 0) != 0) return -1;
                int found = 0, count = Marshal.ReadInt32(memory);
                if (count < 0 || count > (length - 4) / 24) return -1;
                for (int i = 0; i < count; i++)
                {
                    int row = 4 + i * 24;
                    if (Marshal.ReadByte(memory, row + 8) * 256 + Marshal.ReadByte(memory, row + 9) != port) continue;
                    int address = Marshal.ReadInt32(memory, row + 4);
                    if (address != 0 && address != 0x0100007f) { if (found == 0) found = -2; continue; }
                    if (found > 0) return -1;
                    found = Marshal.ReadInt32(memory, row + 20);
                    scope = address == 0 ? "局域网" : "仅本机";
                }
                return found;
            }
            finally { Marshal.FreeHGlobal(memory); }
        }

        static Health ReadHealth(int port)
        {
            var request = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/health");
            request.AllowAutoRedirect = request.UseDefaultCredentials = request.KeepAlive = false;
            request.Proxy = null;
            request.Timeout = request.ReadWriteTimeout = 1300;
            using var response = (HttpWebResponse)request.GetResponse();
            if (response.StatusCode != HttpStatusCode.OK || response.ContentLength > 4096) return null;
            using var stream = response.GetResponseStream();
            var bytes = new byte[4097];
            int size = 0;
            while (size < bytes.Length)
            {
                int n = stream.Read(bytes, size, bytes.Length - size);
                if (n == 0) break;
                size += n;
            }
            if (size == 0 || size == bytes.Length) return null;
            try { return JsonConvert.DeserializeObject<Health>(Encoding.UTF8.GetString(bytes, 0, size)); }
            catch (JsonException) { return null; }
        }

        public static WindowsService Unknown(int port) => new WindowsService {
            Port = port, State = "无法确认", Scope = "未知", Reason = "本次检查未完成，请刷新后再试"
        };

        public static async Task<WindowsService> Inspect(int port, string exe, string version, string claim)
        {
            var work = Task.Run(() => Probe(port, exe, version, claim));
            return await Task.WhenAny(work, Task.Delay(1500)).ConfigureAwait(false) == work ?
                await work.ConfigureAwait(false) : Unknown(port);
        }

        static WindowsService Probe(int port, string exe, string version, string claim)
        {
            var item = Unknown(port);
            try
            {
                int pid = Listener(port, out item.Scope);
                if (pid == -1) return item;
                if (pid == 0)
                {
                    if (!HasParkedTray(port)) { item.State = "未运行"; item.Reason = ""; return item; }
                    // A retained tray has no TCP listener. Check the process,
                    // user, install path and per-stop nonce through the wake pipe.
                    item.State = "已停止";
                    item.Version = version;
                    var parked = item.Send("status", exe, claim);
                    if (parked?.Ok != true || !parked.WithTray || !parked.Stopped) return Unknown(port);
                    item.Info = parked;
                    item.Protocol = RoomProtocol.Version;
                    item.Scope = parked.Lan ? "局域网" : "仅本机";
                    item.Reason = "已释放端口，托盘保留原配置";
                    return item;
                }
                if (pid > 0)
                {
                    item.Pid = pid;
                    item.Started = ProcessIdentity(pid);
                }
                Health health = null;
                try { if (pid > 0) health = ReadHealth(port); }
                catch (WebException e) when (e.Response != null) { e.Response.Dispose(); }
                if (health?.service != "Holdem" || health.protocol <= 0)
                {
                    item.State = "端口被占用";
                    item.Reason = "未识别为房间服务，不能启动或管理";
                    return item;
                }
                if (Listener(port, out _) != pid || ProcessIdentity(pid) != item.Started) return Unknown(port);
                item.State = "运行中";
                item.Protocol = health.protocol;
                // Old and new hosts use separate, incompatible score histories.
                item.BoardScope = health.quickRanks ? health.boardScope : "legacy";
                item.Version = System.Version.TryParse(health.version, out var valid) ? valid.ToString() : "未知";
                item.Reason = "无法核验本机管理通道，请由启动者管理";
                if (item.Protocol != RoomProtocol.Version || item.Version != version)
                    item.Reason = "版本不匹配，升级后由 Windows 客户端启动才可管理";
                else if (item.Started > 0 && ProcessIdentity(pid, exe) == item.Started)
                {
                    var result = item.Send("status", exe, claim);
                    if (result?.Ok == true) { item.Info = result; item.Reason = result.Message; }
                }
            }
            catch (Exception) { /* A timeout or denied process query cannot elevate a service. */ }
            return item;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool WaitNamedPipeW(string path, int milliseconds);

        public static bool HasParkedTray(int port)
        {
            if (WaitNamedPipeW(@"\\.\pipe\" + LocalRequest.Parked(port), 1)) return true;
            // Treat a busy or inaccessible pipe as occupied, not as a free port.
            return Marshal.GetLastWin32Error() != 2;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFile(string path, uint access, int share, IntPtr security, int disposition, int flags, IntPtr template);
        [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(IntPtr pipe, out int pid);
        [DllImport("kernel32.dll")]
        static extern bool PeekNamedPipe(IntPtr pipe, IntPtr data, int size, IntPtr read, out int available, IntPtr remaining);
        [DllImport("kernel32.dll")]
        static extern bool WriteFile(IntPtr pipe, byte[] data, int size, out int written, IntPtr overlapped);
        [DllImport("kernel32.dll")]
        static extern bool ReadFile(IntPtr pipe, [Out] byte[] data, int size, out int read, IntPtr overlapped);

        // A retained handle is a lease independent of the page and the web socket.
        internal sealed class Hold : IDisposable
        {
            IntPtr handle;
            public Hold(IntPtr pipe) { handle = pipe; }
            public void Dispose()
            {
                var pipe = Interlocked.Exchange(ref handle, IntPtr.Zero);
                if (pipe != IntPtr.Zero) CloseHandle(pipe);
            }
        }

        static byte[] Receive(IntPtr pipe, int size, System.Diagnostics.Stopwatch timer, int timeout)
        {
            if (size < 1 || size > LocalRequest.MaxBytes) throw new IOException();
            while (timer.ElapsedMilliseconds < timeout)
            {
                if (!PeekNamedPipe(pipe, IntPtr.Zero, 0, IntPtr.Zero, out int ready, IntPtr.Zero)) break;
                if (ready >= size)
                {
                    byte[] data = new byte[size];
                    if (!ReadFile(pipe, data, size, out int n, IntPtr.Zero) || n != size) break;
                    return data;
                }
                Thread.Sleep(8);
            }
            throw new IOException("管道未响应");
        }

        public LocalStatus Send(string op, string exe, string claim, string id = null, string confirm = null,
            Action<Hold> retain = null, LocalRequest table = null)
        {
            bool discover = Stopped && op == "status" && Pid == 0;
            if (Listener(Port, out _) != (Stopped ? 0 : Pid) ||
                !discover && (Pid <= 0 || Started <= 0 || ProcessIdentity(Pid, exe) != Started)) return null;
            if (Info != null && !Info.CanMaintain && op != "stop" && op != "start" && op != "status" &&
                !(Info.CanManageTables && LocalRequest.IsTableAction(op))) return null;
            var request = new LocalRequest {
                Op = op, Claim = claim, Id = id ?? Guid.NewGuid().ToString("N"), Port = Port, Confirmation = confirm,
                Instance = Info?.Instance, Revision = Info?.Revision ?? 0, Board = Info?.Board, Sources = Info?.Sources,
                Members = Info?.Members ?? 0, Epoch = Info?.Epoch ?? 0, Content = Info?.Content ?? 0
            };
            if (table != null)
            {
                if (!LocalRequest.IsTableAction(op) || Info?.CanManageTables != true) return null;
                // Operation identity and routing remain tied to the inspected service.
                request.Code = table.Code;
                request.TableName = table.TableName;
                request.Capacity = table.Capacity;
                request.SmallBlind = table.SmallBlind;
                request.BuyMin = table.BuyMin;
                request.BuyMax = table.BuyMax;
                request.MinManual = table.MinManual;
                request.MaxManual = table.MaxManual;
                request.AutoAway = table.AutoAway;
                request.AwaySeconds = table.AwaySeconds;
                request.TableRevision = table.TableRevision;
                request.TableStamp = table.TableStamp;
                request.Offset = table.Offset;
                request.Confirmation = table.Confirmation;
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int timeout = op == "status" ? 850 : op == "clearShared" || op == "merge" || op == "preview" ? 20000 : 4500;
            string path = @"\\.\pipe\" + (Stopped ? LocalRequest.Parked(Port) : LocalRequest.Pipe(Port, Pid));
            IntPtr pipe;
            do
            {
                // SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, no impersonation.
                pipe = CreateFile(path, 0xc0000000, 0, IntPtr.Zero, 3, 0x110000, IntPtr.Zero);
                if (pipe != new IntPtr(-1)) break;
                if (watch.ElapsedMilliseconds >= 110) return null;
                Thread.Sleep(12);
            } while (true);
            try
            {
                if (!GetNamedPipeServerProcessId(pipe, out int owner)) return null;
                if (discover) { Pid = owner; Started = ProcessIdentity(owner, exe); }
                if (Started == 0 || owner != Pid || ProcessIdentity(Pid, exe) != Started) return null;
                var body = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(request));
                var frame = new byte[4 + body.Length];
                BitConverter.GetBytes(body.Length).CopyTo(frame, 0);
                body.CopyTo(frame, 4);
                if (!WriteFile(pipe, frame, frame.Length, out int sent, IntPtr.Zero) || sent != frame.Length) return null;
                int size = BitConverter.ToInt32(Receive(pipe, 4, watch, timeout), 0);
                string raw = Encoding.UTF8.GetString(Receive(pipe, size, watch, timeout));
                // LocalStatus has a sender-side default schema. Require an
                // explicit wire value instead of accepting an omitted field.
                var result = new LocalStatus { Schema = 0 };
                try { JsonConvert.PopulateObject(raw, result); }
                catch (JsonException) { return null; }
                if (result.Schema != LocalRequest.Protocol || result.Id != request.Id ||
                    result.Port != Port || result.Pid != Pid || result.Version != Version ||
                    !Guid.TryParseExact(result.Instance, "N", out _) || Info != null && Info.Instance != result.Instance) return null;
                if (result.Ok && op == "hold" && retain != null)
                {
                    retain(new Hold(pipe));
                    pipe = IntPtr.Zero;
                }
                return result;
            }
            finally { if (pipe != IntPtr.Zero) CloseHandle(pipe); }
        }

        // Readiness requires a new service instance on the same trusted tray
        // process, with the exact original address scope.
        public static LocalStatus Resume(int port, string exe, string version, string claim, WindowsService expected = null)
        {
            var paused = expected ?? Probe(port, exe, version, claim);
            if (!paused.Stopped || paused.Info?.Stopped != true) return new LocalStatus { Message = "托盘状态已变化，请刷新后重试" };
            var result = paused.Send("start", exe, claim);
            if (result?.Ok == false) return result;
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 15000)
            {
                Thread.Sleep(140);
                int listening = Listener(port, out _);
                if (listening > 0 && listening != paused.Pid) return new LocalStatus { Message = "目标端口已被其他进程占用" };
                if (listening != paused.Pid) continue;
                var active = Probe(port, exe, version, claim);
                if (active.Managed && active.Pid == paused.Pid && active.Started == paused.Started &&
                    active.Info.Instance != paused.Info.Instance && active.Scope == paused.Scope) return active.Info;
            }
            return new LocalStatus { Message = "15 秒内未能核实启动结果，请刷新或查看托盘日志" };
        }

        public bool StoppedSafely(string exe, string claim)
        {
            if (Listener(Port, out _) != 0) return false;
            if (Info?.WithTray != true) return Exited();
            var paused = Probe(Port, exe, Version, claim);
            return paused.Stopped && paused.Pid == Pid && paused.Started == Started && paused.Info?.Stopped == true;
        }

        public bool Exited()
        {
            try
            {
                using var old = System.Diagnostics.Process.GetProcessById(Pid);
                if (old.HasExited) return true;
                long now = ProcessIdentity(Pid);
                return now > 0 && now != Started;
            }
            catch (ArgumentException) { return true; }
            catch (Exception) { return false; }
        }
    }
}
#endif
