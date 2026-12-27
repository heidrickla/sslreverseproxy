namespace SslReverseProxy.Tests;

internal static class GateQueue
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Returns once <paramref name="count"/> callers are queued at a gate the test holds, which shows that they wait
    /// for it. Fails when one of <paramref name="requests"/> finishes instead, or when fewer arrive in time.
    /// </summary>
    public static async Task HoldsAsync(Func<int> waiting, int count, params (string Name, Task Task)[] requests)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        while (waiting() < count)
        {
            Assert.Empty(Finished());
            Assert.True(started.Elapsed < Limit, $"{waiting()} of {count} reached the gate");
            await Task.Delay(1);
        }
        Assert.Empty(Finished());

        IEnumerable<string> Finished() => requests.Where(r => r.Task.IsCompleted).Select(r => $"{r.Name} did not wait for the gate");
    }
}
