namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationScopeTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task DisposeAsync_DisposingAnUnfinishedUnit_RestoresItsMarkerWithoutCommittingTheHost(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        await HostBeforeAsync(context, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        var scope = await MySqlGraphMutationScope.OpenAsync(
            context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Binding,
            execution,
            facts,
            cancellationToken);

        await GraphMutationProtectionFixture.ProtectAsync(scope, cancellationToken);
        await MySqlGraphCommand.ExecuteAsync(scope.Lease, execution, InsertOriginal, null, cancellationToken);

        // Act
        await scope.DisposeAsync();
        await scope.DisposeAsync();
        var restored = await ReadRelationAsync(context, cancellationToken);
        var rejected = Record.Exception(() => scope.Validate(cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(facts.PrimaryFailure);
        Assert.IsType<InvalidOperationException>(rejected);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalTransactionActive);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.GatesReleased);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal((11L, 1L, 1L), restored);
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
