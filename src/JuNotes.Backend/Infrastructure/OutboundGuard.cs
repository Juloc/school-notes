using System.Net;
using System.Net.Sockets;

namespace JuNotes.Backend.Infrastructure
{
    // The one guarded outbound connection of this app (the school feeds, WebUntis, the AI hub): no redirect, no proxy from the environment, and the address checked on
    // what the name resolved to at connect time (so a name that points inward, or changes after a check, still does not get through).
    // STOPGAP (C-14): this belongs in the base (docs/DECISIONS.md 36); the base's own guarded part is internal to Base.Web.
    public static class OutboundGuard
    {
        // `allowInternal`: the hub may sit in the own network, so loopback and private ranges stay open for it; link-local (cloud metadata), unspecified and multicast never.
        public static SocketsHttpHandler CreateHandler(bool allowInternal) => new()
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            ConnectCallback = (context, ct) => ConnectAsync(context, allowInternal, ct),
        };

        public static bool Allowed(IPAddress address, bool allowInternal = false)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6Multicast || address.IsIPv6LinkLocal)
            {
                return false;
            }

            if (address.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = address.GetAddressBytes();
                if ((b[0] == 169 && b[1] == 254) || b[0] >= 224 || b[0] == 0)
                {
                    return false;
                }

                if (!allowInternal && (b[0] == 127 || b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 100 && b[1] is >= 64 and <= 127)))
                {
                    return false;
                }
            }
            else if (!allowInternal && (IPAddress.IsLoopback(address) || address.IsIPv6SiteLocal || (address.GetAddressBytes()[0] & 0xFE) == 0xFC))
            {
                return false;
            }

            return true;
        }

        private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, bool allowInternal, CancellationToken ct)
        {
            var addresses = (await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct)).Where(address => Allowed(address, allowInternal)).ToArray();
            if (addresses.Length == 0)
            {
                throw new HttpRequestException("The address is not allowed.");
            }

            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
    }
}
