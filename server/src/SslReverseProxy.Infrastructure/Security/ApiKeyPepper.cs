using System.Security.Cryptography;
using SslReverseProxy.Infrastructure.Persistence;

namespace SslReverseProxy.Infrastructure.Security;

/// <summary>
/// The pepper every API key hash is bound to. Production keeps it in a file beside the database it belongs to: made or
/// taken from <c>Security:ApiKeyPepper</c> on the first start, and never replaced, so a later start with another value,
/// or with none, still accepts every key.
/// </summary>
public sealed class ApiKeyPepper(string? configured, string? path)
{
    /// <summary>The length of a generated pepper (<c>openssl rand -base64 32</c>).</summary>
    public const int Bytes = 32;

    private readonly Lock _lock = new();
    private bool _unproven;

    /// <summary>Base64, or null for none (outside Production only).</summary>
    public string? Value { get; private set; } = string.IsNullOrWhiteSpace(configured) ? null : configured.Trim();

    public bool IsShort => Value is not null && Convert.FromBase64String(Value).Length < Bytes;

    /// <summary>
    /// Settles the pepper for a Production start and returns a warning to log, if any. An installation from before the
    /// file existed has keys made with a pepper only its configuration knows, so the configured one is written down
    /// once a key has verified with it (<see cref="Proven"/>).
    /// </summary>
    public string? Settle(bool keysExist)
    {
        if (path is not null && File.Exists(path))
        {
            var stored = File.ReadAllText(path).Trim();
            if (!Usable(stored))
                throw new InvalidOperationException($"{path} does not hold a base64 pepper. Restore it from a backup; the API keys cannot be checked without it.");
            var differs = Value is not null && Value != stored;
            Value = stored;
            return differs
                ? $"Security:ApiKeyPepper differs from the pepper this installation's API keys were made with; the one in {path} stays in use."
                : null;
        }
        if (Value is null)
        {
            if (keysExist || path is null)
                throw new InvalidOperationException(
                    "Security:ApiKeyPepper is not set, and the API keys in this database were made with one. Set it to the value used before.");
            Value = Convert.ToBase64String(RandomNumberGenerator.GetBytes(Bytes));
        }
        else if (!Usable(Value))
        {
            throw new InvalidOperationException("Security:ApiKeyPepper is not base64. Leave it unset for a new installation, or set the value used before.");
        }
        if (path is null) return null;
        if (!keysExist)
        {
            DatabaseFile.WritePrivate(path, Value, replace: false);
            return null;
        }
        _unproven = true;
        return $"Security:ApiKeyPepper will be kept in {path} once an API key has been accepted with it. If keys are refused, it is not the one they were made with.";
    }

    /// <summary>A key verified with <see cref="Value"/>.</summary>
    public void Proven()
    {
        if (!_unproven) return;
        lock (_lock)
        {
            if (!_unproven) return;
            DatabaseFile.WritePrivate(path!, Value!, replace: false);
            _unproven = false;
        }
    }

    private static bool Usable(string pepper) =>
        pepper.Length > 0 && Convert.TryFromBase64String(pepper, new byte[pepper.Length], out var length) && length > 0;
}
