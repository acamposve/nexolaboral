using System.Net;

using Microsoft.AspNetCore.HttpOverrides;

using IPNetwork = System.Net.IPNetwork;

namespace Bplaboral.Web.Configuration;

/// <summary>
/// Trusted reverse-proxy configuration for deployed hosts. Loopback remains trusted for the
/// existing local TLS probe; additional addresses and CIDR ranges are supplied explicitly so a
/// client cannot spoof X-Forwarded-Proto through the shared platform edge.
/// </summary>
public static class ForwardedHeadersConfiguration
{
    public const string KnownProxiesKey = "Web:KnownProxies";
    public const string KnownNetworksKey = "Web:KnownNetworks";
    public const string InvalidCode = "CONFIG_FORWARDED_HEADERS_INVALID";

    public static void Configure(
        ForwardedHeadersOptions options,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);

        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(IPAddress.Loopback);
        options.KnownProxies.Add(IPAddress.IPv6Loopback);

        foreach (string value in Split(configuration[KnownProxiesKey]))
        {
            if (!IPAddress.TryParse(value, out IPAddress? address))
            {
                throw new InvalidOperationException(InvalidCode);
            }

            if (!options.KnownProxies.Contains(address))
            {
                options.KnownProxies.Add(address);
            }
        }

        foreach (string value in Split(configuration[KnownNetworksKey]))
        {
            if (!IPNetwork.TryParse(value, out IPNetwork network))
            {
                throw new InvalidOperationException(InvalidCode);
            }

            options.KnownIPNetworks.Add(network);
        }
    }

    private static IEnumerable<string> Split(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(
                [',', ';', ' '],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}