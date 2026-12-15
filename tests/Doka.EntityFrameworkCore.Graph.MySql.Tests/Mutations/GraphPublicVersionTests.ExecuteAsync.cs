namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPublicVersionTests
{
    /// <summary>Consumes the outer instance proof once while independently supplied stale states reject.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_GroupInstancePrecondition_IsScopedAndDoesNotIgnoreNewStaleTokens(
        string target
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
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var initial = await writer.ReadVersionAsync(cancellationToken);

        // Act
        var receipt = await writer
            .IfVersion(initial)
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(Key("Beta", "Alpha"))
                        .EnsureAsync(new EdgeInput<string>("Beta", "Alpha"), callbackCancellationToken);

                    await group
                        .Edge(Key())
                        .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), callbackCancellationToken);
                },
                cancellationToken);

        var current = await writer.ReadVersionAsync(cancellationToken);
        var failure = await Record.ExceptionAsync(() => writer
            .IfVersion(current)
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(Key("Beta", "Alpha"))
                        .RemoveAsync(callbackCancellationToken);

                    var independent = writer.ImportInstanceVersion(current.Export());
                    await writer
                        .IfVersion(independent)
                        .Edge(Key())
                        .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), callbackCancellationToken);
                },
                cancellationToken));

        var restored = await writer.ReadVersionAsync(cancellationToken);

        var edgeCount = await host
            .Set<VersionEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(2, receipt.CompletedOperationCount);
        Assert.True(receipt.HasDirectChanges);
        Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(current.Export(), restored.Export());
        Assert.Equal(2, edgeCount);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
