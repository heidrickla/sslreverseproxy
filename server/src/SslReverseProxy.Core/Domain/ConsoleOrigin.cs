namespace SslReverseProxy.Core.Domain;

/// <summary>
/// The address the console is opened at: https://&lt;name&gt; served by Caddy, or http://localhost[:port] reached
/// from this computer. Browsers offer passkeys at no other kind of address.
/// </summary>
public static class ConsoleOrigin
{
    private const string Localhost = "localhost";

    /// <summary>The origin for a domain name, or null with the reason it cannot be one.</summary>
    public static string? FromDomain(string? domain, out string? problem)
    {
        var name = CertificateNames.Normalize(domain ?? string.Empty);
        // Read back as a URL, since a browser turns "0x7f.1" into an address and "münchen" into its xn-- form.
        var usable = CertificateNames.Problem(name) is null && !CertificateNames.IsWildcard(name) && name.Contains('.')
            && Uri.TryCreate($"https://{name}", UriKind.Absolute, out var uri) && uri.HostNameType == UriHostNameType.Dns
            ? uri
            : null;
        problem = usable is null ? "Enter a full domain name such as proxy.example.com, without https:// or a path." : null;
        return usable is null ? null : $"https://{usable.IdnHost}";
    }

    /// <summary>The origin on this computer, for the port the control plane is published on.</summary>
    public static string Local(int port) => new UriBuilder(Uri.UriSchemeHttp, Localhost, port).Uri.GetLeftPart(UriPartial.Authority);

    private static bool IsLocal(string origin) => new Uri(origin).Host == Localhost;

    /// <summary>The stored address as it stands with this port: a local one follows the port.</summary>
    public static string? WithPort(string? origin, int port) => origin is not null && IsLocal(origin) ? Local(port) : origin;

    /// <summary>The host Caddy serves the console on; null for a local address or none.</summary>
    public static string? ProxiedHost(string? origin) =>
        origin is null || IsLocal(origin) ? null : new Uri(origin).Host;
}
