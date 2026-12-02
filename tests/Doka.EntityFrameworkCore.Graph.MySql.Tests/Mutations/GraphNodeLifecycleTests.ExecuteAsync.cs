namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>Shares actual Host save, node birth and a dependent edge with the enclosing atomic group.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ExecuteAsync_NestedNodeHostCallbackAndEdge_ShareOneOuterRollback(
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

        var expected = new InvalidOperationException("The enclosing Host graph unit failed after its child effects.");
        var observed = 0;

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .Mutations()
            .ExecuteAsync(
                async (writer, signalCancellationToken) =>
                {
                    await writer
                        .Node(4L)
                        .AddUsingHostAsync(
                            async saveCancellationToken =>
                            {
                                // WHY: The awaited mutation or Host-save operation finishes its callback before this
                                // context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                host.Add(
                                    new NativeNode
                                    {
                                        GraphId = 7,
                                        Id = 4,
                                        Enabled = true,
                                    });

                                // WHY: The awaited mutation or Host-save operation finishes its callback before this
                                // context is disposed.
                                // ReSharper disable once AccessToDisposedClosure
                                await host.SaveGraphHostChangesAsync(

                                    // WHY: The awaited Host save runs this save callback before the context is
                                    // disposed.
                                    // ReSharper disable once AccessToDisposedClosure
                                    host.SaveChangesAsync,
                                    saveCancellationToken);
                            },
                            signalCancellationToken);

                    await writer.AddEdgeAsync(1L, 4L, signalCancellationToken);

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    observed = await host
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
        Assert.Equal(1, observed);
        Assert.Equal(3, nodes);
        Assert.Equal(0, edges);
        Assert.Equal(
            GraphRollbackDisposition.ScopeRolledBackHostUsable,
            GraphFailures.Inspect(expected)!.Disposition);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
