namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>Restores the complete participation and original prefix after a real incident delete failed.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DetachAsync_DetachFailureAfterActualFirstDelete_RestoresAllRows(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var setup = database.CreateContext())
        {
            await SeedAsync(setup, cancellationToken);
            await SeedEdgesAsync(setup, cancellationToken);
        }

        var expected = new InvalidOperationException("Injected after the first genuine incident-original delete.");
        var interceptor = new FailIncidentDelete(expected);
        await using var host = database.CreateContext(interceptor: interceptor);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Mutations()
            .Node(1L)
            .DetachAsync(cancellationToken));

        var nodeCount = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        var edgeCount = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Same(expected, failure);
        Assert.Equal(1, interceptor.ActualEffects);
        Assert.Equal(3, nodeCount);
        Assert.Equal(3, edgeCount);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(expected)!.Disposition);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Bounds native command growth by actual originals rather than pairwise duplicate comparisons.</summary>
    [Theory]
    [MemberData(nameof(Degrees))]
    public async Task DetachAsync_IncidentDeduplication_UsesLinearNativeCommands(
        string target,
        int degree
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);

        for (var index = 0; index < degree; index++)
        {
            var id = index + 10;
            await host.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `NativeNodes` (`GraphId`,`Id`,`TenantId`,`Enabled`) VALUES (7,{id},0,1)",
                cancellationToken);

            await host.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO `NativeEdges` (`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`) VALUES (7,1,{id},0,1)",
                cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = database.Probe.Commands.Count;

        // Act
        var removed = await host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Mutations()
            .Node(1L)
            .DetachAsync(cancellationToken);

        var commands = database.Probe.Commands.Count - before;
        var remaining = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        var nodeCount = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(0, remaining);
        Assert.True(
            commands <= degree * 24 + 256,
            "Native lifecycle commands exceeded the fixed setup plus linear per-original envelope: " + commands);

        Assert.Equal(degree + 2, nodeCount);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
