namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeBudgetTests
{
    [Theory]
    [MemberData(nameof(BudgetDimensions))]
    public async Task ExploreAsync_ExploratoryNativeQueries_ReportUnknownForUnprovedZeroBudgetSearches(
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
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var options = retainedStates
            ? new GraphQueryOptions { MaxRetainedSearchStates = 0 }
            : new GraphQueryOptions { MaxExaminedTransitions = 0 };

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(options)
            .ReachabilityBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.ExploreAsync(cancellationToken);

        // Assert
        Assert.Null(result.IsReachable);
        Assert.False(result.IsComplete);
        Assert.Equal(
            retainedStates
                ? GraphStopReason.RetainedStateLimit
                : GraphStopReason.TransitionLimit,
            result.StopReason);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ExploreAsync_SufficientNativeExplorationCaps_ReturnCompletedPositiveAndNegativeProofs(
        string target,
        bool expected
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
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1000,
                    MaxRetainedSearchStates = 10000,
                })
            .ReachabilityBetween(
                1,
                expected
                    ? 4
                    : 6);

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.ExploreAsync(cancellationToken);

        // Assert
        Assert.Equal(expected, result.IsReachable);
        Assert.True(result.IsComplete);
        Assert.Equal(GraphStopReason.Completed, result.StopReason);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("`NativeEdges`", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(ExploratoryTerminals))]
    public async Task ExploreAsync_PublicExplorationCancellationAfterAClosedAdmissionReader_NeverReturnsPartialSuccess(
        string target,
        string terminal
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

        await SeedLinearPrefixAsync(database, cancellationToken);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var readersWhenCanceled = -1;
        var interceptor = new NativeReadBoundaryInterceptor(
            sql => GraphNativeSqlPatterns
                .NativeEdgeSource()
                .IsMatch(sql),
            () =>
            {
                // WHY: The context and its awaited readers finish before this callback's cancellation source and
                // database dispose.
                // ReSharper disable once AccessToDisposedClosure
                readersWhenCanceled = database.Probe.OpenReaders;

                // WHY: The context and its awaited readers finish before this callback's cancellation source and
                // database dispose.
                // ReSharper disable once AccessToDisposedClosure
                canceled.Cancel();
            },
            requireRows: true,
            minimumFields: 4);

        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1000,
                    MaxRetainedSearchStates = 10000,
                });

        object? result = null;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            result = terminal switch
            {
                "reachability" => await scope
                    .ReachabilityBetween(1, 3)
                    .ExploreAsync(canceled.Token),
                "find" => await scope
                    .PathsBetween(1, 3)
                    .ExploreFindAsync(canceled.Token),
                "shortest" => await scope
                    .PathsBetween(1, 3)
                    .ExploreShortestAsync(canceled.Token),
                _ => throw new ArgumentOutOfRangeException(nameof(terminal)),
            };
        });

        var commands = database.Probe.Commands;
        List<Exception?> missingTables = [];

        foreach (var command in commands.Where(command => command.Sql.StartsWith(
            "CREATE TEMPORARY TABLE ",
            StringComparison.Ordinal)))
        {
            var table = GraphNativeSqlPatterns
                .TemporaryTable()
                .Match(command.Sql)
                .Groups["table"].Value;

            missingTables.Add(
                await Record.ExceptionAsync(async () => await GraphTemporaryWorksetTests.ScalarAsync(
                    context,
                    $$"""SELECT COUNT(*) FROM {{table}}""",
                    cancellationToken)));
        }

        _output.WriteLine(error?.ToString() ?? "Exploration returned without cancellation.");

        // Assert
        Assert.True(interceptor.Triggered);
        Assert.Equal(1, interceptor.ReadRows);
        Assert.True(interceptor.MatchedFieldCount >= 4);
        Assert.Equal(0, readersWhenCanceled);
        Assert.Null(result);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(
            terminal == "reachability"
                ? 3
                : 0,
            missingTables.Count);

        Assert.All(
            missingTables,
            missing => Assert.Equal(
                1146,
                Assert.IsType<MySqlException>(missing)
                    .Number));

        Assert.Equal(
            missingTables.Count,
            commands.Count(command => command.Sql.StartsWith("DROP TEMPORARY TABLE ", StringComparison.Ordinal)));

        foreach (var created in commands.Where(command => command.Sql.StartsWith(
            "CREATE TEMPORARY TABLE ",
            StringComparison.Ordinal)))
        {
            var table = GraphNativeSqlPatterns
                .TemporaryTable()
                .Match(created.Sql)
                .Groups["table"].Value;

            Assert.Single(commands, command => command.Sql == $$"""DROP TEMPORARY TABLE {{table}}""");
        }

        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(COMMIT|ROLLBACK|START TRANSACTION)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Same(
            context.Database.GetDbConnection(),
            transaction.GetDbTransaction()
                .Connection);

        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
