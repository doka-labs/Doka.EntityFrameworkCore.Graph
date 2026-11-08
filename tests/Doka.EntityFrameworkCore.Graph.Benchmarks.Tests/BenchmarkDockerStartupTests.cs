using Doka.Graph.Testing.Containers;
using Xunit.Sdk;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks.Tests;

/// <summary>Checks both actual benchmark server owners without building generated benchmark workloads.</summary>
public sealed class BenchmarkDockerStartupTests
{
    /// <summary>A skipped child cannot provide startup evidence through a successful runner exit.</summary>
    [Fact]
    public void SkippedChildCannotPassAsAStartup()
    {
        // Arrange
        const int successfulExit = 0;

        // Act
        var failure = Record.Exception(() => GraphDockerStartupProcess.RequireExecutedResult("Skip", successfulExit));

        // Assert
        Assert.IsAssignableFrom<XunitException>(failure);
    }

    /// <summary>A child matching no facts is rejected even if its ordinary runner exits successfully.</summary>
    [Fact]
    public async Task EmptyChildSelectionCannotPassAsAStartup()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await GraphDockerStartupProcess.RunAsync(
                typeof(BenchmarkDockerStartupTests),
                "MissingStartupProbe",
                false,
                static _ => throw new InvalidOperationException("No startup should be selected."),
                cancellationToken);
        });

        // Assert
        Assert.IsAssignableFrom<XunitException>(failure);
    }

    /// <summary>Already canceled calls cannot launch or execute an owned startup.</summary>
    [Fact]
    public async Task CanceledCallIsRejectedBeforeStartingTheChild()
    {
        // Arrange
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await GraphDockerStartupProcess.RunAsync(
                typeof(BenchmarkDockerStartupTests),
                nameof(CanceledCallIsRejectedBeforeStartingTheChild),
                false,
                static _ => throw new InvalidOperationException("Canceled startup must not run."),
                canceled.Token);
        });

        // Assert
        Assert.IsAssignableFrom<OperationCanceledException>(failure);
    }

    /// <summary>The native benchmark branch configures the first real cached client in a fresh process.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public Task NativeBenchmarkStartupUsesTheUnlimitedClient() => CheckAsync(
        "mariadb123",
        nameof(NativeBenchmarkStartupUsesTheUnlimitedClient),
        TestContext.Current.CancellationToken);

    /// <summary>The independent PostgreSQL benchmark branch cannot rely on an earlier native startup.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    [Trait("Lane", "ContainerStartup")]
    public Task PostgresBenchmarkStartupUsesTheUnlimitedClient() => CheckAsync(
        "postgres18",
        nameof(PostgresBenchmarkStartupUsesTheUnlimitedClient),
        TestContext.Current.CancellationToken);

    private static async Task CheckAsync(
        string engine,
        string methodName,
        CancellationToken cancellationToken
    )
    {
        // Arrange
        static void Configure(
            ModelBuilder _
        ) { }

        // Act
        var result = await GraphDockerStartupProcess.RunAsync(
            typeof(BenchmarkDockerStartupTests),
            methodName,
            false,
            async currentCancellationToken =>
            {
                await using var database =
                    await GraphBenchmarkDatabase.OpenAsync(engine, Configure, currentCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
    }
}
