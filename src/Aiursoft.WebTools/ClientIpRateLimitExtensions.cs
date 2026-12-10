using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Http;

namespace Aiursoft.WebTools;

/// <summary>
/// Normalizes validated client IP addresses into stable rate-limit partition keys.
/// IPv4 addresses (including IPv4-mapped IPv6) use the exact IPv4 address;
/// non-loopback IPv6 addresses are grouped by prefix (default /64) so rotating
/// interface identifiers within a single allocation cannot bypass per-client limits.
/// </summary>
public static class ClientIpRateLimitExtensions
{
    public const int DefaultIpv6PrefixLength = 64;

    public static string GetClientRateLimitKey(
        this HttpContext context,
        int ipv6PrefixLength = DefaultIpv6PrefixLength)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Use only the address already validated by ForwardedHeadersMiddleware, never raw request headers.
        return NormalizeIpForRateLimit(context.Connection.RemoteIpAddress, ipv6PrefixLength);
    }

    public static string NormalizeIpForRateLimit(
        IPAddress? address,
        int ipv6PrefixLength = DefaultIpv6PrefixLength)
    {
        if (ipv6PrefixLength is < 1 or > 128)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ipv6PrefixLength),
                ipv6PrefixLength,
                "IPv6 prefix length must be between 1 and 128.");
        }

        if (address is null)
        {
            return "unknown";
        }

        if (address.IsIPv4MappedToIPv6)
        {
            return address.MapToIPv4().ToString();
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }

        if (IPAddress.IsLoopback(address))
        {
            return IPAddress.IPv6Loopback.ToString();
        }

        Span<byte> bytes = stackalloc byte[16];
        if (!address.TryWriteBytes(bytes, out var written) || written != 16)
        {
            return address.ToString();
        }

        if (ipv6PrefixLength == 128)
        {
            return new IPAddress(bytes).ToString();
        }

        var fullBytes = ipv6PrefixLength / 8;
        var remainingBits = ipv6PrefixLength % 8;
        if (remainingBits > 0)
        {
            var mask = (byte)(0xFF << (8 - remainingBits));
            bytes[fullBytes] = (byte)(bytes[fullBytes] & mask);
            fullBytes++;
        }

        for (var i = fullBytes; i < bytes.Length; i++)
        {
            bytes[i] = 0;
        }

        return $"{new IPAddress(bytes)}/{ipv6PrefixLength}";
    }
}
