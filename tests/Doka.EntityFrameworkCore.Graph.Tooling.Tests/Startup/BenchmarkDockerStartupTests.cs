namespace Doka.EntityFrameworkCore.Graph.Tooling.Tests;

/// <summary>Checks the child-process startup protocol and both actual benchmark server owners.</summary>
public sealed class BenchmarkDockerStartupTests
{
    /// <summary>A skipped child cannot provide startup evidence through a successful runner exit.</summary>
    [Fact(Explicit = true)]
    public void RequireExecutedResult_SkippedChild_CannotPassAsAStartup()
    {
        // Arrange
        const int successfulExit = 0;

        // Act
        var failure = Record.Exception(() => GraphDockerStartupProcess.RequireExecutedResult("Skip", successfulExit));

        // Assert
        Assert.IsType<XunitException>(failure, exactMatch: false);
    }

    /// <summary>A child matching no facts is rejected even if its ordinary runner exits successfully.</summary>
    [Fact(Explicit = true)]
    public async Task RunAsync_EmptyChildSelection_CannotPassAsAStartup()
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
        Assert.IsType<XunitException>(failure, exactMatch: false);
    }

    /// <summary>Already canceled calls cannot launch or execute an owned startup.</summary>
    [Fact(Explicit = true)]
    public async Task RunAsync_CanceledCall_IsRejectedBeforeStartingTheChild()
    {
        // Arrange
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await GraphDockerStartupProcess.RunAsync(
                typeof(BenchmarkDockerStartupTests),
                nameof(RunAsync_CanceledCall_IsRejectedBeforeStartingTheChild),
                false,
                static _ => throw new InvalidOperationException("Canceled startup must not run."),
                canceled.Token);
        });

        // Assert
        Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
    }

    /// <summary>The native benchmark branch configures the first real cached client in a fresh process.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    public Task CheckAsync_NativeBenchmarkStartup_UsesTheUnlimitedClient() => CheckAsync(
        "mariadb123",
        nameof(CheckAsync_NativeBenchmarkStartup_UsesTheUnlimitedClient),
        TestContext.Current.CancellationToken);

    /// <summary>The independent PostgreSQL benchmark branch cannot rely on an earlier native startup.</summary>
    [Fact(Explicit = true, DisableParallelization = true)]
    public Task CheckAsync_PostgresBenchmarkStartup_UsesTheUnlimitedClient() => CheckAsync(
        "postgres18",
        nameof(CheckAsync_PostgresBenchmarkStartup_UsesTheUnlimitedClient),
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
                await using var database = await GraphBenchmarkDatabase.OpenAsync(
                    engine,
                    Configure,
                    currentCancellationToken);
            },
            cancellationToken);

        // Assert
        Assert.True(result.ExitCode == 0, result.Output);
    }
}
