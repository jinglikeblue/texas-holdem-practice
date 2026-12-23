using System;

namespace Holdem
{
    // Plain fields are shared by Unity JsonUtility and the independent .NET room service.
    // Neither the deck nor the server's player objects are part of the wire format.
    public static class RoomProtocol
    {
        public const int Version = 6, MinSeats = 2, MaxSeats = Practice.Maximum, DefaultPort = 18788;
        // Additive capabilities keep protocol 6 usable on either side of an upgrade.
        public const int OriginalReactions = 4, ReactionCount = (int)TableReaction.Coffee;
        public const int ReactionHoldMs = 2800, ReactionFadeMs = 210;

        // Older senders omit the flight time. Keep all clients on the same
        // motion clock and bound the sender's estimate to the designed range.
        public static int ReactionFlightMs(int travelMs) =>
            travelMs == 0 ? 420 : Math.Max(300, Math.Min(530, travelMs));
        public static int ReactionDurationMs(int travelMs, bool still) =>
            ReactionHoldMs + (still ? 0 : ReactionFlightMs(travelMs) + ReactionFadeMs);
        public const int NameLimit = 12, RankingLimit = 100;
        public const int InviteBytes = 16, MaxAddressLength = 320;
        // Coexist only with known versions on this machine. A failed or unknown
        // connection must never direct a user's PIN or invitation to a different host.
        public const int LastLocalPort = DefaultPort + 2;
        public static bool OlderService(RoomMessage reply) => reply != null &&
            (reply.Protocol >= 2 && reply.Protocol < Version) &&
            reply.Type == "error" && reply.Message == "版本不一致，请更新客户端";
        public static bool ForceAllowed(long activeMs) => activeMs > ForceAwayMs;

        // Seat numbers are physical, one-based and clockwise. Empty slots are never compressed.
        public static int DisplaySlot(int physical, int viewer) =>
            (physical - viewer + MaxSeats) % MaxSeats;

        // Maximise the nearest distance, then the next nearest, retaining the smaller seat on a tie.
        public static int AvailableSeat(int occupied, int capacity = MaxSeats)
        {
            // Friend rooms use the nine-position ring. Persistent tables have
            // a configurable seat map matching their directory thumbnail.
            int best = 0;
            long bestScore = -1;
            var distances = new int[capacity];
            for (int i = 0; i < capacity; i++)
            {
                if ((occupied & (1 << i)) != 0) continue;
                int count = 0;
                for (int j = 0; j < capacity; j++)
                {
                    if ((occupied & (1 << j)) == 0) continue;
                    int d = Math.Abs(i - j);
                    distances[count++] = Math.Min(d, capacity - d);
                }
                Array.Sort(distances, 0, count);
                long score = 0;
                for (int j = 0; j < count; j++) score = score * (capacity + 1) + distances[j];
                if (score > bestScore) { bestScore = score; best = i + 1; }
            }
            return best;
        }
        public static string LocalAddress => "127.0.0.1:" + DefaultPort;
        // Only an explicit local, plain-WS creation may bring up the bundled LAN listener.
        // Never resolve a user-supplied hostname to decide whether to host on this machine.
        public static bool IsLocalHost(string endpoint) =>
            endpoint == "ws://" + LocalAddress + "/ws" || endpoint == "ws://localhost:" + DefaultPort + "/ws";

        // A launch link always opens the public home page. Never present an invitation,
        // PIN, session secret or non-web scheme as a generic game link.
        public static bool IsWebHome(string url) =>
            !string.IsNullOrEmpty(url) && url.Length <= 221 &&
            Uri.TryCreate(url, UriKind.Absolute, out var site) &&
            (site.Scheme == "http" || site.Scheme == "https") &&
            site.Host.Length > 0 && site.UserInfo.Length == 0 && site.Port > 0 &&
            site.PathAndQuery == "/" && site.Fragment.Length == 0;

