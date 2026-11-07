// WHY: Type aliases preserve linked bindings when cleanup uses a consumer with broader global imports.

using DockerClientCache =
    System.Collections.Concurrent.ConcurrentDictionary<System.Uri, System.Lazy<Docker.DotNet.IDockerClient>>;
using NativeContainerBuilder = DotNet.Testcontainers.Builders.ContainerBuilder;
using NativeContainerSettings = DotNet.Testcontainers.Configurations.TestcontainersSettings;
using ReflectionFlags = System.Reflection.BindingFlags;

namespace Doka.Graph.Testing.Containers;

/// <summary>Reads the pinned dependency's actual client cache without initializing the Graph policy.</summary>
internal static class GraphDockerClientObservation
{
    /// <summary>Requires a fresh process before any tested startup path constructs a builder.</summary>
    internal static void RequireEmptyCache() => Assert.Empty(ReadCache());

    /// <summary>Reads only an already constructed client and verifies its discovered endpoint.</summary>
    internal static TimeSpan ReadSingleClientTimeout()
    {
        var entry = Assert.Single(ReadCache());
        Assert.True(entry.Value.IsValueCreated);
        Assert.Equal(NativeContainerSettings.OS.DockerEndpointAuthConfig.Endpoint, entry.Key);

        return entry.Value.Value.Options.Timeout;
    }

    private static DockerClientCache ReadCache()
    {
        // WHY: Testcontainers exposes no public cache accessor. Only tests inspect this pinned field;
        // reading GraphContainerPolicy.DockerEndpoint here would initialize it and mask wrong startup order.
        var clientType = typeof(NativeContainerBuilder).Assembly
            .GetType("DotNet.Testcontainers.Clients.DockerApiClient", throwOnError: true)!;

        var field = clientType.GetField(
            "Clients",
            ReflectionFlags.NonPublic | ReflectionFlags.Static);

        return Assert.IsType<DockerClientCache>(field?.GetValue(null));
    }
}
