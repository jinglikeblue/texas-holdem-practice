using System.Diagnostics;
using System.IO.Pipes;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text.Json;
using Holdem;
using Holdem.Server;

// Windows integration fixture. The executable under test and the data root are
// disposable copies. No command is ever issued to a pre-existing service.
static class LocalChecks
{
    static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    static string Id() => Guid.NewGuid().ToString("N");
    static void Check(bool pass, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!pass) throw new Exception("Local management regression at line " + line);
    }

    public static async Task Run(string source, bool quickOnly = false)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        string player = Environment.ProcessPath;
        string root = Path.Combine(Path.GetDirectoryName(player), Path.GetFileNameWithoutExtension(player) + "_Data", "RoomServer");
        string temp = Path.Combine(Path.GetTempPath(), "HoldemLocalChecks-" + Id());
        Directory.CreateDirectory(temp);
        Directory.CreateDirectory(root);
        // Copy only the framework-dependent test build, alongside the test apphost.
        foreach (string file in new[] { "Holdem.RoomServer.exe", "Holdem.RoomServer.dll", "Holdem.RoomServer.deps.json",
            "Holdem.RoomServer.runtimeconfig.json", "QRCoder.dll", "SQLitePCLRaw.core.dll",
            "SQLitePCLRaw.provider.winsqlite3.dll", "Microsoft.Data.Sqlite.dll" })
            File.Copy(Path.Combine(source, file), Path.Combine(root, file), true);
        string web = Path.Combine(temp, "web"), data = Path.Combine(temp, "scores");
        Directory.CreateDirectory(Path.Combine(web, "Build"));
        Directory.CreateDirectory(data);
        string version = System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(root, "Holdem.RoomServer.dll")).Version.ToString(3);
        File.WriteAllText(Path.Combine(web, "index.html"), $"productVersion: \"{version}\"");
        foreach (string extension in new[] { "loader.js", "wasm.unityweb", "framework.js.unityweb", "data.unityweb" })
            File.WriteAllText(Path.Combine(web, "Build", "Test." + extension), "test");
        string filePath = Path.Combine(data, "profits.jsonl");
        File.WriteAllText(filePath, """{"Hand":"test","Players":[{"Nick":"A","Profit":0,"Reached":2},{"Nick":"B","Profit":0,"Reached":2}]}""" + "\n");
        using var picker = new TcpListener(IPAddress.Loopback, 0);
        picker.Start();
        int port = ((IPEndPoint)picker.LocalEndpoint).Port;
        picker.Stop();
        string claim = Id();
        string board = Path.Combine(temp, "board");
        // The old friend database cannot seed the new board. Provide one
        // legitimate quick-table result so the clear/restore tests have data.
        void Seed(string location, bool quick)
        {
            using var writer = new SharedBoard(port, data, location, quickOnly:quick);
            var snapshot = new LocalStatus();
            writer.Describe(snapshot, "");
            writer.Enqueue(new SharedBoard.Deal(snapshot.Board, snapshot.Epoch, Id(), 5,
                [new(quick ? "新榜" : "旧榜", 20), new("B", -20)]));
            Check(writer.Healthy);
        }
        Seed(board, false);
        string ranked = BoardFiles.QuickRoot(board);
        Seed(ranked, true);
        var old = File.ReadAllBytes(Path.Combine(board, "board.sqlite"));
        var start = new ProcessStartInfo(Path.Combine(root, "Holdem.RoomServer.exe")) {
            CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = root
        };
        foreach (string arg in new[] { "--embedded", "--managed-by", Environment.ProcessId.ToString(), "--port",
            port.ToString(), "--data-dir", data, "--webroot", web, "--no-tray", "--test-board", board }) start.ArgumentList.Add(arg);
        using var server = Process.Start(start);
        Process active = server;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(quickOnly ? 180 : 85));
        CancellationToken cancel = timeout.Token;
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        var endpoint = new Uri($"ws://127.0.0.1:{port}/ws");
        NamedPipeClientStream lease = null;
        async Task<LocalStatus> Send(string op, LocalStatus target = null, string id = null, string typed = null, LocalRequest table = null)
        {
            Check(!active.HasExited);
            var pipe = new NamedPipeClientStream(".", LocalRequest.Pipe(port, active.Id), PipeDirection.InOut,
                PipeOptions.Asynchronous, System.Security.Principal.TokenImpersonationLevel.Identification);
            try
            {
                await pipe.ConnectAsync(3500, cancel);
                var req = new LocalRequest { Op = op, Claim = claim, Port = port, Instance = target?.Instance,
                    Id = id ?? Id(), Revision = target?.Revision ?? 0, Confirmation = typed,
                    Epoch = target?.Epoch ?? 0, Content = target?.Content ?? 0, Members = target?.Members ?? 0,
                    Board = target?.Board, Sources = target?.Sources };
                if (table != null)
                {
                    table.Claim = claim;
                    table.Instance = target.Instance;
                    table.Id = Id();
                    table.Port = port;
                    req = table;
                }
                var body = JsonSerializer.SerializeToUtf8Bytes(req, Json);
                await pipe.WriteAsync(BitConverter.GetBytes(body.Length), cancel);
                await pipe.WriteAsync(body, cancel);
                var size = new byte[4];
                await pipe.ReadExactlyAsync(size, cancel);
                int count = BitConverter.ToInt32(size);
                Check(count is > 0 and <= LocalRequest.MaxBytes);
                var bytes = new byte[count];
                await pipe.ReadExactlyAsync(bytes, cancel);
                var state = JsonSerializer.Deserialize<LocalStatus>(bytes, Json);
                Check(state.Id == req.Id && state.Pid == active.Id && state.Port == port);
                if (op == "hold" && state.Ok) { lease = pipe; pipe = null; }
                return state;
            }
            finally { pipe?.Dispose(); }
        }

        async Task<JsonElement> Exchange(ClientWebSocket socket, string op, string id = null, int socketPort = 0)
        {
            if (socket.State == WebSocketState.None) await socket.ConnectAsync(socketPort == 0 ? endpoint : new Uri($"ws://127.0.0.1:{socketPort}/ws"), cancel);
            await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { Protocol = RoomProtocol.Version, Op = op,
                Id = id ?? Id(), Nick = "Test", Capacity = 4, Pin = "3456" }), WebSocketMessageType.Text, true, cancel);
            byte[] buffer = new byte[65536];
            var message = await socket.ReceiveAsync(buffer.AsMemory(), cancel);
            Check(message.EndOfMessage);
            return JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, message.Count));
        }

        async Task<LocalStatus> Until(Func<LocalStatus, bool> condition)
        {
            for (int i = 0; i < 50; i++)
            {
                var s = await Send("status");
                if (condition(s)) return s;
                await Task.Delay(100, cancel);
            }
            throw new TimeoutException();
        }
        Process second = null;
        try
        {
            var ready = await Send("status");
            Check(ready.Ok && ready.DataPresent && ready.Directory == ranked && !ready.NeedsImport);
            Check(ready.Total == 2 && ready.Ranked == 1 && ready.Content == 1);
            Check(old.SequenceEqual(File.ReadAllBytes(Path.Combine(board, "board.sqlite"))));
            Check(File.Exists(Path.Combine(ranked, "friends-before-quick-board.sqlite")));
            Check(!(await Send("preview", ready)).Ok);
            Check(!(await Send("clear", ready, typed:port.ToString())).Ok);
            Check(!(await Send("clearShared", ready, typed:port.ToString())).Ok);
            if (quickOnly)
            {
                // Use the exact authenticated pipe used by the packaged client.
                var baseline = (ready.Board, ready.Epoch, ready.Content);
                async Task Restart()
                {
                    var state = await Send("status");
                    Check((await Send("stop", state, typed:LocalRequest.ForceStop)).Ok);
                    await active.WaitForExitAsync(cancel);
                    if (active != server) active.Dispose();
                    active = Process.Start(start);
                    ready = await Send("status");
                }
                await QuickChecks.Run(endpoint, command => Send(command.Op, ready, table:command), Restart, cancel);
                var updated = await Send("status");
                Check(updated.Ok && updated.Pending == 0 && updated.Board == baseline.Board &&
                    updated.Epoch == baseline.Epoch && updated.Content > baseline.Content);
                Check(old.SequenceEqual(File.ReadAllBytes(Path.Combine(board, "board.sqlite"))));
                Console.WriteLine("PASS quick settlements ranked, friend archive unchanged");
                return;
            }
            Check((await Send("hold", ready)).Ok);
            var held = await Send("status");
            Check(held.Holding && held.Holds == 1);
            using (var webHold = new ClientWebSocket())
            {
                var webReply = await Exchange(webHold, "web");
                Check(webReply.GetProperty("Type").GetString() == "web");
                var other = await Send("status");
                Check(other.Shares == 1 && !other.Sharing && other.StopBlock != null && other.ClearBlock != null);
                Check(!(await Send("stop", other)).Ok);
                Check(!(await Send("stop", other, typed:LocalRequest.ForceStop)).Ok);
            }
            var stale = await Until(s => s.Shares == 0);
            using (var share = new ClientWebSocket())
            {
                await Exchange(share, "web", claim);
                var mine = await Send("status");
                Check(mine.Sharing && string.IsNullOrEmpty(mine.StopBlock));
            }
            await Until(s => s.Shares == 0);
            Check(!(await Send("stop", stale)).Ok);
            using var reserve = new TcpListener(IPAddress.Loopback, 0);
            reserve.Start();
            int otherPort = ((IPEndPoint)reserve.LocalEndpoint).Port;
            reserve.Stop();
            var sibling = new ProcessStartInfo(start.FileName) { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = root };
            foreach (string arg in new[] { "--port", otherPort.ToString(), "--test-board", board, "--no-tray",
                "--data-dir", Path.Combine(temp, "other"), "--webroot", web }) sibling.ArgumentList.Add(arg);
            second = Process.Start(sibling);
            var joined = await Until(s => s.Ports?.Length == 2);
            Check(joined.Ports.Contains(otherPort));
            bool listening = false;
            for (int i=0; i<40 && !listening; i++)
            {
                try
                {
                    var info = await http.GetFromJsonAsync<JsonElement>($"http://127.0.0.1:{otherPort}/health", cancel);
                    Check(info.GetProperty("boardScope").GetString() == "machine" &&
                        info.GetProperty("quickRanks").GetBoolean() && info.EnumerateObject().Count() == 5);
                    listening = true;
                }
                catch (HttpRequestException) { await Task.Delay(100,cancel); }
            }
            Check(listening);
            // Both processes use only the fixture's TestPlayer profile. This
            // endpoint rejects foreign origins and never returns score data.
            async Task<string> Profile(int p, string operation, string body, bool allowed = true)
            {
                string origin = $"http://127.0.0.1:{p}";
                using var message = new HttpRequestMessage(HttpMethod.Post, origin + "/_holdem/nickname");
                message.Headers.Add("X-Holdem-Profile", operation);
                message.Headers.Add("Origin", allowed ? origin : "https://untrusted.example");
                message.Content = new StringContent(body);
                using var answer = await http.SendAsync(message, cancel);
                if (!allowed) { Check(answer.StatusCode == HttpStatusCode.NotFound); return null; }
                Check(answer.IsSuccessStatusCode && answer.Headers.CacheControl.NoStore);
                var fields = await answer.Content.ReadFromJsonAsync<JsonElement>(cancel);
                Check(fields.EnumerateObject().Count() == 1);
                return fields.GetProperty("nickname").GetString();
            }
            Check(await Profile(port, "read", "") == "");
            Check(await Profile(port, "save", "同名Alice") == "同名Alice");
            Check(await Profile(otherPort, "seed", "旧值") == "同名Alice");
            Check(await Profile(otherPort, "save", "007") == "007");
            Check(await Profile(port, "read", "") == "007");
            Check(await Profile(otherPort, "save", "清风River_01") == "清风River_01");
            await Profile(otherPort, "save", "入侵", false);
            Check(await Profile(port, "read", "") == "清风River_01");
            Console.WriteLine("PASS two device-profile endpoints, migration, update, origin and non-disclosure");
            async Task<JsonElement> Board(int p)
            {
                using var socket = new ClientWebSocket();
                var reply = await Exchange(socket, "leaders", socketPort:p);
                Check(reply.GetProperty("QuickRanks").GetBoolean() && reply.GetProperty("BoardScope").GetString()=="machine" && !reply.TryGetProperty("Ports",out _) &&
                    !reply.TryGetProperty("Directory",out _) && !reply.TryGetProperty("Instance",out _));
                return reply;
            }
            var primary = await Board(port);
            Check(primary.GetProperty("Leaders")[0].GetProperty("Nick").GetString() == "新榜");
            var readOnly = await Board(otherPort);
            Check(primary.GetProperty("BoardEpoch").GetInt64() == readOnly.GetProperty("BoardEpoch").GetInt64());
            Check(primary.GetProperty("BoardVersion").GetInt64() == readOnly.GetProperty("BoardVersion").GetInt64());
            using (var wrong = new ClientWebSocket())
                Check((await Exchange(wrong,"clearShared", socketPort:otherPort)).GetProperty("Type").GetString()=="error");
            using (var otherWeb = new ClientWebSocket())
            {
                await Exchange(otherWeb, "web", socketPort:otherPort);
                var busy = await Send("status");
                Check(busy.ClearBlock.Contains(otherPort.ToString()) && string.IsNullOrEmpty(busy.StopBlock));
                Check(!(await Send("clearShared", joined, typed:"清空共享榜")).Ok);
            }
            var idle = await Until(s => string.IsNullOrEmpty(s.ClearBlock));
            var operation = Id();
            var clear = await Send("clearShared", idle, operation, "清空共享榜");
            Check(clear.Ok && File.Exists(clear.Backup));
            var cleared = await Send("status");
            Check(cleared.Total == 0 && cleared.Epoch == idle.Epoch+1);
            Check((await Board(otherPort)).GetProperty("BoardEpoch").GetInt64() == cleared.Epoch);
            Check((await Send("result", cleared, operation)).Backup == clear.Backup);
            Check((await Send("clearShared", idle, operation, "清空共享榜")).Backup == clear.Backup);
            using var guest = new ClientWebSocket();
            Check((await Exchange(guest, "create", socketPort:otherPort)).GetProperty("Type").GetString() == "welcome");
            guest.Abort();
            var away = await Until(s=>s.ClearBlock?.Contains(otherPort.ToString()) == true);
            Check(string.IsNullOrEmpty(away.StopBlock) && !second.HasExited);
            // A disconnected seat still blocks board maintenance, but no longer blocks this local stop.
            using (var offline = new ClientWebSocket())
            {
                Check((await Exchange(offline, "create")).GetProperty("Type").GetString() == "welcome");
                var connected = await Until(s => s.Online == 1 && s.Rooms == 1);
                Check(connected.NeedsStopConfirmation && !(await Send("stop", connected)).Ok);
                offline.Abort();
            }
            var solo = await Until(s => s.Offline == 1 && !s.NeedsStopConfirmation);
            Check(solo.Offline == 1 && solo.Online == 0 && string.IsNullOrEmpty(solo.StopBlock));
            Check(solo.ClearBlock != null && !(await Send("clearShared", solo, typed:"清空共享榜")).Ok);
            Check((await Send("stop", solo)).Ok);
            await server.WaitForExitAsync(cancel);
            Check(!second.HasExited && (await Board(otherPort)).GetProperty("BoardVersion").GetInt64()==0);
            Console.WriteLine("PASS managed + independent processes, stale status, other holds, protected clear and direct offline-only stop");

            // No room means no stop prompt. Keep other services and their rankings untouched.
            active = Process.Start(start);
            var empty = await Until(s => s.Rooms == 0);
            Check(empty.Online == 0 && empty.Offline == 0 && !empty.NeedsStopConfirmation && empty.Instance != solo.Instance);
            Check(!(await Send("stop", solo, typed:LocalRequest.ForceStop)).Ok);
            Check((await Send("stop", empty)).Ok);
            await active.WaitForExitAsync(cancel);
            active.Dispose();
            active = server;
            Check(!second.HasExited);
            Console.WriteLine("PASS immediate empty service stop without confirmation, sibling still running");

            // Restart the isolated service. An online stop must be explicit and tied to the exact connections.
            active = Process.Start(start);
            var beforeJoin = await Until(s => s.Rooms == 0);
            using var first = new ClientWebSocket();
            var welcome = await Exchange(first, "create");
            string code = welcome.GetProperty("Code").GetString(), token = welcome.GetProperty("Token").GetString();
            var beforeDisconnect = await Until(s => s.Online == 1);
            Check(!(await Send("stop", beforeJoin)).Ok);
            first.Abort();
            var disconnected = await Until(s => s.Offline == 1 && !s.NeedsStopConfirmation);
            using var replacement = new ClientWebSocket();
            await replacement.ConnectAsync(endpoint, cancel);
            async Task Write(ClientWebSocket peer, object packet) =>
                await peer.SendAsync(JsonSerializer.SerializeToUtf8Bytes(packet, Json), WebSocketMessageType.Text, true, cancel);
            async Task<JsonElement> Read(ClientWebSocket peer, string type)
            {
                var buffer = new byte[65536];
                for (int n = 0; n < 32; n++)
                {
                    var frame = await peer.ReceiveAsync(buffer.AsMemory(), cancel);
                    Check(frame.EndOfMessage && frame.MessageType == WebSocketMessageType.Text);
                    var packet = JsonSerializer.Deserialize<JsonElement>(buffer.AsSpan(0, frame.Count));
                    if (packet.GetProperty("Type").GetString() == type) return packet;
                }
                throw new Exception("Missing " + type);
            }
            await Write(replacement, new { Protocol = RoomProtocol.Version, Op = "resume", Code = code, Token = token });
            var restored = await Read(replacement, "welcome");
            string invitation = restored.GetProperty("Invite").GetString().Split('/').Last();
            var resumed = await Until(s => s.Online == 1);
            Check(resumed.Revision != beforeDisconnect.Revision);
            Check(!(await Send("stop", disconnected)).Ok && !(await Send("stop", beforeDisconnect, typed:LocalRequest.ForceStop)).Ok);
            Check(!(await Send("stop", resumed, typed:"确定")).Ok);
            // Even a confirmed stop must first verify the durable outbox.
            string pending = Path.Combine(data, "PendingQuick", port.ToString(), "fixture.tmp");
            File.WriteAllText(pending, "test");
            Check(!(await Send("stop", resumed, typed:LocalRequest.ForceStop)).Ok);
            File.Move(pending, Path.Combine(temp, "saved-fixture"));
            await Write(replacement, new { Protocol = RoomProtocol.Version, Op = "sync" });
            await Read(replacement, "state");
            using var secondRoom = new ClientWebSocket();
            await Exchange(secondRoom, "create");
            var two = await Until(s => s.Online == 2 && s.Rooms == 2);
            Check(!(await Send("stop", resumed, typed:LocalRequest.ForceStop)).Ok);
            secondRoom.Abort();
            var mixed = await Until(s => s.Online == 1 && s.Offline == 1 && s.Rooms == 2);
            Check(mixed.NeedsStopConfirmation && !(await Send("stop", mixed)).Ok);
            // Leave a hand in progress with an invited spectator and an
            // external PIN applicant. Only the people inside the room count.
            using var seated = new ClientWebSocket();
            using var watcher = new ClientWebSocket();
            using var applicant = new ClientWebSocket();
            async Task Join(ClientWebSocket peer, string nickname, string key, string expected)
            {
                await peer.ConnectAsync(endpoint, cancel);
                await Write(peer, new { Protocol = RoomProtocol.Version, Op = "join", Nick = nickname,
                    Code = code, Pin = "3456", InviteKey = key, Id = Id() });
                await Read(peer, expected);
            }
            await Join(seated, "Guest", null, "welcome");
            await Write(replacement, new { Protocol = RoomProtocol.Version, Op = "start", Id = Id() });
            for (int i = 0; ; i++)
            {
                var s = await Read(replacement, "state");
                if (s.GetProperty("HasHand").GetBoolean()) break;
                Check(i < 8);
            }
            await Join(watcher, "Watch", invitation, "welcome");
            await Join(applicant, "Waiting", null, "pending");
            var playing = await Until(s => s.Online == 3 && s.Offline == 1 && s.Rooms == 2);
            Check(playing.Content == cleared.Content && playing.ClearBlock != null);
            Check(!(await Send("stop", mixed, typed:LocalRequest.ForceStop)).Ok);
            Check(!(await Send("stop", playing)).Ok);
            Check((await Send("stop", playing, typed:LocalRequest.ForceStop)).Ok);
            var closing = await Read(replacement, "removed");
            Check(closing.GetProperty("Message").GetString().Contains("服务器已关闭"));
            await Read(seated, "removed");
            await Read(watcher, "removed");
            await Read(applicant, "denied");
            seated.Abort();
            watcher.Abort();
            applicant.Abort();
            replacement.Abort();
            await active.WaitForExitAsync(cancel);
            var remaining = await Board(otherPort);
            Check(!second.HasExited && remaining.GetProperty("BoardEpoch").GetInt64()==cleared.Epoch &&
                remaining.GetProperty("BoardVersion").GetInt64()==playing.Content);
            Console.WriteLine("PASS forced mixed-room stop, rejoin invalidates approval, outbox failure leaves room live, removal and sibling isolation");
            Console.WriteLine("PASS force close during play, spectator counted once, PIN applicant notified and no artificial winner");
        }
        finally
        {
            lease?.Dispose();
            // Both Process handles were started by this fixture with unique temp folders.
            foreach (var child in new[] { server, second, active })
            {
                if (child == null || child.HasExited) continue;
                child.Kill();
                await child.WaitForExitAsync();
            }
            if (active != server) active.Dispose();
            second?.Dispose();
        }
    }
}
