using Doka.Graph.Indexes.Consumer;

namespace Doka.Graph.Providers.Tests;

/// <summary>Exercises actual provider and sample entry points with a fresh client cache in every child.</summary>
public sealed class ProviderDockerStartupTests
{
    private readonly ProviderDatabaseFixture _fixture;

    /// <summary>Uses the genuine provider server owner in the selected child process.</summary>
    public ProviderDockerStartupTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>The portable fixture initializes its first real PostgreSQL client before construction.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public async Task RunAsync_ProviderStartup_UsesTheUnlimitedClient()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var result = await GraphDockerStartupProcess.RunAsync(
            typeof(ProviderDockerStartupTests),
            nameof(RunAsync_ProviderStartup_UsesTheUnlimitedClient),
            false,
            StartProviderAsync,
            cancellationToken);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
    }

    /// <summary>The same actual startup check rejects a builder created before provider initialization.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public async Task RunAsync_PrematureBuilder_IsRejectedAfterRealProviderStartup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var result = await GraphDockerStartupProcess.RunAsync(
            typeof(ProviderDockerStartupTests),
            nameof(RunAsync_PrematureBuilder_IsRejectedAfterRealProviderStartup),
            true,
            StartProviderAsync,
            cancellationToken);

        // Assert
        Assert.Equal(1, result.ExitCode);
        Assert.Contains(GraphDockerStartupProcess.FiniteClientFailure, result.Output, StringComparison.Ordinal);
    }

    /// <summary>The SCIM sample's actual console entry point configures its own first client.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public Task CheckSampleAsync_ScimSampleStartup_UsesTheUnlimitedClient() => CheckSampleAsync(
        typeof(ScimGraphContext),
        nameof(CheckSampleAsync_ScimSampleStartup_UsesTheUnlimitedClient),
        TestContext.Current.CancellationToken);

    /// <summary>The family sample cannot inherit initialization from the SCIM sample's process.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public Task CheckSampleAsync_FamilySampleStartup_UsesTheUnlimitedClient() => CheckSampleAsync(
        typeof(FamilyTreeContext),
        nameof(CheckSampleAsync_FamilySampleStartup_UsesTheUnlimitedClient),
        TestContext.Current.CancellationToken);

    /// <summary>The routing sample exercises its console startup and full resource cleanup independently.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public Task CheckSampleAsync_RoutingSampleStartup_UsesTheUnlimitedClient() => CheckSampleAsync(
        typeof(RoutingStop),
        nameof(CheckSampleAsync_RoutingSampleStartup_UsesTheUnlimitedClient),
        TestContext.Current.CancellationToken);

    /// <summary>
    /// The index consumer initializes the actual Docker client before constructing its first builder.
    /// </summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public Task CheckSampleAsync_IndexSampleStartup_UsesTheUnlimitedClient() => CheckSampleAsync(
        typeof(IndexCatalogContext),
        nameof(CheckSampleAsync_IndexSampleStartup_UsesTheUnlimitedClient),
        TestContext.Current.CancellationToken);

    private async Task StartProviderAsync(
        CancellationToken cancellationToken
    )
    {
        await using var database = await _fixture.CreateAsync("postgres18", cancellationToken, initializeSchema: false);
    }

    private static async Task CheckSampleAsync(
        Type sampleType,
        string methodName,
        CancellationToken cancellationToken
    )
    {
        // Arrange
        var entry = sampleType.Assembly.EntryPoint
            ?? throw new InvalidOperationException("The sample is not executable.");

        // Act
        var result = await GraphDockerStartupProcess.RunAsync(
            typeof(ProviderDockerStartupTests),
            methodName,
            false,
            currentCancellationToken =>
            {
                currentCancellationToken.ThrowIfCancellationRequested();

                // WHY: Invoke the real console entry point without a sample hook or friend-only startup shortcut.
                // Main owns its prescribed console cancellation; the parent owns cancellation of this process.
                Assert.Equal(0, Assert.IsType<int>(entry.Invoke(null, [Array.Empty<string>()])));

                return Task.CompletedTask;
            },
            cancellationToken);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
    }
}
