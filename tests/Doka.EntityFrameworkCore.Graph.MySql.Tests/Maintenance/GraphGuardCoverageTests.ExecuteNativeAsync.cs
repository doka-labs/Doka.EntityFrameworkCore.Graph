namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphGuardCoverageTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Qualifies the same current parent-read footprint with direct native commands and no Graph operation.
    /// </summary>
    [Theory]
    [MemberData(nameof(NativeTargets))]
    public async Task ExecuteNativeAsync_PlainNativeParentCursor_QualifiesOwnInsertFootprintAndRelease(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureSourceControls(model, null, includeAuxiliary: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.OpenConnectionAsync(cancellationToken);
        await SeedAuxiliaryScopesAsync(host, includeAlphaParent: true, cancellationToken);
        await using var competitor = database.CreateContext();
        await competitor.Database.OpenConnectionAsync(cancellationToken);
        await using var observer = GraphWriteReadBasisTests.Observer(database);
        await WriterReadBasisFixture.OpenOwnedSessionAsync(observer, WriterSnapshotProfile.Default, cancellationToken);
        var connection = (MySqlConnection)host.Database.GetDbConnection();
        var other = (MySqlConnection)competitor.Database.GetDbConnection();
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var hint = database.Target.IsMariaDb
            ? " FORCE INDEX (`PRIMARY`)"
            : " USE INDEX (`PRIMARY`)";

        const string columns = "`p`.`Tenant`, `p`.`Id`, `p`.`Tenant` AS __doka_raw0, `p`.`Id` AS __doka_raw1";
        var source = $$"""SELECT {{columns}} FROM `SourceControlEdges` AS p{{hint}} WHERE (`p`.`Tenant` = @guard0)""";

        List<(string Tenant, long Id)[]> maxima = [];
        List<bool> advances = [];
        List<(string Tenant, long Id)[]> batches = [];

        // Act
        await ExecuteNativeAsync(other, null, "SET SESSION innodb_lock_wait_timeout = 1", cancellationToken);

        var isolation = await ScalarNativeAsync(
            connection,
            transaction,
            database.Target.IsMariaDb
                ? "SELECT @@tx_isolation"
                : "SELECT @@transaction_isolation",
            cancellationToken);

        var guardRows = 0;

        await using (var command = ParentCommand(
            connection,
            transaction,
            $$"""SELECT 1 FROM `SourceControlEdges`{{hint}} WHERE `Tenant` = @guard0 FOR UPDATE"""))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                guardRows++;
            }
        }

        var first = await MaximumAsync(
            connection,
            transaction,
            source,
            null,
            maxima,
            advances,
            cancellationToken);

        batches.Add(
            await BoundedAsync(
                connection,
                transaction,
                source,
                null,
                first[0],
                1,
                cancellationToken));

        await InsertNativeAsync(connection, transaction, 20, cancellationToken);
        var second = await MaximumAsync(
            connection,
            transaction,
            source,
            first[0],
            maxima,
            advances,
            cancellationToken);

        batches.Add(
            await BoundedAsync(
                connection,
                transaction,
                source,
                first[0],
                second[0],
                1,
                cancellationToken));

        _ = await MaximumAsync(
            connection,
            transaction,
            source,
            second[0],
            maxima,
            advances,
            cancellationToken);

        await InsertNativeAsync(connection, transaction, 30, cancellationToken);
        var fresh = await MaximumAsync(
            connection,
            transaction,
            source,
            null,
            maxima,
            advances,
            cancellationToken);

        batches.Add(
            await BoundedAsync(
                connection,
                transaction,
                source,
                null,
                fresh[0],
                64,
                cancellationToken));

        var outsideOwnRows = await ScalarNativeAsync(
            other,
            null,
            "SELECT COUNT(*) FROM `SourceControlEdges` WHERE `Tenant` = 'ALPHA' AND `Id` IN (20,30)",
            cancellationToken);

        const string windowUpdate = """
            UPDATE `SourceControlWindows` SET `End` = DATE_ADD(`End`, INTERVAL 1 SECOND)
            WHERE `Tenant` = 'BETA' AND `StorageId` = 22
            """;

        const string parentUpdate = """
            UPDATE `SourceControlEdges` SET `From` = 2
            WHERE `Tenant` = 'BETA' AND `Id` = 10
            """;

        var windowAttempt = await ObserveNativeUpdateAsync(
            observer,
            other,
            connection,
            windowUpdate,
            cancellationToken);

        var parentAttempt = await ObserveNativeUpdateAsync(
            observer,
            other,
            connection,
            parentUpdate,
            cancellationToken);

        await ExecuteNativeAsync(connection, transaction, "SAVEPOINT `native_parent_control_alive`", cancellationToken);

        await ExecuteNativeAsync(
            connection,
            transaction,
            "RELEASE SAVEPOINT `native_parent_control_alive`",
            cancellationToken);

        var activeConnection = transaction.Connection;
        await transaction.RollbackAsync(cancellationToken);
        var windowAfter = await ExecuteNativeAsync(other, null, windowUpdate, cancellationToken);
        var parentAfter = await ExecuteNativeAsync(other, null, parentUpdate, cancellationToken);

        _output.WriteLine(
            "Plain native parent control: "
            + JsonSerializer.Serialize(
                new
                {
                    Target = database.Target.Alias,
                    connection.ServerVersion,
                    Isolation = isolation,
                    Window = new
                    {
                        windowAttempt.Wait,
                        Error = (windowAttempt.Failure as MySqlException)?.Number,
                        BeforeRelease = windowAttempt.Affected,
                    },
                    Parent = new
                    {
                        parentAttempt.Wait,
                        Error = (parentAttempt.Failure as MySqlException)?.Number,
                        BeforeRelease = parentAttempt.Affected,
                    },
                    WindowAfterRelease = windowAfter,
                    ParentAfterRelease = parentAfter,
                }));

        // Assert
        Assert.Equal("REPEATABLE-READ", Assert.IsType<string>(isolation));
        Assert.Equal(0L, Convert.ToInt64(outsideOwnRows, CultureInfo.InvariantCulture));
        Assert.Same(connection, activeConnection);
        Assert.Equal(1, guardRows);
        Assert.Equal(
            s_expectedLong10L20L20L30L,
            maxima.Select(rows => Assert.Single(rows)
                .Id));

        Assert.Equal(s_expectedBoolTrueTrueFalseTrue, advances);
        Assert.Equal(
            s_expectedLong10L,
            batches[0]
                .Select(row => row.Id));

        Assert.Equal(
            s_expectedLong20L,
            batches[1]
                .Select(row => row.Id));

        Assert.Equal(
            s_expectedLong10L20L30L,
            batches[2]
                .Select(row => row.Id));

        Assert.All(
            maxima
                .Concat(batches)
                .SelectMany(rows => rows),
            row => Assert.Equal("ALPHA", row.Tenant));

        if (windowAttempt.Failure is null)
        {
            Assert.Null(windowAttempt.Wait);
            Assert.Equal(1, windowAttempt.Affected);
        }
        else
        {
            AssertForeignParentWait(windowAttempt.Affected, windowAttempt.Failure, windowAttempt.Wait, shared: true);
        }

        if (database.Target.IsMariaDb)
        {
            Assert.Null(windowAttempt.Failure);
            Assert.Null(parentAttempt.Failure);
            Assert.Null(parentAttempt.Wait);
            Assert.Equal(1, parentAttempt.Affected);
        }
        else
        {
            AssertForeignParentWait(parentAttempt.Affected, parentAttempt.Failure, parentAttempt.Wait, shared: false);
        }

        Assert.Equal(1, windowAfter);
        Assert.Equal(1, parentAfter);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Empty(competitor.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task<(int? Affected, Exception? Failure, WriterLockWaitObservation? Wait)>
        ObserveNativeUpdateAsync(
            WriterReadBasisContext observer,
            MySqlConnection other,
            MySqlConnection connection,
            string sql,
            CancellationToken cancellationToken
        )
    {
        await using var command = other.CreateCommand();
        command.CommandText = sql;
        var pending = command.ExecuteNonQueryAsync(cancellationToken);
        WriterLockWaitObservation? wait = null;
        int? affected = null;

        while (!pending.IsCompleted)
        {
            wait = await WriterReadBasisFixture.ReadLockWaitAsync(
                observer,
                other.ServerThread,
                connection.ServerThread,
                cancellationToken);

            if (wait is not null)
            {
                break;
            }
        }

        var failure = await Record.ExceptionAsync(async () => { affected = await pending; });

        return (affected, failure, wait);
    }

    private static Task<int> InsertNativeAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        long id,
        CancellationToken cancellationToken
    ) => ExecuteNativeAsync(
        connection,
        transaction,
        $$"""
        INSERT INTO `SourceControlEdges` (`Tenant`,`Id`,`From`,`To`)
        VALUES ('ALPHA',{{id.ToString(CultureInfo.InvariantCulture)}},1,2)
        """,
        cancellationToken);

    private static async Task<int> ExecuteNativeAsync(
        MySqlConnection owner,
        MySqlTransaction? unit,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = owner.CreateCommand();
        command.Transaction = unit;
        command.CommandText = sql;

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<object?> ScalarNativeAsync(
        MySqlConnection owner,
        MySqlTransaction? unit,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = owner.CreateCommand();
        command.Transaction = unit;
        command.CommandText = sql;

        return await command.ExecuteScalarAsync(cancellationToken);
    }

    private static MySqlCommand ParentCommand(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string sql,
        (string Tenant, long Id)? after = null,
        (string Tenant, long Id)? upper = null
    )
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.Add(new MySqlParameter("@guard0", MySqlDbType.VarChar) { Value = "ALPHA" });

        if (after is { } previous)
        {
            command.Parameters.Add(new MySqlParameter("@after1", MySqlDbType.VarChar) { Value = previous.Tenant });
            command.Parameters.Add(new MySqlParameter("@after2", MySqlDbType.Int64) { Value = previous.Id });
        }

        if (upper is { } last)
        {
            var start = after is null
                ? "1"
                : "3";

            var end = after is null
                ? "2"
                : "4";

            command.Parameters.Add(
                new MySqlParameter($$"""@upper{{start}}""", MySqlDbType.VarChar)
                {
                    Value = last.Tenant,
                });

            command.Parameters.Add(
                new MySqlParameter(
                    $$"""
                    @upper{{end}}
                    """,
                    MySqlDbType.Int64) { Value = last.Id });
        }

        return command;
    }

    private static async Task<(string Tenant, long Id)[]> MaximumAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string source,
        (string Tenant, long Id)? after,
        List<(string Tenant, long Id)[]> maxima,
        List<bool> advances,
        CancellationToken cancellationToken
    )
    {
        var advance = after is null
            ? "TRUE"
            : """((`maximum`.`Tenant` > @after1) OR (`maximum`.`Tenant` = @after1 AND `maximum`.`Id` > @after2))""";

        var sql = $$"""
            SELECT `maximum`.*, (CASE WHEN {{advance}} THEN TRUE ELSE FALSE END) AS __doka_advance
            FROM ({{source}}
            ORDER BY `p`.`Tenant` DESC, `p`.`Id` DESC LIMIT 1 FOR UPDATE) AS `maximum`
            """;

        await using var command = ParentCommand(connection, transaction, sql, after);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<(string Tenant, long Id)> rows = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add((reader.GetString(0), reader.GetInt64(1)));
            advances.Add(reader.GetBoolean(4));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        var result = rows.ToArray();
        maxima.Add(result);

        return result;
    }

    private static async Task<(string Tenant, long Id)[]> BoundedAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string source,
        (string Tenant, long Id)? after,
        (string Tenant, long Id) upper,
        int maximum,
        CancellationToken cancellationToken
    )
    {
        var selected = $$"""
            {{source}}{{(after is null
                ? string.Empty
                : """ AND ((`p`.`Tenant` > @after1) OR (`p`.`Tenant` = @after1 AND `p`.`Id` > @after2))""")}}
            """;

        var tenant = after is null
            ? "@upper1"
            : "@upper3";

        var id = after is null
            ? "@upper2"
            : "@upper4";

        var limit = maximum.ToString(CultureInfo.InvariantCulture);
        var strict = $$"""
            {{selected}} AND ((`p`.`Tenant` < {{tenant}}) OR (`p`.`Tenant` = {{tenant}} AND `p`.`Id` <
            {{id}}))
            ORDER BY `p`.`Tenant`, `p`.`Id` LIMIT {{limit}} FOR UPDATE
            """;

        var point = $$"""{{selected}} AND (`p`.`Tenant` = {{tenant}} AND `p`.`Id` = {{id}}) FOR UPDATE""";
        var sql = $$"""
            SELECT `bounded`.*
            FROM (({{strict}})
            UNION ALL ({{point}})) AS `bounded`
            ORDER BY `bounded`.`Tenant`, `bounded`.`Id` LIMIT {{limit}}
            """;

        await using var command = ParentCommand(connection, transaction, sql, after, upper);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<(string Tenant, long Id)> rows = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add((reader.GetString(0), reader.GetInt64(1)));
        }

        return rows.ToArray();
    }
}
