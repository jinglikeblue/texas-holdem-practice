using System;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#else
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#endif

namespace Holdem
{
    // The main thread owns all Unity objects. Only complete UTF-8 text frames cross this boundary.
    internal sealed class RoomSocket
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void HoldemConnect(string address, string hello);
        [DllImport("__Internal")] static extern void HoldemSend(string text);
        [DllImport("__Internal")] static extern int HoldemClosed();
        [DllImport("__Internal")] static extern double HoldemRoomRtt();
        public double PingMs => HoldemRoomRtt();
        [DllImport("__Internal")] static extern string HoldemRead();
        [DllImport("__Internal")] static extern void HoldemDisconnect(int leave, int protocol);

        public RoomSocket(string url, string hello) { HoldemConnect(url, hello); }
        public string Read() => HoldemRead();
        public bool Closed => HoldemClosed() != 0;
        public void Send(string json) => HoldemSend(json);
        public void Close(bool leave) => HoldemDisconnect(leave ? 1 : 0, RoomProtocol.Version);
#else
        readonly ClientWebSocket socket;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        readonly WindowsSecureTransport secure;
#endif
        // Timestamp complete messages on the worker. A slow main-thread
        // render frame must not make a healthy socket appear slower.
        readonly struct Incoming
        {
            public readonly string Json;
            public readonly double Received;
            public Incoming(string json, double received) { Json = json; Received = received; }
        }

        static double Milliseconds => System.Diagnostics.Stopwatch.GetTimestamp() *
            (1000d / System.Diagnostics.Stopwatch.Frequency);
        readonly ConcurrentQueue<Incoming> inbox = new ConcurrentQueue<Incoming>();
        readonly RoomLatency latency = new RoomLatency();
        double readAt;
        readonly CancellationTokenSource cancel = new CancellationTokenSource();
        readonly SemaphoreSlim writes = new SemaphoreSlim(1);
        volatile bool closed;
        public bool Closed => closed;
        public string Read()
        {
            if (!inbox.TryDequeue(out var message)) return null;
            readAt = message.Received;
            return message.Json;
        }

        // The native socket keeps receiving while the render thread is paused.
        public int LastMessageAgeMs => (int)Math.Min(int.MaxValue, Math.Max(0, Milliseconds - readAt));
        public double PingMs { get { lock (latency) return latency.Read(Milliseconds); } }
        public void InvalidatePing() { lock (latency) latency.Invalidate(); }
        public void ReceivePong(string id) { lock (latency) latency.Reply(id, readAt); }
        public void SendProbe(string json, string id) { _ = Write(json, id); }

        void ProbeSent(string id) { lock (latency) latency.Sent(id, Milliseconds); }

        void Receive(string json)
        {
            if (inbox.Count >= 128) throw new IOException("Incoming message limit");
            inbox.Enqueue(new Incoming(json, Milliseconds));
        }

        public RoomSocket(string url, string hello)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (url.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            {
                secure = new WindowsSecureTransport();
                if (!secure.Queue(hello)) { Stop(); return; }
                _ = Task.Factory.StartNew(() =>
                {
                    try { secure.Run(url, cancel.Token, ProbeSent, Receive); }
                    catch (Exception) { /* The existing reconnect flow handles a closed transport. */ }
                    finally { Stop(); }
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                return;
            }
#endif
            socket = new ClientWebSocket();
            _ = Connect(url, hello);
        }

        async Task Connect(string url, string hello)
        {
            try
            {
                await socket.ConnectAsync(new Uri(url), cancel.Token).ConfigureAwait(false);
                await Write(hello).ConfigureAwait(false);
                var chunk = new byte[8192];
                using (var buffer = new MemoryStream())
                {
                    while (!closed && socket.State == WebSocketState.Open)
                    {
                        var piece = await socket.ReceiveAsync(new ArraySegment<byte>(chunk), cancel.Token).ConfigureAwait(false);
                        if (piece.MessageType != WebSocketMessageType.Text || buffer.Length + piece.Count > 2097152) break;
                        buffer.Write(chunk, 0, piece.Count);
                        if (!piece.EndOfMessage) continue;
                        Receive(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length));
                        buffer.SetLength(0);
                    }
                }
            }
            catch (Exception) { /* The UI retries a dropped session without exposing socket details. */ }
            finally { Stop(); }
        }

        public void Send(string json) { _ = Write(json); }

        async Task Write(string text, string probe = null)
        {
            try
            {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                if (secure != null)
                {
                    if (!closed && !secure.Queue(text, probe)) Stop();
                    return;
                }
#endif
                await writes.WaitAsync(cancel.Token).ConfigureAwait(false);
                try
                {
                    var bytes = new ArraySegment<byte>(Encoding.UTF8.GetBytes(text));
                    // Exclude time waiting for other writes and never hold the
                    // meter lock while performing I/O.
                    if (probe != null) ProbeSent(probe);
                    await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancel.Token).ConfigureAwait(false);
                }
                finally { writes.Release(); }
            }
            catch (Exception) { Stop(); }
        }

        public void Close(bool leave)
        {
            bool open = socket?.State == WebSocketState.Open;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            open |= secure?.Connected == true;
#endif
            if (leave && !closed && open)
            {
                // The server acknowledges the explicit leave before it closes the socket.
                cancel.CancelAfter(1500);
                Send("{\"Op\":\"leave\",\"Protocol\":" + RoomProtocol.Version + "}");
            }
            else Stop();
        }

        void Stop()
        {
            if (closed) return;
            closed = true;
            cancel.Cancel();
            socket?.Dispose();
        }
#endif
    }
}
