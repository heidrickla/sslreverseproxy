using System.Net.Mail;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.EntityFrameworkCore;
using SslReverseProxy.Api.Auth;
using SslReverseProxy.Api.Contracts;
using SslReverseProxy.Core.Abstractions;
using SslReverseProxy.Core.Domain;
using SslReverseProxy.Infrastructure.Persistence;
using SslReverseProxy.Infrastructure.Proxy;
using SslReverseProxy.Infrastructure.Security;

namespace SslReverseProxy.Api.Endpoints;

/// <summary>
/// First run: the holder of a setup code gives the console its address, then creates the administrator with a
/// passkey. Every POST passes <see cref="GuardAsync"/>, so none does anything once a user exists or without the code.
/// </summary>
public static class SetupEndpoints
{
    public const string Limit = "setup";

    /// <summary>Setup requests one client IP may make in a minute; the page polls every few seconds.</summary>
    public const int RequestsPerMinute = 30;

    private const string RecoveryKeyName = "Recovery key";

    public static IEndpointRouteBuilder MapSetupEndpoints(this IEndpointRouteBuilder app)
    {
        // Tells the page which view to open.
        app.MapGet("/api/setup", async (AppDbContext db, CancellationToken ct) =>
            Results.Ok(new SetupNeededDto(!await db.Users.AnyAsync(ct)))).AllowAnonymous().WithTags("Setup");

        var setup = app.MapGroup("/api/setup").WithTags("Setup")
            .AllowAnonymous().RequireRateLimiting(Limit).AddEndpointFilter(GuardAsync);

        setup.MapPost("/state", async (
            SetupRequest req, AppDbContext db, ConsoleSettings console, PasskeyHost passkeys, ICertificateProbe probe,
            CaddyCertificateLog log, TimeProvider clock, CancellationToken ct) =>
            Results.Ok(await StateAsync(db, console, passkeys, probe, log, clock, ct)));

        // A domain has Caddy serve the console there; without one it is for this computer only.
        setup.MapPost("/address", async (
            SetupAddressRequest req, AppDbContext db, ProxyChanges changes, ConsoleSettings console, PasskeyHost passkeys,
            ICertificateProbe probe, CaddyCertificateLog log, TimeProvider clock, CancellationToken ct) =>
        {
            if (AddressIsFixed(console, passkeys))
                return Results.Conflict(new { message = "The address is set in this installation's configuration." });
            var errors = new Dictionary<string, string[]>();
            string? problem = null;
            var origin = string.IsNullOrWhiteSpace(req.Domain) ? console.LocalOrigin : ConsoleOrigin.FromDomain(req.Domain, out problem);
            if (problem is not null) errors["domain"] = [problem];
            var email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim();
            if (email is not null && !IsEmail(email)) errors["email"] = ["Enter one plain email address, or leave it empty."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            using var change = await changes.EnterAsync(ct);
            var instance = await db.Instance.SingleAsync(ct);
            var before = (instance.ConsoleOrigin, instance.AcmeEmail);
            (instance.ConsoleOrigin, instance.AcmeEmail) = (origin, email);
            await db.SaveChangesAsync(ct);

            var plan = await db.LoadProxyPlanAsync(ct);
            var running = (await change.StatusAsync(ct)).State == ProxyState.Running;
            if (plan.ConsoleHost is not null || running)
            {
                var status = await change.StartAsync(plan, ct);
                if (status.State != ProxyState.Running)
                {
                    (instance.ConsoleOrigin, instance.AcmeEmail) = before;
                    await db.SaveChangesAsync(ct);
                    return Results.Problem(title: "The proxy could not serve this address", detail: status.Message,
                        statusCode: StatusCodes.Status503ServiceUnavailable);
                }
            }
            passkeys.Use(origin);
            return Results.Ok(await StateAsync(db, console, passkeys, probe, log, clock, ct));
        });

        setup.MapPost("/passkey", (SetupPasskeyRequest req, IFido2 fido2, PasskeyHost passkeys, PasskeyChallenges challenges) =>
        {
            if (!passkeys.Value.Enabled) return AddressFirst();
            var name = req.Name?.Trim() ?? string.Empty;
            if (name.Length is 0 or > 100 || name.Any(char.IsControl))
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["Enter your name, at most 100 characters."] });
            var json = PasskeyEndpoints.RegistrationOptions(fido2,
                new Fido2User { Id = Guid.NewGuid().ToByteArray(), Name = name, DisplayName = name }, []);
            return PasskeyEndpoints.Ceremony(challenges.Add(PasskeyChallenges.Kind.Setup, null, json), json);
        });

