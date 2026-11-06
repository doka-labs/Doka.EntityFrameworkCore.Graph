namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Tests native stage hazards separately from Graph pages and schema-capability acceptance.</summary>
public sealed class GraphNativeInstalledStageOracleTests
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

    /// <summary>Tests changed represented values despite unchanged domain facts and native affected counts.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task TriggerRewriteSurvivesColumnIndexFKChecksAndNativeAffectedCount(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var administrator = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        await ExecuteAsync(
            administrator,
            "CREATE TABLE `OriginalSource` (`Id` BIGINT NOT NULL PRIMARY KEY,"
            + "`Value` VARCHAR(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL) ENGINE=InnoDB",
            cancellationToken);

        await ExecuteAsync(
            administrator,
            "CREATE TABLE `ObservedOwner` (`OperationId` BINARY(16) NOT NULL PRIMARY KEY)"
            + " ENGINE=InnoDB",
            cancellationToken);

        await ExecuteAsync(
            administrator,
            "CREATE TABLE `ObservedStage` (`OperationId` BINARY(16) NOT NULL,"
            + "`Sequence` BIGINT NOT NULL,`SourceId` BIGINT NOT NULL,"
            + "`Value` VARCHAR(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,"
            + "PRIMARY KEY (`OperationId`,`Sequence`),KEY `Source` (`SourceId`),KEY `Canonical` (`Value`),"
            + "CONSTRAINT `OwnerFK` FOREIGN KEY (`OperationId`) REFERENCES `ObservedOwner` (`OperationId`)"
            + " ON DELETE CASCADE) ENGINE=InnoDB ROW_FORMAT=DYNAMIC",
            cancellationToken);

        await ExecuteAsync(
            administrator,
            "INSERT INTO `OriginalSource` (`Id`,`Value`) VALUES (1,'Alpha')",
            cancellationToken);

        var before = await SnapshotAsync(administrator, database.Target.IsMariaDb, cancellationToken);
        await ExecuteAsync(
            administrator,
            "CREATE TRIGGER `RewriteObservedValue` BEFORE INSERT ON `ObservedStage` "
            + "FOR EACH ROW SET NEW.`Value`=LOWER(NEW.`Value`)",
            cancellationToken);

        var after = await SnapshotAsync(administrator, database.Target.IsMariaDb, cancellationToken);
        await using var account = await RestrictedAccount.CreateAsync(administrator, database.Name, cancellationToken);
        await using var connection = new MySqlConnection(account.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await ExecuteAsync(
            connection,
            "INSERT INTO `ObservedOwner` (`OperationId`) VALUES "
            + "(X'00112233445566778899AABBCCDDEEFF')",
            cancellationToken,
            transaction);

        var visibility = await ScalarAsync(
            connection,
            "SELECT COUNT(*) FROM information_schema.TRIGGERS "
            + "WHERE TRIGGER_SCHEMA=DATABASE() AND EVENT_OBJECT_TABLE='ObservedStage'",
            cancellationToken,
            transaction);

        int inserted;

        // Act
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO `ObservedStage` (`OperationId`,`Sequence`,`SourceId`,`Value`) "
                + "SELECT X'00112233445566778899AABBCCDDEEFF',1,s.`Id`,s.`Value` FROM `OriginalSource` AS s "
                + "WHERE s.`Id`=1";

            inserted = await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT s.`Value` <=> t.`Value`,BINARY s.`Value` <=> BINARY t.`Value`,"
                + "HEX(s.`Value`),HEX(t.`Value`),t.`Sequence`,CONNECTION_ID() "
                + "FROM `OriginalSource` AS s INNER JOIN `ObservedStage` AS t ON t.`SourceId`=s.`Id` "
                + "WHERE t.`OperationId`=X'00112233445566778899AABBCCDDEEFF'";

            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.True(await native.ReadAsync(cancellationToken));
            Assert.True(native.GetBoolean(0));
            Assert.False(native.GetBoolean(1));
            Assert.Equal("416C706861", native.GetString(2));
            Assert.Equal("616C706861", native.GetString(3));
            Assert.Equal(1, native.GetInt64(4));
            Assert.Equal(connection.ServerThread, native.GetInt64(5));
            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        Assert.True(await MySqlTestSessionFacts.ReadTransactionActiveAsync(connection, transaction, cancellationToken));
        var grants = await ReadGrantsAsync(connection, transaction, cancellationToken);
        var visibleTriggers = Convert.ToInt64(visibility, CultureInfo.InvariantCulture);
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    metadataUnchanged = before == after,
                    inserted,
                    visibleTriggers,
                    grants,
                    nativeCollationEquality = true,
                    exactRepresentationEquality = false,
                }));

        // Assert
        Assert.Equal(before, after);
        Assert.InRange(visibleTriggers, 0L, 1L);
        Assert.DoesNotContain(grants, grant => grant.Privilege == "TRIGGER");
        Assert.Contains(
            grants,
            grant => grant.Table == "OriginalSource"
                && grant.Column == "Value"
                && grant.Privilege == "SELECT");

        Assert.Equal(1, inserted);
        Assert.Same(connection, transaction.Connection);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Two absent operation ranges can block distinct actual claims in the same empty owner gap.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task DistinctOperationClaimsAfterSharedEmptyGapPreparationCanDeadlock(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var clock = TestExecutionPolicy.CreateWatchdog(cancellationToken);
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        var transport = new MySqlConnectionStringBuilder(
            context.Database.GetDbConnection()
                .ConnectionString) { Pooling = false };

        await context.Database.OpenConnectionAsync(cancellationToken);
        var administrator = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        await ExecuteAsync(
            administrator,
            "CREATE TABLE `GapOwner` (`OperationId` BINARY(16) NOT NULL PRIMARY KEY)"
            + " ENGINE=InnoDB",
            cancellationToken);

        foreach (var rows in new[] { "GapRowsA", "GapRowsB" })
        {
            await ExecuteAsync(
                administrator,
                "CREATE TABLE `"
                + rows
                + "` (`OperationId` BINARY(16) NOT NULL,"
                + "`Sequence` BIGINT NOT NULL,PRIMARY KEY (`OperationId`,`Sequence`),FOREIGN KEY (`OperationId`) "
                + "REFERENCES `GapOwner` (`OperationId`) ON DELETE CASCADE) ENGINE=InnoDB",
                cancellationToken);
        }

        Assert.Equal(
            1L,
            Convert.ToInt64(
                await ScalarAsync(
                    administrator,
                    "SELECT @@innodb_deadlock_detect",
                    cancellationToken),
                CultureInfo.InvariantCulture));

        await using var first = new MySqlConnection(transport.ConnectionString);
        await using var second = new MySqlConnection(transport.ConnectionString);
        await first.OpenAsync(clock.Token);
        await second.OpenAsync(clock.Token);
        await using var firstTransaction = await first.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            clock.Token);

        await using var secondTransaction = await second.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            clock.Token);

        var firstKey = "00000000000000000000000000000001";
        var secondKey = "00000000000000000000000000000002";
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Task.WhenAll(
            PrepareGapAsync(first, firstTransaction, "GapRowsA", firstKey, clock.Token),
            PrepareGapAsync(second, secondTransaction, "GapRowsB", secondKey, clock.Token));

        // Act
        var firstClaim = ClaimAsync(first, firstTransaction, firstKey, release.Task, clock.Token);
        var secondClaim = ClaimAsync(second, secondTransaction, secondKey, release.Task, clock.Token);
        release.SetResult();
        var claims = await Task.WhenAll(firstClaim, secondClaim);
        var count = await ScalarAsync(administrator, "SELECT COUNT(*) FROM `GapOwner`", cancellationToken);

        // Assert
        Assert.Single(claims, claim => claim.Inserted == 1 && claim.Primary is null);
        var rejected = Assert.Single(claims, claim => claim.Primary is not null);
        Assert.Equal(
            1213,
            Assert.IsType<MySqlException>(rejected.Primary)
                .Number);

        Assert.All(claims, claim => Assert.Null(claim.Cleanup));
        Assert.Equal(1L, Convert.ToInt64(count, CultureInfo.InvariantCulture));
        _output.WriteLine(
            JsonSerializer.Serialize(
                claims.Select(claim => new
                {
                    claim.Inserted,
                    error = (claim.Primary as MySqlException)?.Number,
                    cleanup = claim.Cleanup?.GetType()
                        .Name,
                })));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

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
            command.CommandText = "SELECT `OperationId` FROM `"
                + table
                + "` FORCE INDEX (`PRIMARY`) "
                + "WHERE `OperationId`=X'"
                + key
                + "' ORDER BY `OperationId` FOR UPDATE";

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
            command.CommandText = "INSERT INTO `GapOwner` (`OperationId`) VALUES (X'" + key + "')";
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
        var snapshots = new List<object?[]>();
        foreach (var sql in new[]
            {
                "SELECT COLUMN_NAME,COLUMN_TYPE,IS_NULLABLE,CHARACTER_SET_NAME,COLLATION_NAME,"
                + "CHARACTER_MAXIMUM_LENGTH,NUMERIC_PRECISION,NUMERIC_SCALE,DATETIME_PRECISION,"
                + "COLUMN_DEFAULT,EXTRA,GENERATION_EXPRESSION FROM information_schema.COLUMNS "
                + "WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='ObservedStage' ORDER BY ORDINAL_POSITION",
                "SELECT INDEX_NAME,SEQ_IN_INDEX,COLUMN_NAME,SUB_PART,NON_UNIQUE,INDEX_TYPE,COLLATION,"
                + (maria
                    ? "IGNORED "
                    : "IS_VISIBLE,EXPRESSION ")
                + "FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='ObservedStage' "
                + "ORDER BY INDEX_NAME,SEQ_IN_INDEX",
                "SELECT k.CONSTRAINT_NAME,k.ORDINAL_POSITION,k.COLUMN_NAME,k.REFERENCED_TABLE_SCHEMA,"
                + "k.REFERENCED_TABLE_NAME,k.REFERENCED_COLUMN_NAME,r.UPDATE_RULE,r.DELETE_RULE,r.MATCH_OPTION "
                + "FROM information_schema.KEY_COLUMN_USAGE AS k JOIN information_schema.REFERENTIAL_CONSTRAINTS AS r "
                + "ON r.CONSTRAINT_SCHEMA=k.CONSTRAINT_SCHEMA AND r.TABLE_NAME=k.TABLE_NAME "
                + "AND r.CONSTRAINT_NAME=k.CONSTRAINT_NAME WHERE k.TABLE_SCHEMA=DATABASE() "
                + "AND k.TABLE_NAME='ObservedStage' AND k.REFERENCED_TABLE_NAME IS NOT NULL "
                + "ORDER BY k.CONSTRAINT_NAME,k.ORDINAL_POSITION",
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
        command.CommandText = "SELECT TABLE_NAME,'' AS COLUMN_NAME,PRIVILEGE_TYPE "
            + "FROM information_schema.TABLE_PRIVILEGES WHERE TABLE_SCHEMA=DATABASE() UNION ALL "
            + "SELECT TABLE_NAME,COLUMN_NAME,PRIVILEGE_TYPE FROM information_schema.COLUMN_PRIVILEGES "
            + "WHERE TABLE_SCHEMA=DATABASE() UNION ALL SELECT '<global>','',PRIVILEGE_TYPE "
            + "FROM information_schema.USER_PRIVILEGES ORDER BY 1,2,3";

        var grants = new List<Grant>();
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

    private sealed class RestrictedAccount
        : IAsyncDisposable
    {
        private readonly string _account;
        private readonly MySqlConnection _administrator;

        public RestrictedAccount(
            MySqlConnection administrator,
            string account,
            string connectionString
        )
        {
            _administrator = administrator;
            _account = account;
            ConnectionString = connectionString;
        }

        internal string ConnectionString { get; }

        public async ValueTask DisposeAsync()
        {
            await using var command = _administrator.CreateCommand();
            command.CommandText = "DROP USER " + _account;
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        internal static async Task<RestrictedAccount> CreateAsync(
            MySqlConnection administrator,
            string database,
            CancellationToken cancellationToken
        )
        {
            var name = GraphFixtureIdentifier.AccountName("stage_probe");
            var password = Guid
                .NewGuid()
                .ToString("N");

            var account = "'" + name + "'@'%'";
            await using var command = administrator.CreateCommand();
            command.CommandText = "CREATE USER " + account + " IDENTIFIED BY @password";
            command.Parameters.Add(new MySqlParameter("@password", password));
            await command.ExecuteNonQueryAsync(cancellationToken);
            try
            {
                command.Parameters.Clear();
                command.CommandText = "GRANT SELECT (`Id`,`Value`) ON `"
                    + database
                    + "`.`OriginalSource` TO "
                    + account;

                await command.ExecuteNonQueryAsync(cancellationToken);
                foreach (var table in new[] { "ObservedOwner", "ObservedStage" })
                {
                    command.CommandText = "GRANT SELECT,INSERT,DELETE ON `"
                        + database
                        + "`.`"
                        + table
                        + "` TO "
                        + account;

                    await command.ExecuteNonQueryAsync(cancellationToken);
                }

                var transport = new MySqlConnectionStringBuilder(administrator.ConnectionString)
                {
                    UserID = name,
                    Password = password,
                    Pooling = false,
                };

                return new RestrictedAccount(administrator, account, transport.ConnectionString);
            }
            catch (Exception primary)
            {
                command.Parameters.Clear();
                command.CommandText = "DROP USER " + account;
                var cleanup = await Record.ExceptionAsync(async () =>
                    await command.ExecuteNonQueryAsync(CancellationToken.None));

                if (cleanup is not null)
                {
                    throw new AggregateException(primary, cleanup);
                }

                throw;
            }
        }
    }
}
