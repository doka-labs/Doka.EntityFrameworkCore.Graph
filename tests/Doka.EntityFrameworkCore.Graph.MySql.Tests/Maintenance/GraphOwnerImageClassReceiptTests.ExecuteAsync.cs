namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphOwnerImageClassReceiptTests
{
    /// <summary>Returns inserted and existing class identities while retaining every parent association.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_UpsertReturningClass_KeepsNativeInputAgreementAndCompleteAssociations(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateEmptyDatabaseAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var connection = Assert.IsType<MySqlConnection>(context.Database.GetDbConnection());
        if (!MySqlTestSessionFacts.IsMariaDb(context))
        {
            await AssertMySqlReturningRejectionAsync(context, connection, cancellationToken);

            return;
        }

        await ExecuteAsync(
            connection,
            null,
            """
            CREATE TABLE `ClassChildren` (`Scope` BIGINT NOT NULL,`Id` BIGINT NOT NULL,`Owner` VARCHAR(96)
            CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,PRIMARY KEY (`Scope`,`Id`),KEY
            `OwnerLookup` (`Owner`)) ENGINE=InnoDB
            """,
            [],
            cancellationToken);

        var attemptedRows = 0;
        foreach (var (id, value) in new (long Id, string? Value)[] { (1, "ALPHA"), (2, "Beta"), (3, "ss"), (4, null) })
        {
            await ExecuteAsync(
                connection,
                null,
                "INSERT INTO `ClassChildren` (`Scope`,`Id`,`Owner`) VALUES (7,@id,@input)",
                [Number("id", id), Input(Capture(value))],
                cancellationToken);

            attemptedRows++;
        }

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var transaction = Assert.IsType<MySqlTransaction>(host.GetDbTransaction());
        var runtime = Assert.Single(
            await RowsAsync(
                connection,
                transaction,
                "SELECT VERSION(),@@sql_mode,@@old_mode,@@max_sort_length,@@in_transaction,CONNECTION_ID()",
                [],
                cancellationToken));

        var boundary = Convert.ToInt32(runtime[3], CultureInfo.InvariantCulture);
        Assert.True(boundary > 0);
        var longPrefix = new string('q', checked(boundary + 32));
        var values = new[]
        {
            "Alpha",
            "alpha",
            "Beta",
            "beta",
            null,
            null,
            "ss",
            "\u00df",
            longPrefix + "A",
            longPrefix + "B",
            longPrefix + "A",
            "pad",
            "pad ",
            "nul\0tail",
            "nul\0tail",
        };

        long[] expectedClasses =
        [
            1,
            1,
            3,
            3,
            5,
            6,
            7,
            7,
            9,
            10,
            9,
            12,
            12,
            14,
            14,
        ];

        List<object> receipts = [];
        List<string> created = [];

        // Act
        try
        {
            await ExecuteAsync(
                connection,
                transaction,
                """
                CREATE TEMPORARY TABLE `InputClasses` (`Sequence` BIGINT NOT NULL PRIMARY KEY,`Input`
                LONGTEXT CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,UNIQUE KEY `InputIdentity`
                (`Input`)) ENGINE=InnoDB
                """,
                [],
                cancellationToken);

            created.Add("InputClasses");
            await ExecuteAsync(
                connection,
                transaction,
                """
                CREATE TEMPORARY TABLE `InputAssociations` (`Parent` BIGINT NOT NULL PRIMARY
                KEY,`Orientation` TINYINT NOT NULL,`ClassSequence` BIGINT NOT NULL,KEY `ClassLookup`
                (`ClassSequence`)) ENGINE=InnoDB
                """,
                [],
                cancellationToken);

            created.Add("InputAssociations");
            var schema = await RowsAsync(
                connection,
                transaction,
                "SHOW CREATE TABLE `InputClasses`",
                [],
                cancellationToken);

            var indexes = await RowsAsync(
                connection,
                transaction,
                "SHOW INDEX FROM `InputClasses`",
                [],
                cancellationToken);

            for (var ordinal = 0; ordinal < values.Length; ordinal++)
            {
                var attempt = ordinal + 1L;
                var captured = Capture(values[ordinal]);
                var receipt = Assert.Single(
                    await RowsAsync(
                        connection,
                        transaction,
                        UpsertSql,
                        [Number("attempt", attempt), Input(captured)],
                        cancellationToken));

                attemptedRows++;
                var warnings = await RowsAsync(connection, transaction, "SHOW WARNINGS", [], cancellationToken);
                Assert.Empty(warnings);
                var sequence = Convert.ToInt64(receipt[0], CultureInfo.InvariantCulture);
                Assert.Equal(expectedClasses[ordinal], sequence);
                Assert.Equal(attempt, Convert.ToInt64(receipt[1], CultureInfo.InvariantCulture));
                Assert.Equal(1L, Convert.ToInt64(receipt[2], CultureInfo.InvariantCulture));
                Assert.Equal(
                    values[ordinal] is { } value
                        ? Convert.ToHexString(Encoding.UTF8.GetBytes(value))
                        : null,
                    receipt[4]);

                await ExecuteAsync(
                    connection,
                    transaction,
                    """
                    INSERT INTO `InputAssociations` (`Parent`,`Orientation`,`ClassSequence`)
                    VALUES (@parent,@orientation,@class)
                    """,
                    [Number("parent", attempt), Number("orientation", ordinal % 2), Number("class", sequence)],
                    cancellationToken);

                attemptedRows++;
                receipts.Add(
                    new
                    {
                        attempt,
                        sequence,
                        targetHex = receipt[3],
                        inputHex = receipt[4],
                    });
            }

            var collision = Assert.Single(
                await RowsAsync(
                    connection,
                    transaction,
                    UpsertSql,
                    [Number("attempt", 1), Input(Capture("different-primary-input"))],
                    cancellationToken));

            attemptedRows++;
            Assert.Empty(await RowsAsync(connection, transaction, "SHOW WARNINGS", [], cancellationToken));
            Assert.Equal(1L, Convert.ToInt64(collision[0], CultureInfo.InvariantCulture));
            Assert.Equal(0L, Convert.ToInt64(collision[2], CultureInfo.InvariantCulture));
            Assert.NotEqual(collision[3], collision[4]);
            var ordinaryDuplicate = await Record.ExceptionAsync(() => ExecuteAsync(
                connection,
                transaction,
                "INSERT INTO `InputClasses` (`Sequence`,`Input`) VALUES (@attempt,@input)",
                [Number("attempt", 17), Input(Capture("Alpha"))],
                cancellationToken));

            attemptedRows++;
            Assert.Equal(
                1062,
                Assert.IsType<MySqlException>(ordinaryDuplicate)
                    .Number);

            var duplicateWarnings = await RowsAsync(connection, transaction, "SHOW WARNINGS", [], cancellationToken);
            Assert.Contains(duplicateWarnings, row => Convert.ToInt32(row[1], CultureInfo.InvariantCulture) == 1062);
            var classes = await RowsAsync(
                connection,
                transaction,
                "SELECT `Sequence`,`Input` IS NULL,HEX(`Input`) FROM `InputClasses` ORDER BY `Sequence`",
                [],
                cancellationToken);

            Assert.Equal(
                new long[]
                {
                    1,
                    3,
                    5,
                    6,
                    7,
                    9,
                    10,
                    12,
                    14,
                },
                classes.Select(row =>
                    Convert.ToInt64(row[0], CultureInfo.InvariantCulture)));

            Assert.Equal(2, classes.Count(row => Convert.ToInt32(row[1], CultureInfo.InvariantCulture) == 1));
            var associationRows = await RowsAsync(
                connection,
                transaction,
                "SELECT `Parent`,`Orientation`,`ClassSequence` FROM `InputAssociations` ORDER BY `Parent`",
                [],
                cancellationToken);

            Assert.Equal(values.Length, associationRows.Count);
            Assert.Equal(
                expectedClasses,
                associationRows.Select(row =>
                    Convert.ToInt64(row[2], CultureInfo.InvariantCulture)));

            var children = await RowsAsync(
                connection,
                transaction,
                """
                SELECT c.`Scope`,c.`Id`
                FROM `InputClasses` d STRAIGHT_JOIN `ClassChildren` c FORCE INDEX (`OwnerLookup`) ON
                c.`Owner`=d.`Input`
                ORDER BY c.`Scope`,c.`Id`
                """,
                [],
                cancellationToken);

            Assert.Equal(
                new long[] { 1, 2, 3 },
                children.Select(row =>
                    Convert.ToInt64(row[1], CultureInfo.InvariantCulture)));

            var associations = await RowsAsync(
                connection,
                transaction,
                """
                SELECT a.`Parent`,c.`Id`
                FROM `InputAssociations` a
                INNER JOIN `InputClasses` d ON d.`Sequence`=a.`ClassSequence`
                INNER JOIN `ClassChildren` c ON c.`Owner`=d.`Input`
                ORDER BY a.`Parent`,c.`Id`
                """,
                [],
                cancellationToken);

            Assert.Equal(
                new long[]
                {
                    1,
                    2,
                    3,
                    4,
                    7,
                    8,
                },
                associations.Select(row =>
                    Convert.ToInt64(row[0], CultureInfo.InvariantCulture)));

            var after = Assert.Single(
                await RowsAsync(
                    connection,
                    transaction,
                    "SELECT @@in_transaction,CONNECTION_ID()",
                    [],
                    cancellationToken));

            Assert.Equal(1L, Convert.ToInt64(after[0], CultureInfo.InvariantCulture));
            Assert.Equal(runtime[5], after[1]);
            Assert.Equal(36, attemptedRows);
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        runtime,
                        schema,
                        indexes,
                        receipts,
                        collision,
                        duplicateWarnings,
                        classes,
                        associationRows,
                        children,
                        associations,
                        attemptedRows,
                    }));
        }
        finally
        {
            for (var index = created.Count - 1; index >= 0; index--)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    $$"""DROP TEMPORARY TABLE `{{created[index]}}`""",
                    [],
                    CancellationToken.None);
            }
        }

        // Assert
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(host, context.Database.CurrentTransaction);
    }
}
