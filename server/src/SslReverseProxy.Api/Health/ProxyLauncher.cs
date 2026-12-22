using Microsoft.EntityFrameworkCore;
using SslReverseProxy.Core.Abstractions;
using SslReverseProxy.Core.Domain;
using SslReverseProxy.Infrastructure.Persistence;
using SslReverseProxy.Infrastructure.Proxy;

namespace SslReverseProxy.Api.Health;

/// <summary>
/// Starts Caddy with the service when there is something to serve, so sites and the console come back after a
/// restart. A proxy an operator stopped stays stopped.
/// </summary>
public sealed class ProxyLauncher(
    IServiceScopeFactory scopes, ProxyChanges changes, ICertificateChecks certificates, ILogger<ProxyLauncher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await LaunchAsync(stoppingToken);
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError(ex, "The proxy could not be started.");
        }
    }

    internal async Task LaunchAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        using var change = await changes.EnterAsync(ct);
        var plan = await db.LoadProxyPlanAsync(ct);
        var stopped = (await db.Instance.AsNoTracking().SingleAsync(ct)).ProxyStopped;
        if (plan.ConsoleHost is null && (stopped || !plan.Rules.Any(r => r.Enabled))) return;

        var status = await change.StartAsync(plan, ct);
        if (status.State == ProxyState.Running) certificates.RequestCheck();
        else logger.LogError("The proxy could not be started: {Message}", status.Message);
    }
}
