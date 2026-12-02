namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Tests native stage hazards separately from Graph pages and schema-capability acceptance.</summary>
public sealed partial class GraphNativeInstalledStageOracleTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeInstalledStageOracleTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses every selected actual native server without creating Graph metadata stand-ins.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    private static async Task PrepareGapAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string rows,
        string key,
        CancellationToken cancellationToken
    )
    {
        foreach (var table in new[] { rows, "GapOwner" })
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $$"""
                SELECT `OperationId` FROM `{{table}}` FORCE INDEX (`PRIMARY`) WHERE `OperationId`=X'{{key}}'
                ORDER BY `OperationId` FOR UPDATE
                """;

            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }
    }

    private static async Task<ClaimOutcome> ClaimAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string key,
        Task release,
        CancellationToken cancellationToken
    )
    {
        await release;
        Exception? primary = null;
        Exception? cleanup = null;
        var inserted = 0;
        try
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = $$"""INSERT INTO `GapOwner` (`OperationId`) VALUES (X'{{key}}')""";
            inserted = await command.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception failure)
        {
            primary = failure;
            using var cleanupClock = TestExecutionPolicy.CreateCleanupWatchdog();
            cleanup = await Record.ExceptionAsync(async () => await transaction.RollbackAsync(cleanupClock.Token));
        }

        return new ClaimOutcome(inserted, primary, cleanup);
    }

    private static async Task<string> SnapshotAsync(
        MySqlConnection connection,
        bool maria,
        CancellationToken cancellationToken
    )
    {
        List<object?[]> snapshots = [];
        foreach (var sql in new[]
            {
                """
                SELECT COLUMN_NAME,COLUMN_TYPE,IS_NULLABLE,CHARACTER_SET_NAME,COLLATION_NAME,
                CHARACTER_MAXIMUM_LENGTH,NUMERIC_PRECISION,NUMERIC_SCALE,DATETIME_PRECISION,COLUMN_DEFAULT,
                EXTRA,GENERATION_EXPRESSION FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='ObservedStage' ORDER BY ORDINAL_POSITION
                """,
                $$"""
                SELECT INDEX_NAME,SEQ_IN_INDEX,COLUMN_NAME,SUB_PART,NON_UNIQUE,INDEX_TYPE,COLLATION,
                {{(maria ? "IGNORED " : "IS_VISIBLE,EXPRESSION ")}}FROM information_schema.STATISTICS
                WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='ObservedStage'
                ORDER BY INDEX_NAME,SEQ_IN_INDEX
                """,
                """
                SELECT k.CONSTRAINT_NAME,k.ORDINAL_POSITION,k.COLUMN_NAME,k.REFERENCED_TABLE_SCHEMA,
                k.REFERENCED_TABLE_NAME,k.REFERENCED_COLUMN_NAME,r.UPDATE_RULE,r.DELETE_RULE,r.MATCH_OPTION
                FROM information_schema.KEY_COLUMN_USAGE AS k
                JOIN information_schema.REFERENTIAL_CONSTRAINTS AS r ON
                r.CONSTRAINT_SCHEMA=k.CONSTRAINT_SCHEMA AND r.TABLE_NAME=k.TABLE_NAME AND
                r.CONSTRAINT_NAME=k.CONSTRAINT_NAME
                WHERE k.TABLE_SCHEMA=DATABASE() AND k.TABLE_NAME='ObservedStage' AND k.REFERENCED_TABLE_NAME
                IS NOT NULL ORDER BY k.CONSTRAINT_NAME,k.ORDINAL_POSITION
                """,
            })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            while (await native.ReadAsync(cancellationToken))
            {
                var values = new object?[native.FieldCount];
                for (var index = 0; index < values.Length; index++)
                {
                    values[index] = native.IsDBNull(index)
                        ? null
                        : native.GetValue(index);
                }

                snapshots.Add(values);
            }

            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        return JsonSerializer.Serialize(snapshots);
    }

    private static async Task<IReadOnlyList<Grant>> ReadGrantsAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
        SELECT TABLE_NAME,'' AS COLUMN_NAME,PRIVILEGE_TYPE FROM information_schema.TABLE_PRIVILEGES
        WHERE TABLE_SCHEMA=DATABASE() UNION ALL SELECT TABLE_NAME,COLUMN_NAME,PRIVILEGE_TYPE
        FROM information_schema.COLUMN_PRIVILEGES WHERE TABLE_SCHEMA=DATABASE()
        UNION ALL SELECT '<global>','',PRIVILEGE_TYPE FROM information_schema.USER_PRIVILEGES ORDER BY 1,2,3
        """;

        List<Grant> grants = [];
        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        while (await native.ReadAsync(cancellationToken))
        {
            grants.Add(new Grant(native.GetString(0), native.GetString(1), native.GetString(2)));
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return grants;
    }

    private static async Task ExecuteAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken,
        MySqlTransaction? transaction = null
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<object?> ScalarAsync(
        MySqlConnection connection,
        string sql,
        CancellationToken cancellationToken,
        MySqlTransaction? transaction = null
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;

        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private sealed record Grant(
        string Table,
        string Column,
        string Privilege
    );

    private sealed record ClaimOutcome(
        int Inserted,
        Exception? Primary,
        Exception? Cleanup
    );
}
