using Doka.Graph.Testing.Containers;
using DotNet.Testcontainers.Configurations;
using DockerAuthentication = DotNet.Testcontainers.Configurations.IDockerEndpointAuthenticationConfiguration;
using OperatingSystemConfiguration = DotNet.Testcontainers.Configurations.IOperatingSystem;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Preserves platform-specific behavior while replacing only the owned client policy.</summary>
public sealed class GraphDockerOperatingSystemTests
{
    /// <summary>Delegates normalization and retains the discovered endpoint's identity and authentication.</summary>
    [Fact]
    public void PlatformAndAuthenticationRemainOwnedByTheOriginalConfiguration()
    {
        // Arrange
        var original = new OriginalPlatform();
        var configured = new GraphDockerOperatingSystem(original);
        const string path = "unchanged\\platform/path";

        // Act
        var normalized = configured.NormalizePath(path);
        using var client = configured
            .DockerEndpointAuthConfig
            .GetDockerClientBuilder(Guid.NewGuid())
            .Build();

        // Assert
        Assert.Equal("normalized:" + path, normalized);
        Assert.Equal(original.DockerEndpointAuthConfig.Endpoint, client.Options.Endpoint);
        Assert.Same(original.DockerEndpointAuthConfig.AuthProvider, configured.DockerEndpointAuthConfig.AuthProvider);
        Assert.Equal(Timeout.InfiniteTimeSpan, client.Options.Timeout);
    }

    /// <summary>A missing original owner is rejected before accessing any Docker or platform service.</summary>
    [Fact]
    public void MissingPlatformIsRejected()
    {
        // Arrange
        OperatingSystemConfiguration? original = null;

        // Act
        var error = Record.Exception(() => new GraphDockerOperatingSystem(original!));

        // Assert
        Assert.IsType<ArgumentNullException>(error);
    }

    private sealed class OriginalPlatform : OperatingSystemConfiguration
    {
        /// <inheritdoc />
        public DockerAuthentication DockerEndpointAuthConfig { get; } =
            new DockerEndpointAuthenticationConfiguration(new Uri("http://127.0.0.1:1"));

        /// <inheritdoc />
        public string NormalizePath(
            string path
        ) => "normalized:" + path;
    }
}
