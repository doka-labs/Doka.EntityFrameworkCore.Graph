using Docker.DotNet;
using Docker.DotNet.Handler.Abstractions;

// WHY: Linked consumers import different namespaces, including a second Version type in Docker models.
using DockerAuthentication = DotNet.Testcontainers.Configurations.IDockerEndpointAuthenticationConfiguration;
using RuntimeVersion = System.Version;

namespace Doka.Graph.Testing.Containers;

/// <summary>Preserves endpoint authentication while giving request cancellation to the caller.</summary>
internal sealed class GraphDockerEndpointConfiguration : DockerAuthentication
{
    private readonly DockerAuthentication _original;

    internal GraphDockerEndpointConfiguration(
        DockerAuthentication original
    )
    {
        ArgumentNullException.ThrowIfNull(original);
        _original = original;
    }

    /// <inheritdoc />
    public RuntimeVersion Version => _original.Version;

    /// <inheritdoc />
    public Uri Endpoint => _original.Endpoint;

    /// <inheritdoc />
    public IAuthProvider AuthProvider => _original.AuthProvider;

    /// <inheritdoc />
    public DockerClientBuilder GetDockerClientBuilder(
        Guid sessionId
    ) => _original
        .GetDockerClientBuilder(sessionId)
        .WithTimeout(Timeout.InfiniteTimeSpan);
}
