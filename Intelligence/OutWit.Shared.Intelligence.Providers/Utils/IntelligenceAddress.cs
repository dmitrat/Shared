using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace OutWit.Shared.Intelligence.Providers.Utils
{
    /// <summary>
    /// Whether an address is on this machine or in its own network.
    /// </summary>
    public static class IntelligenceAddress
    {
        #region Constants

        // Names that mean the network they are asked in, and no other.
        private static readonly string[] OWN_SUFFIXES = [".localhost", ".local", ".lan", ".internal", ".home.arpa"];

        #endregion

        #region Functions

        /// <summary>
        /// Whether what is sent to an address leaves this machine and its network. Told from the address alone: a name that
        /// could be anywhere is taken for one that is elsewhere.
        /// </summary>
        /// <param name="url">The address.</param>
        /// <returns>False only for this machine, a private address, or a name of the network's own.</returns>
        public static bool IsHosted(string? url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
                return true;

            if (uri.IsLoopback)
                return false;

            if (IPAddress.TryParse(uri.DnsSafeHost, out var address))
                return !IsOwn(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

            var host = uri.DnsSafeHost.TrimEnd('.');
            return host.Contains('.') && !OWN_SUFFIXES.Any(suffix => host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsOwn(IPAddress address)
        {
            if (IPAddress.IsLoopback(address))
                return true;

            var bytes = address.GetAddressBytes();
            return address.AddressFamily switch
            {
                AddressFamily.InterNetwork => bytes[0] == 10 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31 || bytes[0] == 192 && bytes[1] == 168 || bytes[0] == 169 && bytes[1] == 254,
                AddressFamily.InterNetworkV6 => address.IsIPv6LinkLocal || (bytes[0] & 0xFE) == 0xFC,
                _ => false
            };
        }

        #endregion
    }
}
