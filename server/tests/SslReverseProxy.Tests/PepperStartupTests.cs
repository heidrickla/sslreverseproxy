using System.Net;
using SslReverseProxy.Infrastructure.Security;
using Xunit;

namespace SslReverseProxy.Tests;

/// <summary>The API keys of an installation outlive any start, whatever pepper that start is given.</summary>
public sealed class PepperStartupTests : IDisposable
{
    private readonly string _db = ProductionFactory.NewDbPath();

    public void Dispose() => ProductionFactory.DeleteDatabase(_db);

    private static string NewPepper(int bytes = 32) => Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(bytes));

    private ProductionFactory Start(string? pepper) =>
        new(_db, new Dictionary<string, string?> { ["Security:ApiKeyPepper"] = pepper });

    private static async Task<HttpStatusCode> WhoAmI(ProductionFactory f, string key)
    {
        var client = f.Https();
        client.DefaultRequestHeaders.Add("X-Api-Key", key);
        return (await client.GetAsync("/api/whoami")).StatusCode;
    }

    private string FirstStart(string? pepper)
    {
        using var f = Start(pepper);
        return f.AdminKey();
    }

    private static string StartFailure(ProductionFactory f)
    {
        using (f) return Assert.ThrowsAny<Exception>(() => f.CreateClient()).ToString();
    }

    [Fact]
    public async Task ANewPepperOnEveryStart_BreaksNoKey()
    {
        var key = FirstStart(NewPepper());
        foreach (var next in new[] { NewPepper(), null, "", "not base64!", NewPepper() })
        {
            using var f = Start(next);
            Assert.Equal(HttpStatusCode.OK, await WhoAmI(f, key));
        }
    }

    [Fact]
    public async Task WithoutAPepper_OneIsMade_Private_AndKept()
    {
        var key = FirstStart(null);
        var path = _db + ".pepper";
        var made = File.ReadAllText(path);
        Assert.Equal(ApiKeyPepper.Bytes, Convert.FromBase64String(made).Length);
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

        using var f = Start(null);
        Assert.Equal(HttpStatusCode.OK, await WhoAmI(f, key));
        Assert.Equal(made, File.ReadAllText(path));
    }

    /// <summary>A database from before the pepper had a file: its keys, and no file beside it.</summary>
    [Fact]
    public async Task AnOlderDatabase_KeepsItsPepper_OnceAKeyHasProvedIt()
    {
        var pepper = NewPepper();
        var key = FirstStart(pepper);
        File.Delete(_db + ".pepper");

        // The upgrade ran the old README command, which made up a pepper. It must not become the kept one.
        using (var wrong = Start(NewPepper()))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await WhoAmI(wrong, key));
            Assert.False(File.Exists(wrong.PepperPath));
        }
        using (var right = Start(pepper))
        {
            Assert.False(File.Exists(right.PepperPath));
            Assert.Equal(HttpStatusCode.OK, await WhoAmI(right, key));
            Assert.Equal(pepper, File.ReadAllText(right.PepperPath));
        }
        using var later = Start(NewPepper());
        Assert.Equal(HttpStatusCode.OK, await WhoAmI(later, key));
    }

    [Fact]
    public void AnOlderDatabase_WithoutItsPepper_DoesNotStart()
    {
        FirstStart(NewPepper());
        File.Delete(_db + ".pepper");
        Assert.Contains("Security:ApiKeyPepper is not set", StartFailure(Start(null)));
        Assert.False(File.Exists(_db + ".pepper"));
    }

    [Fact]
    public void ADamagedPepperFile_StopsTheStart_AndStaysAsItIs()
    {
        FirstStart(NewPepper());
        foreach (var damaged in new[] { "", "not base64!" })
        {
            File.WriteAllText(_db + ".pepper", damaged);
            Assert.Contains("Restore it from a backup", StartFailure(Start(NewPepper())));
            Assert.Equal(damaged, File.ReadAllText(_db + ".pepper"));
        }
    }

    [Fact]
    public void AFirstStart_WithAPepperThatIsNotBase64_IsRefused() =>
        Assert.Contains("Security:ApiKeyPepper is not base64", StartFailure(Start("not base64!")));

    [Fact]
    public async Task AShortPepper_StillStarts()
    {
        var key = FirstStart(NewPepper(16));
        using var f = Start(null);
        Assert.Equal(HttpStatusCode.OK, await WhoAmI(f, key));
    }
}