        // Creates the administrator with the passkey, spends the code and signs in.
        setup.MapPost("/administrator", async (
            SetupAdministratorRequest req, AppDbContext db, IFido2 fido2, PasskeyHost passkeys, PasskeyChallenges challenges,
            SetupCode codes, IApiKeyService keys, IAuditLog audit, TimeProvider clock, HttpContext ctx) =>
        {
            var ct = ctx.RequestAborted;
            if (!passkeys.Value.Enabled) return AddressFirst();
            if (challenges.Take(req.Handle, PasskeyChallenges.Kind.Setup, null) is not { } json
                || !PasskeyEndpoints.TryRead<AuthenticatorAttestationRawResponse>(JsonSerializer.SerializeToElement(
                    new { handle = req.Handle, response = req.Response }), out _, out var response))
                return Results.BadRequest(new { message = "The passkey request expired; try again." });

            var options = CredentialCreateOptions.FromJson(json);
            RegisteredPublicKeyCredential registered;
            try
            {
                registered = await fido2.MakeNewCredentialAsync(new MakeNewCredentialParams
                {
                    AttestationResponse = response,
                    OriginalOptions = options,
                    IsCredentialIdUniqueToUserCallback = (_, _) => Task.FromResult(true), // there is no other
                }, ct);
            }
            catch (Fido2VerificationException)
            {
                await AuditAsync(audit, ctx, null, false, "passkey verification failed");
                return Results.BadRequest(new { message = "The passkey could not be verified." });
            }

            var now = clock.GetUtcNow();
            var admin = new User
            {
                Id = new Guid(options.User.Id),
                Name = options.User.Name,
                Email = "admin@localhost",
                Role = Role.Admin,
                CreatedAt = now,
                LastSeenAt = now,
            };
            var passkey = PasskeyEndpoints.NewPasskey(registered, admin.Id, "First passkey", now);
            var (session, token) = PasskeyEndpoints.NewSession(admin, passkey.Id, passkeys.Value, now);

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            if (await db.Users.AnyAsync(ct)) return AlreadySetUp();
            db.Users.Add(admin);
            db.Passkeys.Add(passkey);
            db.Sessions.Add(session);
            await db.SaveChangesAsync(ct);
            // The way back in without the passkey. It follows the admin's role, and no role is above Admin.
            var recovery = await keys.CreateAsync(admin.Id, RecoveryKeyName, expiresAt: null, scopes: null, ct);
            // Before the commit: a crash between the two leaves an unclaimed installation, never a live code.
            codes.Spend();
            await tx.CommitAsync(ct);

            await AuditAsync(audit, ctx, admin, true, null);
            return Results.Ok(new SetupDoneDto(PasskeyEndpoints.SignedIn(ctx, admin, session, token), recovery.PlaintextToken));
        });

        return app;
    }

    private static async ValueTask<object?> GuardAsync(EndpointFilterInvocationContext call, EndpointFilterDelegate next)
    {
        var ctx = call.HttpContext;
        var services = ctx.RequestServices;
        if (await services.GetRequiredService<AppDbContext>().Users.AnyAsync(ctx.RequestAborted)) return AlreadySetUp();
        // An endpoint without a code in its request throws here and never runs.
        var code = call.Arguments.OfType<ISetupRequest>().Single().Code;
        if (services.GetRequiredService<SetupCode>().Matches(code)) return await next(call);
        await AuditAsync(services.GetRequiredService<IAuditLog>(), ctx, null, false, "wrong or expired setup code");
        return Results.Json(new { message = "This setup code is wrong or has expired. Make a new link on the server with: ./install.sh link" },
            statusCode: StatusCodes.Status403Forbidden);
    }

    private static bool AddressIsFixed(ConsoleSettings console, PasskeyHost passkeys) => console.Fixed || passkeys.Configured;

    private static async Task<SetupStateDto> StateAsync(
        AppDbContext db, ConsoleSettings console, PasskeyHost passkeys, ICertificateProbe probe, CaddyCertificateLog log,
        TimeProvider clock, CancellationToken ct)
    {
        var origin = passkeys.Configured
            ? passkeys.Value.AllowedOrigins.First()
            : (await db.Instance.AsNoTracking().SingleAsync(ct)).ConsoleOrigin;
        var isFixed = AddressIsFixed(console, passkeys);
        // With configured passkeys something else may serve the page, and its certificate is not ours to judge.
        if (passkeys.Configured || ConsoleOrigin.ProxiedHost(origin) is not { } host)
            return new SetupStateDto(origin, isFixed, CertificateReady: true, null);
        var served = await probe.ReadAsync(host, ct);
        var ready = served is { MatchesName: true } && served.NotAfter > clock.GetUtcNow();
        return new SetupStateDto(origin, isFixed, ready, ready ? null : log.Latest(host)?.Error);
    }

    // Caddy expands "{...}" in the ACME email, its environment included.
    private static bool IsEmail(string email) =>
        email.Length <= 254 && !RulePlaceholders.HasBrace(email) && !email.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
        && MailAddress.TryCreate(email, out var parsed) && parsed.Address == email;

    private static IResult AlreadySetUp() =>
        Results.Conflict(new { message = "This installation already has an administrator. Sign in instead." });

    private static IResult AddressFirst() =>
        Results.Conflict(new { message = "Choose the console's address first." });

    private static Task AuditAsync(IAuditLog audit, HttpContext ctx, User? admin, bool success, string? details) =>
        audit.WriteAsync(new AuditEntry
        {
            ActorName = admin?.Name ?? "anonymous",
            ActorUserId = admin?.Id,
            Action = "Create First Administrator",
            TargetType = "User",
            TargetName = admin?.Name ?? "administrator",
            SourceIp = ctx.Connection.RemoteIpAddress?.ToString(),
            Success = success,
            Details = details,
        }, ctx.RequestAborted);
}
