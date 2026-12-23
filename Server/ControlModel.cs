using System.Text.Json;
using Holdem;

// This is the narrow contract shared by the game and the independent manager.
// No Room, Player, command secrets, private cards or invitation data cross it.
namespace Holdem.Management;

public sealed record RoomPolicy
{
    public bool Create { get; init; } = true;
    public bool Join { get; init; } = true;
    public bool Quick { get; init; } = true;
    public bool Notice { get; init; }
    public string Message { get; init; } = "";
    public int Max { get; init; } = 128;
    public int Revision { get; init; } = 1;
    public bool Valid => Message != null && Message.Length <= 100 && (!Notice || !string.IsNullOrWhiteSpace(Message)) &&
        Message.All(c => c == '\n' || !char.IsControl(c)) && Max is >= 1 and <= 128;
}

public sealed record BootSettings(int Port, bool Lan, string Url, string Origin)
{
    public static bool Site(string value)
    {
        if (value == "") return true;
        return value != null && value.Length <= 200 && !value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)) &&
            !value.Contains('\\') && Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
            (uri.Scheme == "https" || uri.Scheme == "http") && uri.Port > 0 && uri.Host.Length > 0 &&
            uri.UserInfo.Length == 0 && uri.PathAndQuery == "/" && uri.Fragment == "" &&
            (value == uri.GetLeftPart(UriPartial.Authority) || value == uri.GetLeftPart(UriPartial.Authority) + "/");
    }
    public bool Valid => Port is >= 1 and <= 65535 && Site(Url) && Site(Origin);
}

// Both processes read this restricted, operator-provisioned file. It never
// resides under the web root or enters either public DTO or the access log.
public sealed record ControlLink(string Key, int Port, string NetworkFile)
{
    public static ControlLink Read(string file)
    {
        var value = Wire.Read<ControlLink>(file);
        if (value.Key?.Length != 64 || !value.Key.All(Uri.IsHexDigit) ||
            value.Port is < 1024 or > 65535 || !Path.IsPathFullyQualified(value.NetworkFile))
            throw new InvalidDataException("管理通道配置无效");
        return value;
    }
}

public sealed record GameRequest
{
    public string Op { get; init; }
    public string Instance { get; init; }
    public string Id { get; init; }
    public string Plan { get; init; }
    public string Confirmation { get; init; }
    public long Version { get; init; }
    public int Offset { get; init; }
    public string Code { get; init; }
    public LocalRequest Table { get; init; }
    public RoomPolicy Policy { get; init; }
}

public sealed record DeskInfo(string Name, int Capacity, int Sb, int BuyMin, int BuyMax, bool MinManual, bool MaxManual,
    bool AutoAway, int AwaySeconds)
{
    public static DeskInfo From(QuickTable t) => t == null ? null :
        new(t.Name,t.Capacity,t.SmallBlind,t.Minimum,t.Maximum,t.MinManual,t.MaxManual,t.AutoAway,t.AwaySeconds);
}
public sealed record EndInfo(int Count, long Refund, long Payout);
public sealed record Desk
{
    public string Id { get; init; }
    public bool Quick { get; init; }
    public string Host { get; init; }
    public string Name { get; init; }
    public int Sb { get; init; }
    public int BuyMin { get; init; }
    public int BuyMax { get; init; }
    public bool MinManual { get; init; }
    public bool MaxManual { get; init; }
    public bool AutoAway { get; init; }
    public int AwaySeconds { get; init; }
    public int Seats { get; init; }
    public int Capacity { get; init; }
    public int Online { get; init; }
    public int Watch { get; init; }
    public int Offline { get; init; }
    public int Queued { get; init; }
    public int Hand { get; init; }
    public int Minutes { get; init; }
    public int Owners { get; init; }
    public bool Playing { get; init; }
    public bool Closed { get; init; }
    public long ClosedAt { get; init; }
    public int Revision { get; init; }
    public long Stamp { get; init; }
    public int[] Positions { get; init; }
    public DeskInfo Next { get; init; }
    public EndInfo Closure { get; init; }
}

public sealed record Activity(long At,string Kind,string Message);
public sealed record GameInfo
{
    public string Instance { get; init; }
    public string Version { get; init; }
    public int Protocol { get; init; }
    public long Generation { get; init; }
    public string Scope { get; init; }
    public BootSettings Boot { get; init; }
    public string Data { get; init; }
    public string Web { get; init; }
    public RoomPolicy Policy { get; init; }
    public int Players { get; init; }
    public int WebSockets { get; init; }
    public long CpuMs { get; init; }
    public int Processors { get; init; }
    public long Rss { get; init; }
    public long Started { get; init; }
    public int Pending { get; init; }
    public bool Fault { get; init; }
    public bool TableFault { get; init; }
    public bool Occupied { get; init; }
    public string Waiting { get; init; }
    public Activity[] Events { get; init; }
}
public sealed record GameResponse
{
    public string Error { get; init; }
    public int Status { get; init; } = 200;
    public string Message { get; init; }
    public GameInfo Game { get; init; }
    public long Version { get; init; }
    public int NextOffset { get; init; }
    public Desk[] Rooms { get; init; }
    public Desk Desk { get; init; }
    public RoomBuyIn[] Entries { get; init; }
    public RoomMember[] Participants { get; init; }
    public static GameResponse Fail(string message,int status=409) => new() { Error=message,Status=status };
}

public static class Wire
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        IncludeFields = true, IgnoreReadOnlyProperties = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.Strict,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        MaxDepth = 16
    };
    public static T Read<T>(string path) where T : class =>
        JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Json) ?? throw new InvalidDataException("配置缺失");

    // Write a sibling and flush it before publishing. Keep the old document
    // on failure, and retain a previous copy when updating boot parameters.
    public static void Save<T>(string file,T value,bool backup=false,bool shared=false)
    {
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode=FileMode.CreateNew, Access=FileAccess.Write, Share=FileShare.None };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite |
                    (shared ? UnixFileMode.GroupRead : UnixFileMode.None);
            using (var output = new FileStream(temp,options))
            {
                JsonSerializer.Serialize(output,value,Json);
                output.Flush(true);
            }
            if (backup && File.Exists(file)) File.Replace(temp,file,file+".previous");
            else File.Move(temp,file,true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
