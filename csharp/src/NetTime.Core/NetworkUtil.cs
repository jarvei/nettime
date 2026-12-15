using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NetTime.Core;

public static class NetworkUtil
{
    /// <summary>True when the machine has at least one non-loopback unicast address.</summary>
    public static bool HaveLocalAddress()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                foreach (var address in nic.GetIPProperties().UnicastAddresses)
                {
                    var ip = address.Address;
                    if (IPAddress.IsLoopback(ip))
                        continue;
                    if (ip.AddressFamily == AddressFamily.InterNetworkV6 && ip.IsIPv6LinkLocal)
                        continue;
                    return true;
                }
            }
        }
        catch
        {
            // If the network stack cannot be inspected, behave as the original did
            // when a host name could not be resolved: no usable local address.
        }

        return false;
    }

    public static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out var literal))
            return new[] { literal };

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            return addresses
                .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
                .ToArray();
        }
        catch
        {
            return Array.Empty<IPAddress>();
        }
    }
}
