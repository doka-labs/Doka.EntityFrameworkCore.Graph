using DockerAuthentication = DotNet.Testcontainers.Configurations.IDockerEndpointAuthenticationConfiguration;
using OperatingSystemConfiguration = DotNet.Testcontainers.Configurations.IOperatingSystem;

namespace Doka.Graph.Testing.Containers;

/// <summary>Preserves platform behavior while configuring the first cached client before construction.</summary>
internal sealed class GraphDockerOperatingSystem : OperatingSystemConfiguration
{
    private readonly OperatingSystemConfiguration _original;

    /// <summary>Wraps Docker client policy, leaving path handling with its original owner.</summary>
    internal GraphDockerOperatingSystem(
        OperatingSystemConfiguration original
    )
    {
        ArgumentNullException.ThrowIfNull(original);
        _original = original;
        DockerEndpointAuthConfig = new GraphDockerEndpointConfiguration(original.DockerEndpointAuthConfig);
    }

    /// <inheritdoc />
    public DockerAuthentication DockerEndpointAuthConfig { get; }

    /// <inheritdoc />
    public string NormalizePath(
        string path
    ) => _original.NormalizePath(path);
}
