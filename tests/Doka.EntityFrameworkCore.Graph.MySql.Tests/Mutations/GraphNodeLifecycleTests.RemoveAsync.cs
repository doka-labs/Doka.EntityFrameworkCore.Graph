namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>Rejects Restrict before effects, then removes actual incident originals and participation.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveAsync_RestrictAnd_DetachHaveDistinctAtomicNativeEffects(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await SeedEdgesAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
            await graph.RebuildAsync(cancellationToken);
        }

        var node = graph
            .Mutations()
            .Node(1L);

        // Act
        var restricted = await Record.ExceptionAsync(() => node.RemoveAsync(cancellationToken));
        var countBefore = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var receipt = await node.DetachAsync(cancellationToken);
        var nodes = await host
            .Set<NativeNode>()
            .OrderBy(row => row.Id)
            .Select(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .Select(row => new
            {
                row.FromId,
                row.ToId,
            })
            .ToArrayAsync(cancellationToken);

        var maps = adjacency
            ? await MaintenanceFixture.ScalarAsync(
                host,
                "SELECT COUNT(*) FROM `Life_CompactNode` WHERE `N0` = 1",
                cancellationToken)
            : 0;

        var instanceCount = await host
            .Set<NativeGraphInstance>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.NodeHasEdges,
            Assert.IsType<GraphMutationRejectedException>(restricted)
                .Reason);

        Assert.Equal(3, countBefore);
        Assert.Equal(GraphRemoveOutcome.Removed, receipt.Outcome);
        Assert.Equal([2L, 3L], nodes);
        var remaining = Assert.Single(edges);
        Assert.Equal(2L, remaining.FromId);
        Assert.Equal(3L, remaining.ToId);
        Assert.Equal(0, maps);
        Assert.Equal(1, instanceCount);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Runs actual Host persistence and rejects a successful callback that leaves the wrong state.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveAsync_HostPopulation_RequiresCallbackAndVerifiesActualSavedState(
        string target,
        bool adjacency
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, true, adjacency),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var writer = graph.Mutations();
        var calls = 0;
        var saved = 0;
        var observedCancellationToken = CancellationToken.None;

        // Act
        var implicitDelete = await Record.ExceptionAsync(() => writer
            .Node(1L)
            .RemoveAsync(cancellationToken));

        var falseSuccess = await Record.ExceptionAsync(() => writer
            .Node(1L)
            .RemoveUsingHostAsync(_ => Task.CompletedTask, cancellationToken));

        var added = await writer
            .Node(4L)
            .AddUsingHostAsync(
                async signalCancellationToken =>
                {
                    observedCancellationToken = signalCancellationToken;
                    calls++;
                    host.Add(
                        new NativeNode
                        {
                            GraphId = 7,
                            Id = 4,
                            Enabled = true,
                        });

                    saved = await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, signalCancellationToken);
                },
                cancellationToken);

        var entity = await host
            .Set<NativeNode>()
            .SingleAsync(row => row.Id == 4, cancellationToken);

        var removed = await writer
            .Node(4L)
            .RemoveUsingHostAsync(
                async signalCancellationToken =>
                {
                    calls++;
                    host.Remove(entity);
                    await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, signalCancellationToken);
                },
                cancellationToken);

        var nodeCount = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.HostLifecycleRequired,
            Assert.IsType<GraphMutationRejectedException>(implicitDelete)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(falseSuccess)
                .Reason);

        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(2, calls);
        Assert.Equal(cancellationToken, observedCancellationToken);
        Assert.Equal(1, saved);
        Assert.Equal(3, nodeCount);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
