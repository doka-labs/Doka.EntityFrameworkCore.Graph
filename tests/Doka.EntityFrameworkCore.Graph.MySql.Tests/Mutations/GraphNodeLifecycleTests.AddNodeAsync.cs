namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>Creates isolated nodes from typed mapped values and checks idempotent data claims.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task AddNodeAsync_TypedIsolatedNodeCreation_PreservesClaimsAndRetainedGenerations(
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

        var writer = graph.Mutations();

        // Act
        var added = await writer.AddNodeAsync(4L, s_data, new NodeValues("isolated"), cancellationToken);
        var repeated = await writer
            .Node(4L)
            .WithData(s_data)
            .EnsureAsync(new NodeValues("isolated"), cancellationToken);

        var conflict = await Record.ExceptionAsync(() => writer
            .Node(4L)
            .WithData(s_data)
            .EnsureAsync(new NodeValues("different"), cancellationToken));

        var actual = await host
            .Set<NativeNode>()
            .Where(row => row.Id == 4)
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        var maps = adjacency
            ? await MaintenanceFixture.ScalarAsync(
                host,
                "SELECT COUNT(*) FROM `Life_CompactNode` WHERE `N0` = 4",
                cancellationToken)
            : 0;

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(4L, added.Node.Key);
        Assert.Equal(GraphAddOutcome.AlreadyPresent, repeated.Outcome);
        Assert.Equal(
            GraphMutationRejectionReason.DataConflict,
            Assert.IsType<GraphMutationRejectedException>(conflict)
                .Reason);

        Assert.Equal("isolated", actual);
        Assert.Equal(
            adjacency
                ? 2
                : 0,
            maps);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Does not require a hypothetical original-edge mapping to mutate isolated node participation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddNodeAsync_NodeOnlyDefinition_SupportsIsolatedNodesAndEmptyEdgeClear(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, false, false);
                model.HasGraph<NodeOnlyGraph>(graph =>
                {
                    graph
                        .HasIdentity("lifecycle.node-only")
                        .IsDirected();

                    graph.Instances<NativeGraphInstance>(source => source.HasGraphKey(row => row.Id));
                    graph.Nodes<NativeNode>(source => source
                        .HasGraphKey(row => row.GraphId)
                        .HasNodeKey(row => row.Id)
                        .HasData(s_data, data => data.Map(value => value.Payload, row => row.Payload)));
                });
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = host
            .Graph<NodeOnlyGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var added = await writer.AddNodeAsync(4L, s_data, new NodeValues("isolated"), cancellationToken);
        var cleared = await writer.Instance.ClearEdgesAsync(cancellationToken);
        var removed = await writer
            .Node(4L)
            .RemoveAsync(cancellationToken);

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var instanceCount = await host
            .Set<NativeGraphInstance>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(0L, cleared.Removed);
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(3, nodes);
        Assert.Equal(1, instanceCount);
    }
}
