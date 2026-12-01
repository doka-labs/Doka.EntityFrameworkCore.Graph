namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>Restores preceding native graph effects when an awaited Host callback throws.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task DetachUsingHostAsync_HostCallbackFailure_RollsBackActualIncidentDeletes(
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

        var expected = new InvalidOperationException("The explicit Host lifecycle callback failed.");
        var observedRemovedEdges = -1;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .Node(1L)
            .DetachUsingHostAsync(
                async signalCancellationToken =>
                {
                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    observedRemovedEdges = await host
                        .Set<NativeEdge>()
                        .CountAsync(signalCancellationToken);

                    throw expected;
                },
                cancellationToken));

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edges = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1, observedRemovedEdges);
        Assert.Equal(3, nodes);
        Assert.Equal(3, edges);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(expected)!.Disposition);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
