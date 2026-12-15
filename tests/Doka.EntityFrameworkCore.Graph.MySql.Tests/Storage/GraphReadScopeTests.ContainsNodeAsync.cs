namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReadScopeTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_RepeatableView_DoesNotCombineOldAbAndAtomicallyReplacedBcEdges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            AddAbGraph(seed);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var pinned = database.CreateContext();
        await using var pinnedTransaction = await pinned.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var pinnedScope = pinned
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        // Act
        var firstRead = await pinnedScope.ContainsNodeAsync(1, cancellationToken);

        await using (var writer = database.CreateContext())
        await using (var write = await writer.Database.BeginTransactionAsync(cancellationToken))
        {
            await writer
                .Set<NativeEdge>()
                .ExecuteDeleteAsync(cancellationToken);

            writer.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 2,
                    ToId = 3,
                });

            await writer.SaveChangesAsync(cancellationToken);
            await write.CommitAsync(cancellationToken);
        }

        await using var fresh = database.CreateContext();
        await using var freshTransaction = await fresh.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var freshScope = fresh
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var oldEdge = await pinnedScope.CanReachAsync(1, 2, cancellationToken);
        var oldRoute = await pinnedScope.CanReachAsync(1, 3, cancellationToken);
        var newEdge = await freshScope.CanReachAsync(2, 3, cancellationToken);
        var newRoute = await freshScope.CanReachAsync(1, 3, cancellationToken);

        // Assert
        Assert.True(firstRead);
        Assert.True(oldEdge);
        Assert.False(oldRoute);
        Assert.True(newEdge);
        Assert.False(newRoute);
        Assert.Same(pinnedTransaction, pinned.Database.CurrentTransaction);
        Assert.Same(freshTransaction, fresh.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static void AddAbGraph(
        DbContext seed
    )
    {
        seed.Add(new NativeGraphInstance { Id = 7 });
        seed.AddRange(
            new NativeNode
            {
                GraphId = 7,
                Id = 1,
            },
            new NativeNode
            {
                GraphId = 7,
                Id = 2,
            },
            new NativeNode
            {
                GraphId = 7,
                Id = 3,
            });

        seed.Add(
            new NativeEdge
            {
                GraphId = 7,
                FromId = 1,
                ToId = 2,
            });
    }
}
