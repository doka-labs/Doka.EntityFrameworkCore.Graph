namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReadScopeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(ReadOnlyStores))]
    public async Task Observe_NativeReadOnlyHostTransaction_AllowsCTEReadsAndNeverUpgradesForWorkspaceExecution(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            installed
                ? ConfigureReadOnlyInstalled
                : NativeGraphDefinitions.ConfigureScalar,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = (MySqlConnection)context.Database.GetDbConnection();
        await using var nativeTransaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            isReadOnly: true,
            cancellationToken);

        await using var borrowedTransaction = await context.Database.UseTransactionAsync(
            nativeTransaction,
            cancellationToken);

        var selectOne = await GraphTemporaryWorksetTests.ScalarAsync(context, "SELECT 1", cancellationToken);
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        bool selected;
        IReadOnlyList<NativeCommandObservation> selectCommands;

        // Act
        using (database.Probe.Observe())
        {
            selected = await scope.CanReachAsync(1, 4, cancellationToken);
            selectCommands = database.Probe.Commands;
        }

        var workspace = scope.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 });
        bool? answer = null;
        using var observation = database.Probe.Observe();

        var error = await Record.ExceptionAsync(async ()
            => answer = await workspace.CanReachAsync(1, 4, cancellationToken));

        var workspaceCommands = database.Probe.Commands;
        List<Exception?> absentTables = [];
        long installedRows = 0;

        if (installed)
        {
            foreach (var role in new[] { "Owner", "Visited", "Current", "Next" })
            {
                var rows = await GraphTemporaryWorksetTests.ScalarAsync(
                    context,
                    $$"""SELECT COUNT(*) FROM `ReadOnlyWork{{role}}`""",
                    cancellationToken);

                installedRows += Convert.ToInt64(rows, CultureInfo.InvariantCulture);
            }
        }
        else
        {
            foreach (var command in workspaceCommands.Where(command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE ",
                StringComparison.Ordinal)))
            {
                var table = GraphNativeSqlPatterns
                    .TemporaryTable()
                    .Match(command.Sql)
                    .Groups["table"].Value;

                absentTables.Add(
                    await Record.ExceptionAsync(async () => await GraphTemporaryWorksetTests.ScalarAsync(
                        context,
                        $$"""SELECT COUNT(*) FROM {{table}}""",
                        cancellationToken)));
            }
        }

        await using var write = connection.CreateCommand();
        write.Transaction = nativeTransaction;
        write.CommandText = "INSERT INTO `NativeGraphs` (`Id`) VALUES (@id)";
        write.Parameters.Add(new MySqlParameter("id", MySqlDbType.Int64) { Value = 1234567L });
        var stillReadOnly =
            await Record.ExceptionAsync(async () => await write.ExecuteNonQueryAsync(cancellationToken));

        _output.WriteLine(error?.ToString() ?? "Read-only workspace returned without an exception.");

        if (error is AggregateException aggregate)
        {
            var innerFailures = aggregate.Flatten()
                .InnerExceptions;

            // WHY: Capture the flattened failures once and report them in their recorded order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var failureIndex = 0; failureIndex < innerFailures.Count; failureIndex++)
            {
                var failure = innerFailures[failureIndex];
                _output.WriteLine(
                    "Read-only failure="
                    + failure.GetType()
                        .FullName
                    + "; nativeCode="
                    + (failure is MySqlException native
                        ? native.Number.ToString(CultureInfo.InvariantCulture)
                        : "none")
                    + "; reason="
                    + (failure is GraphQueryException graph
                        ? graph.Reason.ToString()
                        : "none")
                    + "; RequiresHostAbort="
                    + (failure
                            .Data["RequiresHostAbort"]
                            ?.ToString()
                        ?? "unset")
                    + "; RequiresSessionDiscard="
                    + (failure
                            .Data["RequiresSessionDiscard"]
                            ?.ToString()
                        ?? "unset"));
            }
        }

        // Assert
        Assert.True(selected);
        Assert.Equal(1, Convert.ToInt32(selectOne, CultureInfo.InvariantCulture));
        Assert.Contains(selectCommands, command => command.Sql.Contains("WITH RECURSIVE", StringComparison.Ordinal));
        Assert.Null(answer);

        // WHY: The failed workspace admission leaves ownership uncertain; cleanup remains an
        // independent failure while the original native rejection is preserved as the primary.
        var combined = Assert.IsType<AggregateException>(error);
        Assert.Equal(
            1792,
            Assert.IsType<MySqlException>(combined.InnerExceptions[0])
                .Number);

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

        if (installed)
        {
            Assert.Equal(0, installedRows);
            Assert.Single(
                workspaceCommands,
                command => command.Sql.StartsWith("INSERT INTO `ReadOnlyWorkOwner` ", StringComparison.Ordinal));

            Assert.DoesNotContain(
                workspaceCommands,
                command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal)
                    && !command.Sql.StartsWith("INSERT INTO `ReadOnlyWorkOwner` ", StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(
                1146,
                Assert.IsType<MySqlException>(Assert.Single(absentTables))
                    .Number);

            Assert.DoesNotContain(
                workspaceCommands,
                command => command.Sql.StartsWith("INSERT ", StringComparison.Ordinal));
        }

        Assert.DoesNotContain(
            workspaceCommands,

            // WHY: IgnoreCase follows the current runtime culture; generated regexes fix casing at build time.
            command => Regex.IsMatch(
                command.Sql,
                @"^\s*(DROP|UPDATE|DELETE|COMMIT|START TRANSACTION)\b",
                RegexOptions.IgnoreCase));

        Assert.Same(borrowedTransaction, context.Database.CurrentTransaction);
        Assert.Same(connection, nativeTransaction.Connection);
        Assert.Equal(ConnectionState.Open, connection.State);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
