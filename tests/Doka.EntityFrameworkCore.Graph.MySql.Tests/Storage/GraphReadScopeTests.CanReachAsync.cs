namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReadScopeTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_Executed_OwnWritesAreVisibleWithoutFlushingOrOverlayingPendingTrackerChanges(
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

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var executed = new NativeEdge
        {
            GraphId = 7,
            FromId = 1,
            ToId = 2,
        };

        context.Add(executed);
        await context.SaveChangesAsync(cancellationToken);
        context.Remove(executed);
        var pending = new NativeEdge
        {
            GraphId = 7,
            FromId = 2,
            ToId = 3,
        };

        context.Add(pending);
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var ownWrite = await scope.CanReachAsync(1, 2, cancellationToken);
        var unflushed = await scope.CanReachAsync(1, 3, cancellationToken);
        var executedState = context.Entry(executed)
            .State;

        var pendingState = context.Entry(pending)
            .State;

        // Assert
        Assert.True(ownWrite);
        Assert.False(unflushed);
        Assert.Equal(EntityState.Deleted, executedState);
        Assert.Equal(EntityState.Added, pendingState);
        Assert.DoesNotContain(
            database.Probe.Commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"\b(INSERT|UPDATE|DELETE|COMMIT|ROLLBACK)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
