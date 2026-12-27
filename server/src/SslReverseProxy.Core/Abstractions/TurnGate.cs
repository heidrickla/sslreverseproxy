namespace SslReverseProxy.Core.Abstractions;

/// <summary>Lets one caller in at a time and says how many are queued for their turn.</summary>
public sealed class TurnGate
{
    private readonly SemaphoreSlim _free = new(1, 1);
    private int _waiting;

    /// <summary>Callers that have asked for a turn and not been let in.</summary>
    public int Waiting => Volatile.Read(ref _waiting);

    public async Task EnterAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _waiting);
        try
        {
            await _free.WaitAsync(ct);
        }
        finally
        {
            Interlocked.Decrement(ref _waiting);
        }
    }

    public void Leave() => _free.Release();
}
