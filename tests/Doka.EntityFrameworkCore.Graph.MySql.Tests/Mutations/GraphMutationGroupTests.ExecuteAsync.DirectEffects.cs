namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationGroupTests
{
    /// <summary>Records verified direct changes and expires borrowed effect sources after their callback.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_DirectEffects_KeepOrderNoopsAndHandlingLifetime(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        GraphEffectSet<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? borrowed = null;
        List<GraphDirectEdgeChange<long, long, SimpleEdgeKey<long>>>? owned = null;
        long count = -1;

        // Act
        var receipt = await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    borrowed = effects.DirectEdges!;
                    count = await borrowed.LongCountAsync(callbackCancellationToken);
                    owned = await borrowed
                        .Where(change => change.Kind == GraphDirectEdgeChangeKind.Added)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        var expired = await Record.ExceptionAsync(() => borrowed!.LongCountAsync(cancellationToken));
        var stored = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(3L, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(2L, count);
        Assert.NotNull(owned);
        var ownedDelta = Assert.Single(owned);
        Assert.Equal(0L, ownedDelta.OperationIndex);
        Assert.Equal(1L, ownedDelta.Edge.Source);
        Assert.Equal(2L, ownedDelta.Edge.Target);
        Assert.Equal(
            GraphErrorCode.LifetimeExpired,
            Assert.IsType<GraphException>(expired)
                .Code);

        Assert.Equal(0, stored);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Restores all completed children when the consume callback fails after actual native writes.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ConsumeFailure_RestoresCompletePrefixAndOriginalFailure(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `NativeNodes` SET `Payload`='host-before' WHERE `Id`=3",
            cancellationToken);

        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        var original = new InvalidOperationException("Injected failure after complete child effects.");

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children.AddEdgeAsync(2L, 3L, callbackCancellationToken);
                },
                (_, _) => throw original,
                cancellationToken));

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var sentinel = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 3L)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        var info = GraphFailures.Inspect(original);

        // Assert
        Assert.Same(original, failure);
        Assert.Equal(0, count);
        Assert.Equal("host-before", sentinel);
        Assert.NotNull(info);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info.Disposition);
        Assert.Empty(info.CleanupFailures);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Does not allow a caught failed child to publish a successful atomic group.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_CaughtChildFailurePoison_RestoresPrecedingChildren(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        Exception? caught = null;

        // Act
        var failure = await Record.ExceptionAsync(() => writer.ExecuteAsync(
            async (children, callbackCancellationToken) =>
            {
                await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                caught = await Record.ExceptionAsync(() => children.AddEdgeAsync(2L, 99L, callbackCancellationToken));
            },
            cancellationToken));

        var count = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var info = GraphFailures.Inspect(failure!);

        // Assert
        Assert.NotNull(caught);
        Assert.Same(caught, failure);
        Assert.Equal(0, count);
        Assert.NotNull(info);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, info.Disposition);
        Assert.Empty(info.CleanupFailures);
    }

    /// <summary>Compares the initial and final relation rather than unioning per-child reachability effects.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_Delta_UsesExactNetRelationAndRetainsNativeFilterProjection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await GraphLocalEdgeMutationTests.SeedOriginalAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        long added = -1;
        long removed = -1;
        List<long>? targets = null;

        // Act
        var receipt = await writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(callbackCancellationToken);

                    await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                    await children.AddEdgeAsync(2L, 3L, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    added = await effects.Reachability!.Added.LongCountAsync(callbackCancellationToken);
                    removed = await effects.Reachability.Removed.LongCountAsync(callbackCancellationToken);
                    targets = await effects
                        .Reachability
                        .Added
                        .Where(change => change.Source.Key == 1L)
                        .Select(change => change.Target.Key)
                        .ToListAsync(callbackCancellationToken);
                },
                cancellationToken);

        // Assert
        Assert.Equal(3L, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.Equal(2L, added);
        Assert.Equal(0L, removed);
        Assert.NotNull(targets);
        Assert.Equal(s_expectedLong3L, targets);
    }

    /// <summary>Uses current locking reads under explicit native OFF and preserves qualified ON abort facts.</summary>
    [Theory]
    [MemberData(nameof(GraphMutationRollbackTests.OriginalEffects), MemberType = typeof(GraphMutationRollbackTests))]
    public async Task ExecuteAsync_DeltaCurrentBeforeImage_ObeysActualNativeSnapshotProfile(
        string target,
        bool snapshot
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, snapshot, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var oldCount = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        await GraphLocalEdgeMutationTests.SeedOriginalAsync(setup, cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        List<GraphReachabilityChange<long, long>>? lost = null;
        var workStarted = false;

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .WithReachabilityDelta(
                writer
                    .ReachabilityDelta()
                    .Structural())
            .ExecuteAsync(
                async (children, callbackCancellationToken) =>
                {
                    workStarted = true;
                    await children
                        .Edge(1L, 2L)
                        .RemoveAsync(callbackCancellationToken);
                },
                async (effects, callbackCancellationToken)
                    => lost = await effects.Reachability!.Removed.ToListAsync(callbackCancellationToken),
                cancellationToken));

        // Assert
        Assert.Equal(0, oldCount);

        if (snapshot && database.Target.IsMariaDb)
        {
            Assert.Equal(
                1020,
                Assert.IsType<MySqlException>(failure)
                    .Number);

            Assert.False(workStarted);
            Assert.Null(lost);
            Assert.Equal(GraphRollbackDisposition.HostAlreadyRolledBack, GraphFailures.Inspect(failure)!.Disposition);
        }
        else
        {
            Assert.Null(failure);
            Assert.True(workStarted);
            Assert.NotNull(lost);
            var lostPair = Assert.Single(lost);
            Assert.Equal(1L, lostPair.Source.Key);
            Assert.Equal(2L, lostPair.Target.Key);
        }
    }
}
