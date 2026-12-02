namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationComparisonTests
{
    /// <summary>Does not turn a filtered delta into global validation of a disconnected malformed original.</summary>
    [Theory]
    [MemberData(nameof(DeltaCases))]
    public async Task ExecuteAsync_FilteredOldView_UsesTheExactReferenceForDisconnectedInvalidEdges(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);

        // WHY: The physical endpoint satisfies the real native FK while explicit graph admission
        // excludes it. This retains a logically dangling disconnected branch without bypassing DDL.
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`GraphId`,`Id`,`TenantId`,`Enabled`) VALUES (7,99,0,0);
            INSERT INTO `BulkComparisonEdges` (`Id`,`GraphId`,`Source`,`Target`)
            VALUES (11,7,1,2),(12,7,3,99)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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
            .Graph<ComparisonGraph>()
            .InGraph(7L)
            .WithQueryOptions(options);

        var writer = graph.Mutations();
        var excludedTarget = await graph.ContainsNodeAsync(99L, cancellationToken);
        var selection = writer
            .ReachabilityDelta()
            .Sources(node => node.Key == 1L);

        var added = -1L;
        var removed = -1L;
        using var observation = database.Probe.Observe();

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

        var commands = database.Probe.Commands;

        // Assert
        Assert.False(excludedTarget);
        Assert.Null(failure);
        Assert.Equal(0L, added);
        Assert.Equal(0L, removed);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains(
                "doka-graph-old-view",
                StringComparison.Ordinal));

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Retains old origin membership after a Host callback changes its output-query attribute.</summary>
    [Theory]
    [MemberData(nameof(DeltaCases))]
    public async Task ExecuteAsync_OldSelectedOrigins_SurviveChangedHostPredicateData(
        string target,
        bool reconstruct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            UPDATE `NativeNodes` SET `Payload` = 'eligible' WHERE `Id` = 1;
            INSERT INTO `BulkComparisonEdges` (`GraphId`,`Source`,`Target`) VALUES (7,1,2)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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

        var writer = host
            .Graph<ComparisonGraph>()
            .InGraph(7L)
            .WithQueryOptions(options)
            .Mutations();

        var selection = writer
            .ReachabilityDelta()

            // WHY: This projected selection is executed and awaited before the captured Host context leaves the test.
            // ReSharper disable once AccessToDisposedClosure
            .Sources(node => host
                .Set<NativeNode>()
                .Any(row =>
                    row.GraphId == 7L && row.Id == node.Key && row.Payload == "eligible"));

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
                        .Set<NativeNode>()
                        .Where(row => row.GraphId == 7L && row.Id == 1L)
                        .ExecuteUpdateAsync(
                            update => update.SetProperty(row => row.Payload, "blocked"),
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
}
