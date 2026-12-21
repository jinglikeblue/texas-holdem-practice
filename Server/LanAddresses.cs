using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Holdem.Server;

internal static class LanAddresses
{
    internal readonly record struct Candidate(IPAddress Address, NetworkInterfaceType Type, bool Gateway);

    public static string[] Current()
    {
        try
        {
            return Select(
                from adapter in NetworkInterface.GetAllNetworkInterfaces()
                where adapter.OperationalStatus == OperationalStatus.Up
                let properties = adapter.GetIPProperties()
                let gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork)
                from ip in properties.UnicastAddresses
                select new Candidate(ip.Address, adapter.NetworkInterfaceType, gateway));
        }
        catch (NetworkInformationException) { return []; } // The interface may disappear during a Wi-Fi switch.
    }

    // A proxy tunnel can have its own IPv4 gateway and be enumerated before the physical LAN.
    internal static string[] Select(IEnumerable<Candidate> candidates) => candidates
        .Where(c => c.Address.AddressFamily == AddressFamily.InterNetwork)
        .Where(c => c.Address.GetAddressBytes() is not
            ([0 or 127 or >= 224, ..] or [169, 254, ..] or [198, 18 or 19, ..]))
        .Where(c => c.Type is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211
            or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetFx or NetworkInterfaceType.FastEthernetT)
        .OrderByDescending(c => c.Gateway)
        .ThenByDescending(c => c.Address.GetAddressBytes() is
            [10, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..])
        .Select(c => c.Address.ToString())
        .Distinct()
        .ToArray();
}
