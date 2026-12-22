using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SslReverseProxy.Api;
using SslReverseProxy.Api.Auth;
using SslReverseProxy.Api.Endpoints;
using SslReverseProxy.Api.Health;
using SslReverseProxy.Core.Abstractions;
using SslReverseProxy.Core.Domain;
using SslReverseProxy.Infrastructure.Persistence;
using SslReverseProxy.Infrastructure.Proxy;
using SslReverseProxy.Infrastructure.Security;
using Xunit;

namespace SslReverseProxy.Tests;

/// <summary>First run, and the ways someone without the code, or too late, might try to take an installation.</summary>
public sealed class SetupTests : IDisposable
{
    private const string Domain = "proxy.example.com";
    private const string Origin = "https://" + Domain;
    private static readonly string[] Steps = ["state", "address", "passkey", "administrator"];

    private readonly ProductionFactory _f = new();

    public void Dispose() => _f.Dispose();

    private string NewCode() => _f.Services.GetRequiredService<SetupCode>().Issue();

    private Task<HttpResponseMessage> Post(string step, object body) => _f.Https().PostAsJsonAsync($"/api/setup/{step}", body);

    private static async Task<JsonNode> Json(HttpResponseMessage r) => JsonNode.Parse(await r.Content.ReadAsStringAsync())!;

    private async Task<JsonNode> Ok(string step, object body)
    {
        var r = await Post(step, body);
        Assert.True(r.StatusCode == HttpStatusCode.OK, $"{step}: {r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return await Json(r);
    }

    private static SoftAuthenticator Authenticator(string origin = Origin, string rpId = Domain) => new() { Origin = origin, RpId = rpId };

    private async Task<object> Answer(string code, SoftAuthenticator auth, string name = "Pat")
    {
        var begin = await Ok("passkey", new { code, name });
        return new { code, handle = (string)begin["handle"]!, response = auth.Create(begin["options"]!) };
    }

    private async Task<(JsonNode Done, HttpResponseMessage Response)> Claim(string code)
    {
        await Ok("address", new { code, domain = Domain, email = "pat@example.com" });
        var r = await Post("administrator", await Answer(code, Authenticator()));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return (await Json(r), r);
    }

    private int Users() => _f.Db(db => db.Users.Count());

    [Fact]
    public async Task TheHolderOfTheCode_SetsTheAddress_AndBecomesTheAdministrator()
    {
        var client = _f.Https();
        Assert.True((bool)(await Json(await client.GetAsync("/api/setup")))["needed"]!);
        var code = NewCode();
        Assert.Null((string?)(await Ok("state", new { code }))["origin"]);

        var state = await Ok("address", new { code, domain = "Proxy.Example.com.", email = "pat@example.com" });
        Assert.Equal(Origin, (string?)state["origin"]);
        Assert.False((bool)state["certificateReady"]!);
        var plan = _f.Proxy.Applied.Last();
        Assert.Equal((Domain, "pat@example.com"), (plan.ConsoleHost, plan.AcmeEmail));

        var now = _f.Clock.GetUtcNow();
        _f.Probe.Served[Domain] = new ServedCertificate("01", now.AddDays(-1), now.AddDays(80), "Test CA", "ECDSA 256", true);
        Assert.True((bool)(await Ok("state", new { code }))["certificateReady"]!);

        // Passkeys work at the new address without a restart.
        var r = await Post("administrator", await Answer(code, Authenticator()));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var done = await Json(r);
        var admin = _f.Db(db => db.Users.Single());
        Assert.Equal(("Pat", Role.Admin), (admin.Name, admin.Role));

        var session = new HttpRequestMessage(HttpMethod.Get, "/api/whoami");
        session.Headers.Add("Cookie", r.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionTokens.CookieName)).Split(';')[0]);
        Assert.Equal(admin.Id.ToString(), (string?)(await Json(await client.SendAsync(session)))["userId"]);

