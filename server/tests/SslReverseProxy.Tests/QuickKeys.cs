using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SslReverseProxy.Core.Abstractions;
using SslReverseProxy.Infrastructure.Security;

namespace SslReverseProxy.Tests;

internal static class QuickKeys
{
    /// <summary>
    /// The service's own key hasher with 1,000 rounds in place of its 120,000: hashing keys was a quarter of
    /// the suite's CPU. ProductionFactory and ApiKeyHasherTests keep the full count.
    /// </summary>
    public static void HashKeysQuickly(this IServiceCollection services) =>
        services.RemoveAll<IApiKeyHasher>().AddSingleton<IApiKeyHasher>(
            sp => new ApiKeyHasher(sp.GetRequiredService<ApiKeyPepper>().Value, iterations: 1_000));
}
