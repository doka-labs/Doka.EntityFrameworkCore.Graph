namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>Keeps typed omission distinct from explicit null and checks actual unchanged updates.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ReplaceAsync_NodeData_ChangesPreserveOptionalPresenceAndActualNoopReceipts(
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
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        var node = graph
            .Mutations()
            .Node(1L);

        // Act
        var omitted = await node
            .WithData(s_patch)
            .ReplaceAsync(new NodePatch(GraphValue.Omitted<string?>()), cancellationToken);

        var cleared = await node
            .WithData(s_patch)
            .ReplaceAsync(
                new NodePatch(GraphValue.Specified<string?>(null)),
                cancellationToken);

        var actualNull = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 1)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        var optional = await node
            .WithData(s_patch)
            .UpdateAsync(
                change => change.Set(
                    value => value.Payload,
                    GraphValue.Specified<string?>("optional")),
                cancellationToken);

        var omittedUpdate = await node
            .WithData(s_patch)
            .UpdateAsync(
                change => change.Set(
                    value => value.Payload,
                    GraphValue.Omitted<string?>()),
                cancellationToken);

        var changed = await node
            .WithData(s_data)
            .UpdateAsync(
                change => change.Set(value => value.Payload, "updated"),
                cancellationToken);

        var repeated = await node
            .WithData(s_data)
            .ReplaceAsync(new NodeValues("updated"), cancellationToken);

        var actual = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 1)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, omitted.Outcome);
        Assert.Equal(GraphChangeOutcome.Changed, cleared.Outcome);
        Assert.Null(actualNull);
        Assert.Equal(GraphChangeOutcome.Changed, optional.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, omittedUpdate.Outcome);
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, repeated.Outcome);
        Assert.Equal("updated", actual);
        Assert.Equal(
            3,
            await host
                .Set<NativeEdge>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            3,
            await host
                .Set<NativeNode>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Prevents a node data update from silently detaching surviving incident originals.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ReplaceAsync_NodeDataWithdrawalWithIncidentOriginals_RollsBackActualUpdate(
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
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Structural();

        if (adjacency)
        {
            await graph.RebuildAsync(cancellationToken);
        }

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Node(1L)
            .WithData(s_enabled)
            .ReplaceAsync(false, cancellationToken));

        var enabled = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 1)
            .Select(row => row.Enabled)
            .SingleAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.NodeHasEdges,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.True(enabled);
        Assert.Equal(3, edges);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure)!.Disposition);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
