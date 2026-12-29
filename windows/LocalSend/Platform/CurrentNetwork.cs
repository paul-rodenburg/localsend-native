using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace LocalSend;

/// <summary>Recognizes a network by its router, like the app for macOS, so that rules also apply after restoring a backup of it.</summary>
internal static partial class CurrentNetwork
{
    public static NetworkName? Identify(Strings t)
    {
        // The interface that is used for the internet comes first. This only looks at the routes and sends nothing.
        _ = GetBestInterface(0x08080808, out var best);
        var router = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            .Select(n => n.GetIPProperties())
            .SelectMany(p => p.GatewayAddresses.Select(g => (g.Address, Index: Index(p))))
            .Where(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any))
            .OrderBy(g => g.Index != best).Select(g => g.Address).FirstOrDefault();
        // Many networks use the same addresses, but every router has its own hardware address.
        return router == null ? null : new(HardwareAddress(router) ?? router.ToString(), t.Format("Network of {0}", router));
    }

    private static int Index(IPInterfaceProperties properties)
    {
        try { return properties.GetIPv4Properties()?.Index ?? -1; }
        catch (NetworkInformationException) { return -1; }
    }

    private static string? HardwareAddress(IPAddress address)
    {
        var hardware = new byte[8];
        var length = (uint)hardware.Length;
        return SendARP(BitConverter.ToUInt32(address.GetAddressBytes()), 0, hardware, ref length) == 0 && length > 0
            ? string.Join(':', hardware.Take((int)length).Select(b => b.ToString("x2"))) : null;
    }

    [LibraryImport("iphlpapi")]
    private static partial int GetBestInterface(uint destination, out int index);

    [LibraryImport("iphlpapi")]
    private static partial int SendARP(uint destination, uint source, [Out] byte[] hardware, ref uint length);
}
