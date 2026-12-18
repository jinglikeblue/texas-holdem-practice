using System;

namespace Holdem
{
    // Plain fields are shared by Unity JsonUtility and the independent .NET room service.
    // Neither the deck nor the server's player objects are part of the wire format.
    public static class RoomProtocol
    {
        public const int Version = 2, MinSeats = 2, MaxSeats = Practice.Maximum, DefaultPort = 18788;
        public static string LocalAddress => "127.0.0.1:" + DefaultPort;
        public const int ReconnectMs = 30000, HoldMs = 5000, RequestMs = 120000;

        public static string PickName(Random random) => TableView.NamePool[random.Next(TableView.NamePool.Length)];
        public static bool ValidPin(string pin) => Digits(pin, 4, 4);

        // Static subfolders on a local HTTP site (such as IIS) share the host
        // with the Windows room server. Bundled root pages and HTTPS use their own origin.
        public static string WebServerAddress(Uri page)
        {
            if (page.Scheme == "http" && page.IsDefaultPort && page.AbsolutePath.LastIndexOf('/') > 0)
                return new UriBuilder("http", page.Host, DefaultPort).Uri.GetLeftPart(UriPartial.Authority);
            return page.GetLeftPart(UriPartial.Authority);
        }

        public static bool ValidName(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 5) return false;
            foreach (char c in s)
                if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '\u4e00' && c <= '\u9fef')) return false;
            return true;
        }

        public static bool Digits(string s, int min, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length < min || s.Length > max) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            return true;
        }

        // A bare IP address points at the room server's default port. Links may carry a
        // room number in the fragment, but never a password or a reconnect credential.
        public static bool ParseAddress(string input, out string endpoint, out string code)
        {
            endpoint = code = "";
            string raw = (input ?? "").Trim();
            if (raw.Length == 0 || raw.Length > 256) return false;
            bool bare = !raw.Contains("://");
            if (!Uri.TryCreate(bare ? "http://" + raw : raw, UriKind.Absolute, out Uri address) ||
                string.IsNullOrEmpty(address.Host) || address.UserInfo.Length != 0 || address.Query.Length != 0 ||
                (address.AbsolutePath != "/" && address.AbsolutePath != "/ws")) return false;
            if (address.Scheme != "http" && address.Scheme != "https" && address.Scheme != "ws" && address.Scheme != "wss")
                return false;
            if (address.Fragment.StartsWith("#/room/", StringComparison.Ordinal))
            {
                code = address.Fragment.Substring(7);
                if (!Digits(code, 6, 6)) return false;
            }
            else if (address.Fragment.Length != 0) return false;
            // Keep an explicit :80 even if it is followed by a room fragment or /ws.
            string authority = raw.Split('/', '#')[0];
            int port = bare && address.IsDefaultPort && !authority.EndsWith(":80", StringComparison.Ordinal)
                ? DefaultPort : address.Port;
            bool tls = address.Scheme == "https" || address.Scheme == "wss" || bare && port == 443;
            if (port < 1 || port > 65535) return false;
            endpoint = (tls ? "wss://" : "ws://") + address.Host + ":" + port + "/ws";
            return true;
        }
    }

    // Shared by the server and the client's chip flights. A side pot never adds a second hold.
    public static class PayoutTiming
    {
        public const float Flight = .43f, Stagger = .026f, Clear = .32f;
        public static float Reveal(bool showdown) => showdown ? .47f : .11f;
        public static float Delay(int count) => Math.Min(.19f, .47f / Math.Max(1, count - 1));
        public static int Tokens(int amount) => amount < 25 ? 3 : amount < 150 ? 4 : 6;

        public static int TotalMs(TableView state)
        {
            int count = 0;
            foreach (var p in state.Seats) count += (p.Refund > 0 ? 1 : 0) + (p.Award > 0 ? 1 : 0);
            // Reserve enough time for the longest final route at every viewing angle.
            float seconds = Reveal(state.NeedsShowdownFlip) + (count - 1) * Delay(count) + Flight + Stagger * 5 + Clear;
            return RoomProtocol.HoldMs + (int)Math.Ceiling(seconds * 1000);
        }
    }

    [Serializable]
    public sealed class RoomCommand
    {
        public int Protocol;
        public string Op, Code, Nick, Pin, Token, Id;
        public int Capacity, Hand, Revision, Action, Target;
        public bool Ready, AutoNick;
    }

    [Serializable]
    public sealed class RoomMember
    {
        public int Id, Stack;
        public string Nick;
        public bool Connected, Ready, Seated, Out, Left;
    }

    [Serializable]
    public sealed class RoomListing
    {
        public string Code, HostName;
        public int Count, Capacity;
        public bool Playing;
    }

    [Serializable]
    public sealed class RoomMessage
    {
        public int Protocol = RoomProtocol.Version;
        public string Type, Message, Code, Token, Invite, Qr, HandKey;
        // Only a successful welcome contains the PIN. Only the host receives join requests.
        public string Pin, RequestId, Applicant;
        public int PendingCount;
        public int You, Host, Capacity, Hand, Revision, AgeMs, TurnMs;
        public bool Playing, Private, HasHand;
        public RoomMember[] Members;
        public RoomListing[] Rooms;
        public string[] Names;
        public int[] Slots;
        public TableView Frame;
        public TableView[] Earlier;
    }
}
