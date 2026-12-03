namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeBudgetTests
{
    [Theory]
    [MemberData(nameof(BudgetDimensions))]
    public async Task ExecuteAsync_ExactNativeQueries_ThrowTheEffectiveHostCapEvenWhenCallRequestsMore(
        string target,
        bool retainedStates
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
        var limit = retainedStates
            ? new GraphQueryOptions { MaxRetainedSearchStates = 0 }
            : new GraphQueryOptions { MaxExaminedTransitions = 0 };

        await using var context = database.CreateContext(graphOptions: options => options.QueryLimits(limit));
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1000,
                    MaxRetainedSearchStates = 1000,
                })
            .ReachabilityBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => query.ExecuteAsync(cancellationToken));

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(
            retainedStates
                ? GraphBudgetKind.RetainedSearchStates
                : GraphBudgetKind.ExaminedTransitions,
            budget.Budget);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_CallBudget_OverridesADefaultWithoutChangingTheSharedModelsOtherContextLimits(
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
        await using var limited = database.CreateContext(
            graphOptions: options => options.QueryLimits(
                new GraphQueryOptions { MaxExaminedTransitions = 0 }));

        // WHY: EF keeps models in a size-limited memory cache that this assembly's tests share and skips storing a
        // model when it is full, so the shared model is passed explicitly instead of through that cache.
        await using var defaults = database.CreateContext(
            graphOptions: options => options.QueryDefaults(
                new GraphQueryOptions { MaxExaminedTransitions = 0 }),
            model: limited.Model);

        await using var firstTransaction = await limited.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await using var secondTransaction = await defaults.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var limitedQuery = limited
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachabilityBetween(1, 4);

        var explicitQuery = defaults
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 })
            .ReachabilityBetween(1, 4);

        // Act
        var error = await Record.ExceptionAsync(() => limitedQuery.ExecuteAsync(cancellationToken));
        var reachable = await explicitQuery.ExecuteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.True(reachable);
        Assert.Same(limited.Model, defaults.Model);
        Assert.Same(firstTransaction, limited.Database.CurrentTransaction);
        Assert.Same(secondTransaction, defaults.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
