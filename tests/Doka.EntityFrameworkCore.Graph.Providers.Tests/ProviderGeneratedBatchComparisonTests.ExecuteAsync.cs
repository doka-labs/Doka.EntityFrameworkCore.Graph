namespace Doka.Graph.Providers.Tests;

public sealed partial class ProviderGeneratedBatchComparisonTests
{
    /// <summary>Restores an earlier completed native batch when a later input fails endpoint admission.</summary>
    [Theory]
    [MemberData(
        nameof(ProviderMutationComparisonTests.Strategies),
        MemberType = typeof(ProviderMutationComparisonTests))]
    public async Task ExecuteAsync_FailureAfterACompletedBatch_RestoresTheCompletePrefix(
        string target,
        bool bundled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<BatchContext>(options => new BatchContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.Nodes.AddRange(new BatchNode { Id = 1 }, new BatchNode { Id = 2 });
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var rows = Enumerable
            .Range(0, 17)
            .Select(index => new EdgeInput<long>(
                1,
                index == 16
                    ? 999
                    : 2));

        var operation = host
            .Graph<BatchGraph>()
            .InGraph(1L)
            .WithQueryOptions(Options(bundled))
            .Mutations()
            .CreateEdges(rows);

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(cancellationToken));
        var actual = await host
            .Edges
            .AsNoTracking()
            .LongCountAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphReferenceException>(failure);
        Assert.Equal(0, actual);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Retains exact filtered-source fallback instead of validating an unrelated malformed branch.</summary>
    [Theory]
    [MemberData(
        nameof(ProviderMutationComparisonTests.Strategies),
        MemberType = typeof(ProviderMutationComparisonTests))]
    public async Task ExecuteAsync_FilteredDeltaSource_DoesNotReadADisconnectedInvalidBranch(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<BatchContext>(options => new BatchContext(options));
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        // WHY: The physical endpoint satisfies the installed FK while graph admission excludes it.
        host.Nodes.AddRange(
            new BatchNode { Id = 1 },
            new BatchNode { Id = 2 },
            new BatchNode { Id = 3 },
            new BatchNode
            {
                Id = 99,
                Enabled = false,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var insert = database.Target.IsSqlServer
            ? "INSERT INTO [BatchEdges] ([Source],[Target]) VALUES (1,2),(3,99)"
            : "INSERT INTO \"BatchEdges\" (\"Source\",\"Target\") VALUES (1,2),(3,99)";

        await host.Database.ExecuteSqlRawAsync(insert, cancellationToken);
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

        var graph = host
            .Graph<BatchGraph>()
            .InGraph(1L)
            .WithQueryOptions(options);

        var writer = graph.Mutations();
        var excludedTarget = await graph.ContainsNodeAsync(99L, cancellationToken);
        var selection = writer
            .ReachabilityDelta()
            .Sources(node => node.Key == 1L);

        var added = -1L;
        var removed = -1L;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithReachabilityDelta(selection)
            .ExecuteAsync(
                (_, _) => Task.CompletedTask,
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(callbackCancellationToken);
                    removed = await effects.Reachability.Removed.LongCountAsync(callbackCancellationToken);
                },
                cancellationToken));

        // Assert
        Assert.False(excludedTarget);
        Assert.Null(failure);
        Assert.Equal(0L, added);
        Assert.Equal(0L, removed);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