        // Keep the deployment directory (including an IIS subfolder), never the
        // invitation fragment, query parameters or a user/password component.
        public static string PublicPageUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var page) || page.UserInfo.Length != 0 ||
                (page.Scheme != "http" && page.Scheme != "https") || string.IsNullOrEmpty(page.Host)) return null;
            string path = page.GetLeftPart(UriPartial.Path);
            return path.EndsWith("/index.html", StringComparison.OrdinalIgnoreCase)
                ? path.Substring(0, path.Length - "index.html".Length) : path;
        }

        public const int ReconnectMs = 30000, HoldMs = 5000, RequestMs = 120000, ForceAwayMs = 60000;

        public static string Duration(long ms)
        {
            long s = Math.Max(0L, ms / 1000L);
            return (s / 3600).ToString("D2") + ":" + (s / 60 % 60).ToString("D2") + ":" + (s % 60).ToString("D2");
        }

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

        // Keep ASCII digits (including leading zeroes) and underscores as text.
        // Clients, room admission, replays and rankings share this exact budget.
        public static int NameUnits(string s)
        {
            int total = 0;
            if (s == null) return 0;
            foreach (char c in s)
            {
                if (c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_') total++;
                else if (c >= '\u4e00' && c <= '\u9fef') total += 2;
                else return -1;
            }
            return total;
        }

        public static string NameError(string name)
        {
            int used = NameUnits(name);
            if (used == 0) return "请输入昵称";
            if (used < 0) return "昵称只能含汉字、英文字母、数字和下划线 _";
            return used > NameLimit ? "超出 " + (used - NameLimit) + " 格，请缩短昵称" : null;
        }

        public static bool ValidName(string s) => NameError(s) == null;

        public static bool Digits(string s, int min, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length < min || s.Length > max) return false;
            foreach (char c in s) if (c < '0' || c > '9') return false;
            return true;
        }

        public static bool ValidInviteKey(string key)
        {
            if (key == null || key.Length != InviteBytes * 2) return false;
            foreach (char c in key)
                if (!(c >= '0' && c <= '9' || c >= 'A' && c <= 'F' || c >= 'a' && c <= 'f')) return false;
            return true;
        }

        // A legacy room-number link opens the PIN form. A second segment is a
        // room-scoped invitation, distinct from both the PIN and any private seat token.
        public static bool ParseInvitation(string fragment, out string code, out string key)
        {
            code = key = "";
            const string prefix = "#/room/";
            if (string.IsNullOrEmpty(fragment) || fragment.Length > MaxAddressLength ||
                !fragment.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var parts = fragment.Substring(prefix.Length).Split('/');
            if (parts.Length > 2 || !Digits(parts[0], 6, 6) || (parts.Length == 2 && !ValidInviteKey(parts[1])))
                return false;
            code = parts[0];
            if (parts.Length == 2) key = parts[1];
            return true;
        }

        // A permanent desk link identifies a public table only. Reaching it
        // never spends a buy-in or turns a visitor into a seated player.
        public const string DeskFragment = "#/table/";
        public static bool ParseDeskLink(string fragment, out string code)
        {
            code = "";
            if (fragment == null || !fragment.StartsWith(DeskFragment, StringComparison.Ordinal)) return false;
            string id = fragment.Substring(DeskFragment.Length);
            if (!Digits(id, 6, 6)) return false;
            code = id;
            return true;
        }

        public static bool ParseAddress(string input, out string endpoint, out string code) =>
            ParseAddress(input, out endpoint, out code, out _);

        // A bare IP address points at the room server's default port.
        public static bool ParseAddress(string input, out string endpoint, out string code, out string key)
        {
            endpoint = code = key = "";
            string raw = (input ?? "").Trim();
            if (raw.Length == 0 || raw.Length > MaxAddressLength) return false;
            bool bare = !raw.Contains("://");
            if (!Uri.TryCreate(bare ? "http://" + raw : raw, UriKind.Absolute, out Uri address) ||
                string.IsNullOrEmpty(address.Host) || address.UserInfo.Length != 0 || address.Query.Length != 0 ||
                (address.AbsolutePath != "/" && address.AbsolutePath != "/ws")) return false;
            if (address.Scheme != "http" && address.Scheme != "https" && address.Scheme != "ws" && address.Scheme != "wss")
                return false;
            if (address.Fragment.Length != 0 && !ParseInvitation(address.Fragment, out code, out key)) return false;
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

        public static int PaidMs(TableView state)
        {
            int count = 0;
            foreach (var p in state.Seats) if (p.Refund > 0) count++;
            if (state.Pots != null)
                foreach (var pot in state.Pots)
                    foreach (int share in pot.Shares) if (share > 0) count++;
            // Reserve enough time for the longest final route at every viewing angle.
            float seconds = Reveal(state.NeedsShowdownFlip) + (count - 1) * Delay(count) + Flight + Stagger * 5 + Clear;
            return (int)Math.Ceiling(seconds * 1000) - (int)Math.Round(Clear * 1000);
        }

        // Score time ends when chips arrive, before the five second hold and cleanup.
        public static int TotalMs(TableView state) => PaidMs(state) + RoomProtocol.HoldMs + (int)Math.Round(Clear * 1000);
    }

    // Wire IDs 1-4 are fixed. No free-form text, images or card data.
    public enum TableReaction { None, Hurry, Clap, Approve, Tease, MiddleFinger, Disapprove, Flower, Coffee }

    [Serializable]
    public sealed class JoinRequest
    {
        public string Id, Nick;
    }

    [Serializable]
    public sealed class RoomCommand
    {
        public int Protocol;
        public string Op, Code, Nick, Pin, Token, Id, InviteKey;
        public int Capacity, Hand, Revision, Action, Target;
        // One-based public card position. The server rejects the default zero.
        public int BoardSlot;
        // Voluntary exposure selects original hole positions only, never client-supplied cards.
        public int ShowMask;
        // TargetVisit never refers to a reusable seat number. TurnId belongs to one decision.
        public int TargetVisit, TurnId, RosterVersion;
        public TableReaction Reaction;
        public int ReactionTravelMs;
        public bool ReactionStill;
        public bool Away;
        // A delayed return must not clear a later absence during the same hand.
        public int AwaySequence;
        // Only the desktop web-share socket can pause automatic relaunch on a tray stop.
        public bool CanPauseWeb;
        // An authenticated guest credential is separate from a seat resume token.
        public string Guest;
        public int BuyIn, SmallBlind, TableRevision;
    }

    [Serializable]
    public sealed class RoomMember
    {
        public int Id, Visit, Stack, Owner;
        public string Nick;
        public bool Connected, Waiting, Seated, Out, Left, Away, KickPending, Spectating;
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
        public string Type, Message, Code, Token, Invite, Qr, HandKey, WebVersion;
        // Only a successful welcome contains the PIN. Only the host receives join requests.
        public string Pin, RequestId, Applicant;
        public int PendingCount;
        public JoinRequest[] Applications;
        public int SupportedReactions;
        public long ReactionId;
        // A live event carries its full duration. A state, error or status
        // response contains only this recipient's remaining cooldown.
        public bool HasReactionCooldown;
        public int ReactionTravelMs, ReactionCooldownMs;
        public int You, Host, Capacity, Hand, Revision, AgeMs, TurnMs;
        public int YouVisit, TurnId, RosterVersion, ActingVisit, TurnDelayMs;
        public TableReaction Reaction;
        public int SenderVisit, TargetVisit;
        // -1 while a decision is active, 0 while stopped, positive through the last payout flight.
        public long GameMs;
        public int RunForMs;
        public bool Playing, Private, HasHand, Watching, BetweenHands, AllAway, CanStart;
        // Only the recipient's own admission status is exposed. A reserved spectator
        // has no private hand until the service actually includes them in a deal.
        public bool Applying, Reserved, CanApply, CanScore;
        // Only this viewer's own absence clock and conversion to spectator.
        public int AwaySequence, AwayRemainingMs;
        public bool AwayExpired;
        public PotLayer[] Pools;
        public CardPreview Preview;
        public bool SupportsShow;
        public ShownCard[] Shown;
        public RoomMember[] Observers;
        public int[] Visits;
        public RoomMember[] Members;
        public RoomListing[] Rooms;
        public QuickTable[] Tables;
        public QuickTable Table, NextTable;
        // JsonUtility can materialise an empty object for an omitted nested
        // field. A friend-room snapshot has no matching, configured table.
        public bool IsQuick => Table != null && Table.Code == Code && RoomProtocol.Digits(Code,6,6) &&
            Table.Capacity >= RoomProtocol.MinSeats && Table.Capacity <= RoomProtocol.MaxSeats &&
            Table.ValidRange && QuickTable.ValidTitle(Table.Name);
        public string Guest, Announcement, EntryBlock;
        public int MyBuyIn;
        public ProfitEntry[] Leaders;
        // Old protocol-6 servers ranked friend rooms. Only trust an explicit quick-table result.
        public bool QuickRanks;
        // Optional read-only scope and counters. No private database path, member list or management rights.
        public string BoardScope;
        public long BoardEpoch, BoardVersion;
        public string[] Names;
        public int[] Slots;
        public TableView Frame;
        public TableView[] Earlier;
        // Returned only to a room member who has requested a score snapshot.
        public RoomBuyIn[] BuyIns;
        public bool MoreScores;
    }

    // The public list exposes neither the source hands nor other room data.
    [Serializable]
    public sealed class ProfitEntry
    {
        public string Nick;
        public long Profit;
    }

    // Public only during the current payout hold. No second card, rank or private history.
    [Serializable]
    public sealed class ShownCard
    {
        public int Visit, Slot, Card;
    }

    // Only the private response to an individual click can carry this object.
    [Serializable]
    public sealed class CardPreview
    {
        public int Slot, Card;
    }
}
