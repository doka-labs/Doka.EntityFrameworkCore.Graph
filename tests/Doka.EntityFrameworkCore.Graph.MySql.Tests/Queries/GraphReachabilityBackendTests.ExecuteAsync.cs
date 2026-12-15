namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Rejects native recursion truncation even when stored warning capacity is zero.</summary>
    /// <param name="target">The selected native MySQL or MariaDB target.</param>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_RecursiveTruncationWithZeroStoredWarningCapacity_NeverProducesAGraphAnswer(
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
        await context.Database.OpenConnectionAsync(cancellationToken);
        var mariaDb = database.Target.IsMariaDb;
        await context.Database.ExecuteSqlRawAsync(
            mariaDb
                ? "SET SESSION max_recursive_iterations = 1"
                : "SET SESSION cte_max_recursion_depth = 1",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync("SET SESSION max_error_count = 64", cancellationToken);
        const string? nativeProbe = """
            WITH RECURSIVE native_limit_probe(n) AS (SELECT 1
            UNION ALL
            SELECT n + 1
            FROM native_limit_probe
            WHERE n < 8)
            SELECT MAX(n)
            FROM native_limit_probe
            """;

        Exception? controlError = null;

        try
        {
            await GraphTemporaryWorksetTests.ScalarAsync(context, nativeProbe, cancellationToken);
        }
        catch (MySqlException error) when (!mariaDb && error.Number == 3636)
        {
            controlError = error;
        }

        var controlWarnings = mariaDb
            ? await ReadWarningCodesAsync(context, cancellationToken)
            : [];

        await context.Database.ExecuteSqlRawAsync("SET SESSION max_error_count = 0", cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachabilityBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var exactError = await Record.ExceptionAsync(async () => await query.ExecuteAsync(cancellationToken));
        var exploratoryError = await Record.ExceptionAsync(async () => await query.ExploreAsync(cancellationToken));
        var commands = database.Probe.Commands;

        // Assert
        if (mariaDb)
        {
            Assert.Contains(1931, controlWarnings);
            Assert.Null(controlError);
        }
        else
        {
            Assert.Equal(
                3636,
                Assert.IsType<MySqlException>(controlError)
                    .Number);
        }

        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(exactError)
                .Reason);

        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(exploratoryError)
                .Reason);

        Assert.Equal(2, commands.Count(IsRecursive));
        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("SHOW WARNINGS", StringComparison.OrdinalIgnoreCase));

        for (var index = 0; index < commands.Count; index++)
        {
            if (mariaDb && IsRecursive(commands[index]))
            {
                Assert.True(index + 1 < commands.Count);
                Assert.Equal(
                    "SELECT @@warning_count",
                    commands[index + 1]
                        .Sql
                        .Trim(),
                    ignoreCase: true);
            }
        }

        if (!mariaDb)
        {
            Assert.Equal(
                3636,
                Assert.IsType<MySqlException>(exactError.InnerException)
                    .Number);

            Assert.Equal(
                3636,
                Assert.IsType<MySqlException>(exploratoryError.InnerException)
                    .Number);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
