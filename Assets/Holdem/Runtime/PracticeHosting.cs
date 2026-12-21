using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using UnityEngine;
using Process = System.Diagnostics.Process;

namespace Holdem
{
    // Desktop web sharing and local room creation share one self-contained process.
    // The browser and editor never start a listener.
    public sealed partial class PracticeGame
    {
        static bool CanHostHere
        {
            get
            {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        RoomCommand localCreate;
        bool OpeningLocalRoom => localCreate != null;
        int localPort = RoomProtocol.DefaultPort;
        string DesktopAddress => "127.0.0.1:" + localPort;
        string LocalSocketUrl => "ws://" + DesktopAddress + "/ws";
        bool IsDesktopEndpoint(string url) => url == LocalSocketUrl || url == "ws://localhost:" + localPort + "/ws";
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        Process startingService;
        static string ServiceFolder => Path.Combine(Application.dataPath, "RoomServer");
        string PortError => "本机端口 " + localPort + " 不可用，请检查占用或更换服务地址";

        // A refused Windows socket can take seconds to complete. Check the local
        // listener table first, then use the real protocol to establish readiness.
        bool? HasLocalListener()
        {
            try
            {
                foreach (var listener in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
                    if (listener.Port == localPort && (listener.Address.Equals(IPAddress.Any) ||
                        listener.Address.Equals(IPAddress.Loopback) || listener.Address.Equals(IPAddress.IPv6Any)))
                        return true;
                return false;
            }
            catch (Exception) { return null; } // The WebSocket probe works without this optimization.
        }

        // A user can click Create before the menu's background launch has finished.
        // Only the caller decides how a startup error is presented.
        string StartLocalHost()
        {
            if (startingService != null) return startingService.HasExited ? PortError : null;
            string file = Path.Combine(ServiceFolder, "Holdem.RoomServer.exe");
            if (!File.Exists(file)) return "缺少内嵌服务，请重新完整解压 Windows 包";
            try
            {
                startingService = Process.Start(new System.Diagnostics.ProcessStartInfo {
                    FileName = file, WorkingDirectory = ServiceFolder, UseShellExecute = false, CreateNoWindow = true,
                    WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                    Arguments = "--lan --embedded --port " + localPort
                });
                return startingService == null ? "无法启动内嵌服务，请检查运行权限" : null;
            }
            catch (Exception) { return "无法启动内嵌服务，请检查文件和运行权限"; }
        }

        // Do not take down an older game. Only retry the local, read-only web / ping
        // handshake, never a user's remote join or a create whose outcome is unknown.
        bool ShareAlongsideOldVersion(RoomMessage reply)
        {
            if (localPort >= RoomProtocol.LastLocalPort || !RoomProtocol.OlderService(reply)) return false;
            bool useLocal = RoomProtocol.ParseAddress(serverAddress, out var url, out string code) &&
                string.IsNullOrEmpty(code) && IsDesktopEndpoint(url);
            localPort++;
            if (useLocal) serverAddress = DesktopAddress;
            if (OpeningLocalRoom)
            {
                wire?.Close(false);
                wire = null;
                endpoint = LocalSocketUrl;
                nextAttempt = Now;
            }
            CloseWebShare();
            webAttempt = Now;
            webDeadline = Now + 15;
            if (useLocal && InRoomBrowser)
            {
                if (BrowsingRooms) ResetDirectory();
                dirty = true;
            }
            return true;
        }

        void ReleaseLaunchHandle()
        {
            // This releases only our handle. The service itself observes its web hosts and rooms.
            startingService?.Dispose();
            startingService = null;
        }
#endif

        void PrepareLocalRoom(RoomCommand request)
        {
            // Send only a non-mutating probe until a compatible service answers. Reuse
            // that socket for the one create command, including after a cold start.
            endpoint = LocalSocketUrl;
            localCreate = request;
            deadline = Now + 15;
            nextAttempt = 0;
        }

        void CancelLocalHostCheck()
        {
            localCreate = null;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (!StartingWebShare) ReleaseLaunchHandle();
#endif
        }

        void PumpLocalHost()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (Now >= deadline) { FailEntry(PortError); return; }
            if (wire == null)
            {
                if (Now < nextAttempt) return;
                nextAttempt = Now + .15;
                if (HasLocalListener() == false)
                {
                    string error = StartLocalHost();
                    if (error != null) FailEntry(error);
                }
                else OpenWire(new RoomCommand { Op = "ping" });
                return;
            }

            string reply = wire.Read();
            if (!string.IsNullOrEmpty(reply))
            {
                RoomMessage packet;
                try { packet = JsonUtility.FromJson<RoomMessage>(reply); }
                catch (ArgumentException) { FailEntry(PortError); return; }
                if (ShareAlongsideOldVersion(packet)) return;
                if (packet == null || packet.Type != "pong" || packet.Protocol != RoomProtocol.Version)
                    { FailEntry("本机服务不兼容，请核对版本和端口"); return; }
                string create = Pack(localCreate);
                CancelLocalHostCheck();
                deadline = Now + 10;
                wire.Send(create);
                return;
            }
            if (!wire.Closed) return;
            wire = null;
            nextAttempt = Now + .2;
            if (HasLocalListener() == true) FailEntry(PortError);
            else if (StartLocalHost() is string issue) FailEntry(issue);
#endif
        }
    }
}
