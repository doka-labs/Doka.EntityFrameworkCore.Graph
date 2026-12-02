namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderMutationComparisonTests
{
    /// <summary>Captures old origin selection before a callback changes its Host-subquery membership.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SuppliedKeyStrategies))]
    public async Task ExecuteAsync_OldOriginSelection_DoesNotReexecuteAgainstChangedHostAttributes(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await host
            .Inputs
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Source, 1L),
                cancellationToken);

        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    DeltaCapture = reconstruct
                        ? GraphDeltaCaptureStrategy.ReconstructOldView
                        : GraphDeltaCaptureStrategy.InitialPairs,
                },
            },
        };

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(options)
            .Mutations();

        var selection = writer
            .ReachabilityDelta()

            // WHY: The awaited mutation group consumes this captured Host query before the Host scope is disposed.
            // ReSharper disable once AccessToDisposedClosure
            .Sources(node => host.Inputs.Any(row => row.Source == node.Key));

        List<long> added = [];
        List<long> removed = [];

        // Act
        await writer
            .WithReachabilityDelta(selection)
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group.AddNamedEdgeAsync(12L, new EdgeInput<long>(1, 3), callbackCancellationToken);
                    await host
                        .Inputs
                        .Where(row => row.Id == 1)
                        .ExecuteUpdateAsync(
                            update => update
                                .SetProperty(row => row.Source, 99L),
                            callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!
                        .Added
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(callbackCancellationToken);

                    removed = await effects
                        .Reachability
                        .Removed
                        .Select(pair => pair.Target.Key)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.Empty(added);
        Assert.Equal(new long[] { 2 }, removed);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Compensates the mutation after old-fact reconstruction and a failing delta consumer.</summary>
    [Theory]
    [MemberData(nameof(Strategies))]
    public async Task ExecuteAsync_DeltaConsumerFailure_RestoresOriginalsAndPreservesTheOuterHostPrefix(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await using var host = database.CreateContext();
        await ProviderSeed.InitializeAsync(host, cancellationToken, ProviderSeed.Edge(11, 1, 2));
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await host
            .Inputs
            .Where(row => row.Id == 1)
            .ExecuteUpdateAsync(
                update => update
                    .SetProperty(row => row.Correlation, "outer-prefix"),
                cancellationToken);

        var options = new GraphQueryOptions
        {
            Algorithms = new GraphAlgorithmOptions
            {
                MutationComparison = new GraphMutationComparisonOptions
                {
                    DeltaCapture = reconstruct
                        ? GraphDeltaCaptureStrategy.ReconstructOldView
                        : GraphDeltaCaptureStrategy.InitialPairs,
                },
            },
        };

        var writer = ProviderSeed
            .Scope(host)
            .WithQueryOptions(options)
            .Mutations();

        var expected = new InvalidOperationException("Delta consumer failed after reading the exact old relation.");
        var observed = -1L;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithReachabilityDelta(writer.ReachabilityDelta())
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(11L)
                        .RemoveAsync(callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    observed = await effects.Reachability!.Removed.LongCountAsync(callbackCancellationToken);

                    throw expected;
                },
                cancellationToken));

        var stored = await host
            .Edges
            .AsNoTracking()
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var prefix = await host
            .Inputs
            .Where(row => row.Id == 1)
            .Select(row => row.Correlation)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1L, observed);
        Assert.Equal(new long[] { 11 }, stored);
        Assert.Equal("outer-prefix", prefix);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(GraphFailures.Inspect(expected)!.CleanupFailures);
    }
}
