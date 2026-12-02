namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPagingIntegrationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ExplorePageAsync_Exploration_SeparatesUnprovedPageAndCountFromBudgetStopAndCancellation(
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

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxElapsedTime = TimeSpan.Zero })
            .Nodes;

        var request = new GraphPageRequest.Offset(0, 2, true);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await canceled.CancelAsync();

        // Act
        var result = await query.ExplorePageAsync(request, cancellationToken);
        var exactFailure = await Record.ExceptionAsync(() => query.ToPageAsync(request, cancellationToken));
        var cancellation = await Record.ExceptionAsync(() => query.ExplorePageAsync(request, canceled.Token));

        // Assert
        Assert.False(result.IsComplete);
        Assert.True(result.TotalCountRequested);
        Assert.Null(result.ProvenPage);
        Assert.Null(result.ProvenTotalCount);
        Assert.Empty(result.Candidates);
        Assert.Equal(GraphStopReason.ElapsedTimeLimit, result.StopReason);
        Assert.IsType<GraphBudgetExceededException>(exactFailure);
        Assert.IsType<OperationCanceledException>(cancellation, exactMatch: false);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
