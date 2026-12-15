namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeBudgetTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ExploreAsync_PublicExplorationCancellationAfterSuccessfulHelperClaim_CleansOnlyOwnedState(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? ConfigureInstalledScalar
                : NativeGraphDefinitions.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedLinearPrefixAsync(database, cancellationToken);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var interceptor = new CancelAfterSuccessfulHelper(installed, canceled);
        await using var context = database.CreateContext(interceptor: interceptor);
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
            .ReachabilityBetween(1, 3);

        GraphReachabilityExploration? result = null;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => result = await query.ExploreAsync(canceled.Token));
        var commands = database.Probe.Commands;
        var installedRows = 0L;
        List<Exception?> missingTables = [];

        if (installed)
        {
            // WHY: Read each installed workset count before adding it to the shared cleanup total.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var role in new[] { "Owner", "Visited", "Current", "Next" })
            {
                installedRows += Convert.ToInt64(
                    await GraphTemporaryWorksetTests.ScalarAsync(
                        context,
                        $$"""SELECT COUNT(*) FROM `BudgetWork{{role}}`""",
                        cancellationToken),
                    CultureInfo.InvariantCulture);
            }
        }
        else
        {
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
        }

        _output.WriteLine(error?.ToString() ?? "Exploration returned after the helper cancellation.");

        // Assert
        Assert.True(interceptor.Triggered);
        Assert.Null(result);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(0, installedRows);

        if (installed)
        {
            Assert.Equal(1, interceptor.AffectedRows);
            Assert.Single(
                commands,
                command => command.Sql.StartsWith("INSERT INTO `BudgetWorkOwner` ", StringComparison.Ordinal));

            foreach (var role in new[] { "Current", "Next", "Visited", "Owner" })
            {
                Assert.Single(
                    commands,
                    command => command.Sql.StartsWith(
                        $$"""DELETE FROM `BudgetWork{{role}}` WHERE """,
                        StringComparison.Ordinal));
            }

            Assert.Empty(missingTables);
        }
        else
        {
            Assert.Equal(
                1146,
                Assert.IsType<MySqlException>(Assert.Single(missingTables))
                    .Number);

            var created = Assert.Single(
                commands,
                command => command.Sql.StartsWith("CREATE TEMPORARY TABLE ", StringComparison.Ordinal));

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
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(ProofCases))]
    public async Task ExploreAsync_PublicReadOnlyExploration_PreservesNativePrimaryAndUncertainCleanup(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? ConfigureInstalledScalar
                : NativeGraphDefinitions.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedLinearPrefixAsync(database, cancellationToken);
        var interceptor = new CaptureReadOnlyRejection();
        await using var context = database.CreateContext(interceptor: interceptor);
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var nativeTransaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            isReadOnly: true,
            cancellationToken);

        await using var borrowedTransaction = await context.Database.UseTransactionAsync(
            nativeTransaction,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 })
            .ReachabilityBetween(1, 3);

        GraphReachabilityExploration? result = null;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => result = await query.ExploreAsync(cancellationToken));
        var commands = database.Probe.Commands;
        List<Exception?> missingTables = [];
        var installedRows = 0L;

        if (installed)
        {
            // WHY: Read each installed workset count before adding it to the shared cleanup total.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var role in new[] { "Owner", "Visited", "Current", "Next" })
            {
                installedRows += Convert.ToInt64(
                    await GraphTemporaryWorksetTests.ScalarAsync(
                        context,
                        $$"""SELECT COUNT(*) FROM `BudgetWork{{role}}`""",
                        cancellationToken),
                    CultureInfo.InvariantCulture);
            }
        }
        else
        {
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
        }

        await using var sentinel = connection.CreateCommand();
        sentinel.Transaction = nativeTransaction;
        sentinel.CommandText = "INSERT INTO `NativeGraphs` (`Id`) VALUES (@id)";
        sentinel.Parameters.Add(new MySqlParameter("id", MySqlDbType.Int64) { Value = 1234567L });
        var stillReadOnly =
            await Record.ExceptionAsync(async () => await sentinel.ExecuteNonQueryAsync(cancellationToken));

        _output.WriteLine(error?.ToString() ?? "Read-only exploration returned without a native failure.");

        // Assert
        Assert.Null(result);

        // WHY: Failed admission never established workspace ownership. Preserve the unchanged native
        // primary and the independent cleanup requirement instead of certifying an unowned resource.
        var combined = Assert.IsType<AggregateException>(error);
        var native = Assert.IsType<MySqlException>(combined.InnerExceptions[0]);
        Assert.Same(interceptor.Failure, native);
        Assert.Equal(1792, native.Number);
        Assert.Contains(
            combined.Flatten()
                .InnerExceptions,
            failure => failure is GraphQueryException
            {
                Reason: GraphQueryFailureReason.CleanupRequiresHostAbort,
            });

        Assert.Equal(
            1792,
            Assert.IsType<MySqlException>(stillReadOnly)
                .Number);

        Assert.Equal(0, installedRows);

        if (installed)
        {
            Assert.Single(
                commands,
                command => command.Sql.StartsWith("INSERT INTO `BudgetWorkOwner` ", StringComparison.Ordinal));

            Assert.Empty(missingTables);
        }
        else
        {
            Assert.Equal(
                1146,
                Assert.IsType<MySqlException>(Assert.Single(missingTables))
                    .Number);
        }

        Assert.DoesNotContain(
            commands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(DROP|UPDATE|DELETE|COMMIT|ROLLBACK|START TRANSACTION)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(borrowedTransaction, context.Database.CurrentTransaction);
        Assert.Same(connection, nativeTransaction.Connection);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
