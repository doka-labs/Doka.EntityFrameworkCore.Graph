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
    public async Task RunAsync_ScimSampleStartup_UsesTheUnlimitedClient()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var entry = EntryPoint(typeof(ScimGraphContext));

        // Act
        var result = await GraphDockerStartupProcess.RunAsync(
            typeof(ProviderDockerStartupTests),
            nameof(RunAsync_ScimSampleStartup_UsesTheUnlimitedClient),
            false,
            currentCancellationToken => RunSampleAsync(entry, currentCancellationToken),
            cancellationToken);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
    }

    /// <summary>The family sample cannot inherit initialization from the SCIM sample's process.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public async Task RunAsync_FamilySampleStartup_UsesTheUnlimitedClient()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var entry = EntryPoint(typeof(FamilyTreeContext));

        // Act
        var result = await GraphDockerStartupProcess.RunAsync(
            typeof(ProviderDockerStartupTests),
            nameof(RunAsync_FamilySampleStartup_UsesTheUnlimitedClient),
            false,
            currentCancellationToken => RunSampleAsync(entry, currentCancellationToken),
            cancellationToken);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
    }

    /// <summary>The routing sample exercises its console startup and full resource cleanup independently.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public async Task RunAsync_RoutingSampleStartup_UsesTheUnlimitedClient()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var entry = EntryPoint(typeof(RoutingStop));

        // Act
        var result = await GraphDockerStartupProcess.RunAsync(
            typeof(ProviderDockerStartupTests),
            nameof(RunAsync_RoutingSampleStartup_UsesTheUnlimitedClient),
            false,
            currentCancellationToken => RunSampleAsync(entry, currentCancellationToken),
            cancellationToken);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
    }

    /// <summary>
    /// The index consumer initializes the actual Docker client before constructing its first builder.
    /// </summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public async Task RunAsync_IndexSampleStartup_UsesTheUnlimitedClient()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var entry = EntryPoint(typeof(IndexCatalogContext));

        // Act
        var result = await GraphDockerStartupProcess.RunAsync(
            typeof(ProviderDockerStartupTests),
            nameof(RunAsync_IndexSampleStartup_UsesTheUnlimitedClient),
            false,
            currentCancellationToken => RunSampleAsync(entry, currentCancellationToken),
            cancellationToken);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
    }

    private async Task StartProviderAsync(
        CancellationToken cancellationToken
    )
    {
        await using var database = await _fixture.CreateAsync("postgres18", cancellationToken, initializeSchema: false);
    }

    private static MethodInfo EntryPoint(
        Type sampleType
    ) => sampleType.Assembly.EntryPoint
        ?? throw new InvalidOperationException("The sample is not executable.");

    private static Task RunSampleAsync(
        MethodInfo entry,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // WHY: Invoke the real console entry point without a sample hook or friend-only startup shortcut.
        // Main owns its prescribed console cancellation; the parent owns cancellation of this process. A nonzero
        // exit code fails the child run, which the parent test asserts.
        var exitCode = entry.Invoke(null, [Array.Empty<string>()]) as int?
            ?? throw new InvalidOperationException("The sample entry point must return an exit code.");

        return exitCode == 0
            ? Task.CompletedTask
            : throw new InvalidOperationException($"The sample exited with code {exitCode}.");
    }
}