        var recovery = new HttpRequestMessage(HttpMethod.Get, "/api/whoami");
        recovery.Headers.Add("X-Api-Key", (string)done["recoveryKey"]!);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(recovery)).StatusCode);

        Assert.False((bool)(await Json(await client.GetAsync("/api/setup")))["needed"]!);
        Assert.False(File.Exists(_f.CodePath));
    }

    [Fact]
    public async Task OnThisComputerOnly_NeedsNoProxy()
    {
        var code = NewCode();
        Assert.Equal("http://localhost:8080", (string?)(await Ok("address", new { code }))["origin"]);
        Assert.Empty(_f.Proxy.Applied.Where(p => p.ConsoleHost is not null));
        var r = await Post("administrator", await Answer(code, Authenticator("http://localhost:8080", "localhost")));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    // The code

    [Fact]
    public async Task WithoutTheCode_NoStepDoesAnything()
    {
        var code = NewCode();
        var stored = File.ReadAllText(_f.CodePath).Split(' ')[1];
        foreach (var wrong in new[] { null, "", " ", "0", "AAAA-AAAA-AAAA-AAAA-AAAA", code[..^1], code + "0", stored, new string('0', 64), new string('Z', 100_000) })
        {
            _f.ClientAddress = new IPAddress(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4)); // the limit is tested below
            foreach (var step in Steps)
                Assert.Equal(HttpStatusCode.Forbidden, (await Post(step, new { code = wrong, domain = Domain, name = "Mallory" })).StatusCode);
        }
        Assert.Equal(0, Users());
        Assert.Null(_f.Db(db => db.Instance.Single().ConsoleOrigin));
        Assert.Empty(_f.Proxy.Applied);
        // The attempts, and never what was tried, are in the audit log.
        var audit = _f.Db(db => db.AuditEntries.ToList());
        Assert.NotEmpty(audit);
        Assert.All(audit, a => Assert.False(a.Success));
        Assert.DoesNotContain(audit, a => (a.Details + a.TargetName + a.ActorName).Contains(code[..4]));
        await Ok("state", new { code });
    }

    [Fact]
    public async Task WithNoCodeMade_NothingMatches()
    {
        foreach (var guess in new[] { null, "", new string('0', 20), new string('0', 64) })
            Assert.Equal(HttpStatusCode.Forbidden, (await Post("state", new { code = guess })).StatusCode);
        foreach (var damaged in new[] { "", "garbage", "9999999999", "9999999999 ", $"9999999999 {new string('0', 63)}" })
        {
            File.WriteAllText(_f.CodePath, damaged);
            Assert.Equal(HttpStatusCode.Forbidden, (await Post("state", new { code = "" })).StatusCode);
        }
    }

    [Fact]
    public async Task ACode_Expires_AndANewOneReplacesIt()
    {
        var first = NewCode();
        _f.Clock.Advance(SetupCode.Lifetime - TimeSpan.FromSeconds(1));
        await Ok("state", new { code = first });
        _f.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Forbidden, (await Post("state", new { code = first })).StatusCode);

        var second = NewCode();
        var third = NewCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await Post("state", new { code = second })).StatusCode);
        await Ok("state", new { code = third });
        // As a person might type it from another screen.
        await Ok("state", new { code = " " + third.ToLowerInvariant().Replace("-", " ").Replace('0', 'o').Replace('1', 'l') });
    }

    [Fact]
    public void TheCodeFile_HoldsAHash_AndIsPrivate()
    {
        var code = NewCode();
        var text = File.ReadAllText(_f.CodePath);
        Assert.DoesNotContain(code, text);
        Assert.DoesNotContain(code.Replace("-", ""), text);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(_f.CodePath));
    }

    [Fact]
    public async Task Guessing_IsLimitedPerAddress_AndAForgedForwardedHeaderDoesNotHelp()
    {
        async Task<HttpStatusCode> Guess(int i)
        {
            var m = new HttpRequestMessage(HttpMethod.Post, "/api/setup/state") { Content = JsonContent.Create(new { code = $"{i}" }) };
            m.Headers.Add("X-Forwarded-For", $"198.51.100.{i}");
            return (await _f.Https().SendAsync(m)).StatusCode;
        }
        for (var i = 0; i < SetupEndpoints.RequestsPerMinute; i++) Assert.Equal(HttpStatusCode.Forbidden, await Guess(i));
        Assert.Equal(HttpStatusCode.TooManyRequests, await Guess(100));
        Assert.Equal(["203.0.113.9"], _f.Db(db => db.AuditEntries.Select(a => a.SourceIp).Distinct().ToList()));

        // Behind Caddy on the loopback every client keeps its own limit.
        _f.ClientAddress = IPAddress.Loopback;
        Assert.Equal(HttpStatusCode.Forbidden, await Guess(101));
        Assert.Contains("198.51.100.101", _f.Db(db => db.AuditEntries.Select(a => a.SourceIp).ToList()));
    }

    // Once there is an administrator

    [Fact]
    public async Task ACode_WorksOnce()
    {
        var code = NewCode();
        await Claim(code);
        foreach (var step in Steps)
            Assert.Equal(HttpStatusCode.Conflict, (await Post(step, new { code, domain = "evil.example.com", name = "Mallory" })).StatusCode);
        Assert.Equal(1, Users());
        Assert.Equal(Origin, _f.Db(db => db.Instance.Single().ConsoleOrigin));
    }

    [Fact]
    public async Task OfManyClaimsAtOnce_OneWins()
    {
        var code = NewCode();
        await Ok("address", new { code, domain = Domain });
        var bodies = new List<object>();
        for (var i = 0; i < 8; i++) bodies.Add(await Answer(code, Authenticator(), $"Claimant {i}"));
        var results = await Task.WhenAll(bodies.Select(b => Post("administrator", b)));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(7, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal((1, 1, 1), _f.Db(db => (db.Users.Count(), db.Passkeys.Count(), db.ApiKeys.Count())));
    }

    /// <summary>An installation from before this change has its administrator from the first start, with or without passkeys.</summary>
    [Fact]
    public async Task AnInstallationWithAnyUser_CannotBeClaimed_EvenWithALiveCode()
    {
        var code = NewCode();
        var key = _f.AdminKey();
        Assert.False((bool)(await Json(await _f.Https().GetAsync("/api/setup")))["needed"]!);
        foreach (var step in Steps)
            Assert.Equal(HttpStatusCode.Conflict, (await Post(step, new { code, domain = Domain, name = "Mallory" })).StatusCode);

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:AppDb"] = $"Data Source={_f.DbPath};Pooling=False",
        }).Build();
        File.Delete(_f.CodePath);
        Assert.Equal(SetupLinkCommand.AlreadySetUp, await SetupLinkCommand.RunAsync(config));
        Assert.False(File.Exists(_f.CodePath));
        Assert.Equal(1, Users());
        Assert.NotEmpty(key);
    }

    // The passkey

    [Theory]
    [InlineData("https://evil.example", Domain)]
    [InlineData("http://proxy.example.com", Domain)]
    [InlineData(Origin, "evil.example")]
    public async Task APasskeyMadeElsewhere_IsRefused_AndTheCodeSurvives(string origin, string rpId)
    {
        var code = NewCode();
        await Ok("address", new { code, domain = Domain });
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("administrator", await Answer(code, Authenticator(origin, rpId)))).StatusCode);
        Assert.Equal(0, Users());
        await Ok("state", new { code });
    }

    [Fact]
    public async Task APasskeyCeremony_IsNeeded_AndSingleUse()
    {
        var code = NewCode();
        Assert.Equal(HttpStatusCode.Conflict, (await Post("passkey", new { code, name = "Pat" })).StatusCode); // no address yet
        await Ok("address", new { code, domain = Domain });
        foreach (var body in new object[] { new { code }, new { code, handle = "x" }, new { code, handle = "x", response = new { } } })
            Assert.Equal(HttpStatusCode.BadRequest, (await Post("administrator", body)).StatusCode);

        // A sign-in ceremony, which anyone may start, does not stand in for a setup one.
        var signIn = await Json(await _f.Https().PostAsync("/api/auth/passkey/options", null));
        var stolen = new { code, handle = (string)signIn["handle"]!, response = Authenticator().Create((await Ok("passkey", new { code, name = "Pat" }))["options"]!) };
        Assert.Equal(HttpStatusCode.BadRequest, (await Post("administrator", stolen)).StatusCode);
        Assert.Equal(0, Users());
    }

    // The address

    [Theory]
    [InlineData("localhost")]
    [InlineData("203.0.113.9")]
    [InlineData("*.example.com")]
    [InlineData("https://proxy.example.com")]
    [InlineData("proxy.example.com/path")]
    [InlineData("proxy.example.com:8443")]
    [InlineData("user@proxy.example.com")]
    [InlineData("{env.PATH}.example.com")]
    [InlineData("[::1]")]
    [InlineData("0x7f.1")]
    public async Task AnAddressThatIsNotADomain_IsRefused(string domain)
    {
        var r = await Post("address", new { code = NewCode(), domain });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.NotNull((await Json(r))["errors"]!["domain"]);
        Assert.Empty(_f.Proxy.Applied);
    }

    [Theory]
    [InlineData("{env.Proxy__CloudflareApiToken}@example.com")]
    [InlineData("pat")]
    [InlineData("Pat <pat@example.com>")]
    [InlineData("pat@example.com\nx")]
    public async Task AnEmailCaddyWouldExpand_OrThatIsNone_IsRefused(string email)
    {
        var r = await Post("address", new { code = NewCode(), domain = Domain, email });
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.NotNull((await Json(r))["errors"]!["email"]);
        Assert.Empty(_f.Proxy.Applied);
    }

    [Fact]
    public async Task AnAddressTheProxyCannotServe_IsNotKept()
    {
        _f.Proxy.RefuseConfig = true;
        var code = NewCode();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Post("address", new { code, domain = Domain })).StatusCode);
        Assert.Null(_f.Db(db => db.Instance.Single().ConsoleOrigin));
        Assert.Equal(HttpStatusCode.Conflict, (await Post("passkey", new { code, name = "Pat" })).StatusCode);
    }

    [Fact]
    public async Task AConfiguredDomain_IsUsed_AndNotChangedBySetup()
    {
        using var f = new ProductionFactory(settings: new Dictionary<string, string?> { ["Console:Domain"] = Domain });
        var code = f.Services.GetRequiredService<SetupCode>().Issue();
        var state = await Json(await f.Https().PostAsJsonAsync("/api/setup/state", new { code }));
        Assert.Equal((Origin, true), ((string?)state["origin"], (bool)state["fixed"]!));
        Assert.Equal(HttpStatusCode.Conflict,
            (await f.Https().PostAsJsonAsync("/api/setup/address", new { code, domain = "other.example.com" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.Https().PostAsJsonAsync("/api/setup/passkey", new { code, name = "Pat" })).StatusCode);
    }

    // The console once Caddy serves it

    private async Task<HttpClient> SetUp()
    {
        var (done, _) = await Claim(NewCode());
        var client = _f.Https();
        client.DefaultRequestHeaders.Add("X-Api-Key", (string)done["recoveryKey"]!);
        return client;
    }

    [Fact]
    public async Task NoRule_MayShareTheConsolesHost()
    {
        var admin = await SetUp();
        var server = await Json(await admin.PostAsJsonAsync("/api/servers", new { name = "A", host = "192.0.2.10", os = "linux" }));
        var rules = $"/api/servers/{(string)server["id"]!}/rules";
        foreach (var domain in new[] { Domain, "PROXY.example.com." })
        {
            var r = await admin.PostAsJsonAsync(rules, new { domain, pathPrefix = "/app", upstreamUrl = "http://192.0.2.10:3000", enableTls = true, enabled = true });
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.Contains("serves this console", await r.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.Created, (await admin.PostAsJsonAsync(rules,
            new { domain = "app.example.com", upstreamUrl = "http://192.0.2.10:3000", enableTls = true, enabled = true })).StatusCode);

        // A backup from elsewhere cannot bring one in either.
        var backup = await Json(await admin.GetAsync("/api/backup"));
        backup["servers"]![0]!["rules"]![0]!["domain"] = Domain;
        var dry = await Json(await admin.PostAsJsonAsync("/api/backup/import/dry-run", new JsonObject { ["mode"] = "merge", ["document"] = backup }));
        Assert.Contains("serves this console", dry["problems"]!.ToJsonString());
    }

    [Fact]
    public async Task StopAndRollback_DoNotTakeTheConsoleOffline()
    {
        var admin = await SetUp();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync("/api/proxy/stop", null)).StatusCode);
        var id = _f.Db(db =>
        {
            var old = new ConfigSnapshot { ConfigJson = CaddyConfigBuilder.Build(new ProxyPlan([], []), new ProxyOptions()).ToJsonString() };
            db.ConfigSnapshots.Add(old);
            db.SaveChanges();
            return old.Id;
        });
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/proxy/rollback", new { snapshotId = id })).StatusCode);
        Assert.Equal(0, _f.Proxy.RawApplied);
    }

    [Theory]
    [InlineData(false, false, false, false)] // nothing to serve
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, false)] // stopped by an operator
    [InlineData(false, true, false, true)] // the console
    public async Task AStart_BringsTheProxyUp_WhenItHasSomethingToServe(bool rule, bool console, bool stopped, bool starts)
    {
        _f.Db(db =>
        {
            var instance = db.Instance.Single();
            (instance.ConsoleOrigin, instance.ProxyStopped) = (console ? Origin : null, stopped);
            if (rule)
                db.Servers.Add(new ProxyServer
                {
                    Name = "A", Host = "192.0.2.10",
                    Rules = [new ProxyRule { Domain = "app.example.com", UpstreamUrl = "http://192.0.2.10:3000", Enabled = true }],
                });
            return db.SaveChanges();
        });
        var launcher = new ProxyLauncher(_f.Services.GetRequiredService<IServiceScopeFactory>(), _f.Services.GetRequiredService<ProxyChanges>(),
            _f.Services.GetRequiredService<ICertificateChecks>(), NullLogger<ProxyLauncher>.Instance);
        await launcher.LaunchAsync(CancellationToken.None);
        Assert.Equal(starts, _f.Proxy.Applied.Count > 0);
    }

    [Fact]
    public void TheConsoleRoute_ComesFirst_AndSetsTheClientsAddress()
    {
        var rule = new ProxyRule { Domain = "*.example.com", UpstreamUrl = "http://192.0.2.10:3000", EnableTls = true, Enabled = true };
        var config = CaddyConfigBuilder.Build(new ProxyPlan([rule], [], Domain, "pat@example.com"), new ProxyOptions());
        Assert.True(CaddyConfigBuilder.ServesConsole(config, Domain));
        Assert.False(CaddyConfigBuilder.ServesConsole(config, "other.example.com"));
        Assert.False(CaddyConfigBuilder.ServesConsole(CaddyConfigBuilder.Build(new ProxyPlan([rule], []), new ProxyOptions()), Domain));
        var json = config.ToJsonString();
        Assert.Contains("127.0.0.1:8080", json);
        Assert.Contains("\"X-Forwarded-For\":[\"{http.vars.client_ip}\"]", json);
        Assert.Contains("pat@example.com", json);
    }

    [Fact]
    public void AnInternationalName_IsKeptAsTheBrowserSendsIt() =>
        Assert.Equal("https://xn--mnchen-3ya.example.com", ConsoleOrigin.FromDomain("München.example.com", out _));

    [Theory]
    [InlineData(null, 9000, null)]
    [InlineData("http://localhost:8080", 9000, "http://localhost:9000")]
    [InlineData("http://localhost:8080", 80, "http://localhost")]
    [InlineData(Origin, 9000, Origin)]
    public void ALocalAddress_FollowsThePort(string? stored, int port, string? expected) =>
        Assert.Equal(expected, ConsoleOrigin.WithPort(stored, port));
}
