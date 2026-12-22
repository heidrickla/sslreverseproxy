using System.Text.Json;

namespace SslReverseProxy.Api.Contracts;

public interface ISetupRequest
{
    string? Code { get; }
}

public sealed record SetupRequest(string? Code) : ISetupRequest;
/// <param name="Domain">Empty keeps the console on this computer.</param>
public sealed record SetupAddressRequest(string? Code, string? Domain, string? Email) : ISetupRequest;
public sealed record SetupPasskeyRequest(string? Code, string? Name) : ISetupRequest;
public sealed record SetupAdministratorRequest(string? Code, string? Handle, JsonElement Response) : ISetupRequest;

public sealed record SetupNeededDto(bool Needed);
/// <param name="Origin">The console's address; null until it is chosen.</param>
/// <param name="Fixed">The configuration sets it, so the page does not offer to change it.</param>
/// <param name="CertificateError">Caddy's last failure to get the certificate, redacted.</param>
public sealed record SetupStateDto(string? Origin, bool Fixed, bool CertificateReady, string? CertificateError);
public sealed record SetupDoneDto(PasskeySignInDto SignIn, string RecoveryKey);
