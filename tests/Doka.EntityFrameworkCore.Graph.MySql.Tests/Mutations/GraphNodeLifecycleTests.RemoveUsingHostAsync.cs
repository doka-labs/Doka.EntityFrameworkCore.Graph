namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeLifecycleTests
{
    /// <summary>A node callback cannot return success after silently ending its addressed graph context.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveUsingHostAsync_NodeCallback_MustPreserveTheActualInstanceLifetime(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, true, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        var owner = await host
            .Set<NativeGraphInstance>()
            .SingleAsync(cancellationToken);

        var node = await host
            .Set<NativeNode>()
            .SingleAsync(row => row.Id == 1, cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host
            .Graph<LifecycleGraph>()
            .InGraph(7L)
            .Mutations()
            .Node(1L)
            .RemoveUsingHostAsync(
                async signalCancellationToken =>
                {
                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    host.Remove(node);

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    host
                        .Entry(owner)
                        .Property("Alive")
                        .CurrentValue = false;

                    // WHY: The awaited mutation or Host-save operation finishes its callback before this context is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    await host.SaveGraphHostChangesAsync(

                        // WHY: The awaited Host save runs this save callback before the context is disposed.
                        // ReSharper disable once AccessToDisposedClosure
                        host.SaveChangesAsync,
                        signalCancellationToken);
                },
                cancellationToken));

        var owners = await host
            .Set<NativeGraphInstance>()
            .CountAsync(row => EF.Property<bool>(row, "Alive"), cancellationToken);

        var nodes = await host
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.IsType<GraphException>(failure, exactMatch: false);
        Assert.Equal(1, owners);
        Assert.Equal(3, nodes);
        Assert.Equal(GraphRollbackDisposition.ScopeRolledBackHostUsable, GraphFailures.Inspect(failure)!.Disposition);
        Assert.Same(transaction, host.Database.CurrentTransaction);
    }
}
