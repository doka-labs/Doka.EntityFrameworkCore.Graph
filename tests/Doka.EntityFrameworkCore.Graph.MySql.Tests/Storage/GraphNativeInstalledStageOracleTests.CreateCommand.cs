namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeInstalledStageOracleTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Tests changed represented values despite unchanged domain facts and native affected counts.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task CreateCommand_TriggerRewrite_SurvivesColumnIndexFkChecksAndNativeAffectedCount(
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
            """
            CREATE TABLE `OriginalSource` (`Id` BIGINT NOT NULL PRIMARY KEY,`Value` VARCHAR(32) CHARACTER
            SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL) ENGINE=InnoDB
            """,
            cancellationToken);

        await ExecuteAsync(
            administrator,
            """CREATE TABLE `ObservedOwner` (`OperationId` BINARY(16) NOT NULL PRIMARY KEY) ENGINE=InnoDB""",
            cancellationToken);

        await ExecuteAsync(
            administrator,
            """
            CREATE TABLE `ObservedStage` (`OperationId` BINARY(16) NOT NULL,`Sequence` BIGINT NOT NULL,
            `SourceId` BIGINT NOT NULL,`Value` VARCHAR(32) CHARACTER
            SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT NULL,PRIMARY KEY (`OperationId`,`Sequence`),KEY
            `Source` (`SourceId`),KEY `Canonical` (`Value`),CONSTRAINT `OwnerFK` FOREIGN KEY (`OperationId`)
            REFERENCES `ObservedOwner` (`OperationId`) ON DELETE CASCADE) ENGINE=InnoDB ROW_FORMAT=DYNAMIC
            """,
            cancellationToken);

        await ExecuteAsync(
            administrator,
            "INSERT INTO `OriginalSource` (`Id`,`Value`) VALUES (1,'Alpha')",
            cancellationToken);

        var before = await SnapshotAsync(administrator, database.Target.IsMariaDb, cancellationToken);
        await ExecuteAsync(
            administrator,
            """
            CREATE TRIGGER `RewriteObservedValue` BEFORE INSERT ON `ObservedStage` FOR EACH ROW
            SET NEW.`Value`=LOWER(NEW.`Value`)
            """,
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
            """INSERT INTO `ObservedOwner` (`OperationId`) VALUES (X'00112233445566778899AABBCCDDEEFF')""",
            cancellationToken,
            transaction);

        var visibility = await ScalarAsync(
            connection,
            """
            SELECT COUNT(*) FROM information_schema.TRIGGERS
            WHERE TRIGGER_SCHEMA=DATABASE() AND EVENT_OBJECT_TABLE='ObservedStage'
            """,
            cancellationToken,
            transaction);

        int inserted;

        // Act
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
            INSERT INTO `ObservedStage` (`OperationId`,`Sequence`,`SourceId`,`Value`) SELECT
            X'00112233445566778899AABBCCDDEEFF',1,s.`Id`,s.`Value` FROM `OriginalSource` AS s WHERE s.`Id`=1
            """;

            inserted = await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
            SELECT s.`Value` <=> t.`Value`,BINARY s.`Value` <=> BINARY t.`Value`,HEX(s.`Value`),
            HEX(t.`Value`),t.`Sequence`,CONNECTION_ID() FROM `OriginalSource` AS s INNER
            JOIN `ObservedStage` AS t ON t.`SourceId`=s.`Id`
            WHERE t.`OperationId`=X'00112233445566778899AABBCCDDEEFF'
            """;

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
        Assert.Contains(grants, grant => grant is { Table: "OriginalSource", Column: "Value", Privilege: "SELECT" });

        Assert.Equal(1, inserted);
        Assert.Same(connection, transaction.Connection);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
