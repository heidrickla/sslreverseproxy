using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SslReverseProxy.Core.Abstractions;
using SslReverseProxy.Core.Domain;
using SslReverseProxy.Infrastructure.Persistence;
using SslReverseProxy.Infrastructure.Proxy;

namespace SslReverseProxy.Tests;

/// <summary>
/// The service as an installation runs it, over a database file that outlives the factory when the caller names one.
/// Caddy, the certificate probe, the clock and the client's address are the test's.
/// </summary>
internal sealed class ProductionFactory(string? dbPath = null, IReadOnlyDictionary<string, string?>? settings = null)
    : WebApplicationFactory<Program>
{
    private readonly bool _ownsDatabase = dbPath is null;

    public string DbPath { get; } = dbPath ?? NewDbPath();
    public string PepperPath => DbPath + ".pepper";
    public string CodePath => DbPath + ".setup";
    public FakeProxy Proxy { get; } = new();
    public FakeProbe Probe { get; } = new();
    public ManualClock Clock { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>The address every connection comes from.</summary>
    public IPAddress ClientAddress { get; set; } = IPAddress.Parse("203.0.113.9");

    public static string NewDbPath() => Path.Combine(Path.GetTempPath(), $"sslrp-prod-{Guid.NewGuid():N}.db");

    public static void DeleteDatabase(string path)
    {
        foreach (var file in Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + "*")) File.Delete(file);
    }

    public HttpClient Https() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = false,
    });

    public T Db<T>(Func<AppDbContext, T> f)
    {
        using var scope = Services.CreateScope();
        return f(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>A key of a new administrator.</summary>
    public string AdminKey()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var admin = new User { Name = "Admin", Email = "admin@example.com", Role = Role.Admin };
        db.Users.Add(admin);
        db.SaveChanges();
        return scope.ServiceProvider.GetRequiredService<IApiKeyService>()
            .CreateAsync(admin.Id, "test", null).GetAwaiter().GetResult().PlaintextToken;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(s =>
        {
            s.RemoveAll<IHostedService>();
            s.RemoveAll<TimeProvider>().AddSingleton<TimeProvider>(Clock);
            s.RemoveAll<IProxyController>().AddSingleton<IProxyController>(Proxy);
            s.RemoveAll<ICertificateProbe>().AddSingleton<ICertificateProbe>(Probe);
            s.AddSingleton<IStartupFilter>(new ClientAddressFilter(this));
        });

    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureHostConfiguration(cfg => cfg.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:AppDb"] = $"Data Source={DbPath};Pooling=False",
            ["Security:RequestsPerMinute"] = "100000",
        }).AddInMemoryCollection(settings ?? new Dictionary<string, string?>()));
        return base.CreateHost(builder);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (_ownsDatabase) DeleteDatabase(DbPath);
    }

    private sealed class ClientAddressFilter(ProductionFactory factory) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, rest) =>
            {
                ctx.Connection.RemoteIpAddress = factory.ClientAddress;
                return rest(ctx);
            });
            next(app);
        };
    }
}
