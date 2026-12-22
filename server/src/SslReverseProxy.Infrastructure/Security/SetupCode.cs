using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SslReverseProxy.Infrastructure.Persistence;

namespace SslReverseProxy.Infrastructure.Security;

/// <summary>
/// The one-time code that lets its holder create the first administrator. Only a command run on the host makes one,
/// so an installation nobody has asked a code for cannot be claimed at all. The file beside the database holds the
/// code's hash and expiry; a new code replaces the last.
/// </summary>
public sealed class SetupCode(string? path, TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    // Crockford's base32: no I, L, O or U. Twenty characters are 100 bits.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 20;

    public string Issue()
    {
        if (path is null) throw new InvalidOperationException("A database in memory has nowhere to keep a setup code.");
        var code = RandomNumberGenerator.GetString(Alphabet, Length);
        var expires = (clock.GetUtcNow() + Lifetime).ToUnixTimeSeconds();
        DatabaseFile.WritePrivate(path, $"{expires.ToString(CultureInfo.InvariantCulture)} {Convert.ToHexString(Hash(code))}", replace: true);
        return string.Join('-', code.Chunk(4).Select(c => new string(c)));
    }

    /// <summary>Compares in constant time, with or without a code to compare to.</summary>
    public bool Matches(string? presented)
    {
        var (expires, stored) = Read();
        var same = CryptographicOperations.FixedTimeEquals(Hash(Normalize(presented)), stored);
        return same & clock.GetUtcNow().ToUnixTimeSeconds() < expires;
    }

    public void Spend()
    {
        if (path is not null) File.Delete(path);
    }

    private (long Expires, byte[] Hash) Read()
    {
        var none = (0L, new byte[SHA256.HashSizeInBytes]);
        string[] parts;
        try { parts = path is null ? [] : File.ReadAllText(path).Split(' '); }
        catch (FileNotFoundException) { return none; }
        return parts.Length == 2 && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var expires)
            && parts[1].Length == SHA256.HashSizeInBytes * 2
            ? (expires, Convert.FromHexString(parts[1]))
            : none;
    }

    // As typed from a screen: any case, with or without dashes, and Crockford's look-alikes.
    private static string Normalize(string? code) =>
        new((code ?? string.Empty).ToUpperInvariant().Where(char.IsAsciiLetterOrDigit)
            .Select(c => c switch { 'O' => '0', 'I' or 'L' => '1', _ => c }).ToArray());

    private static byte[] Hash(string code) => SHA256.HashData(Encoding.UTF8.GetBytes(code));
}
