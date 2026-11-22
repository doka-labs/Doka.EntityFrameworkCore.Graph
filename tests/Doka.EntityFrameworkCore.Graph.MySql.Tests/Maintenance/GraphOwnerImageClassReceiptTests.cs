namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Probes comparison-class receipts without granting input-domain or Graph population authority.</summary>
public sealed class GraphOwnerImageClassReceiptTests
{
    private const string UpsertSql = """
        INSERT INTO `InputClasses` (`Sequence`,`Input`)
        VALUES (@attempt,@input) ON DUPLICATE KEY UPDATE `Sequence`=`Sequence` RETURNING
        `Sequence`,@attempt,(`Input` <=> @input),HEX(`Input`),HEX(@input)
        """;

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphOwnerImageClassReceiptTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses every selected original native MariaDB profile.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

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

        var expectedClasses = new long[]
        {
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
        };

        var receipts = new List<object>();
        var created = new List<string>();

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

    /// <summary>Qualifies missing native RETURNING against a genuine bounded MySQL two-command reference.</summary>
    private async Task AssertMySqlReturningRejectionAsync(
        NativeContext context,
        MySqlConnection connection,
        CancellationToken cancellationToken
    )
    {
        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var transaction = Assert.IsType<MySqlTransaction>(host.GetDbTransaction());
        await ExecuteAsync(
            connection,
            transaction,
            """
            CREATE TEMPORARY TABLE `MySqlClassReference` (`Sequence` BIGINT NOT NULL PRIMARY KEY,`Input`
            VARCHAR(96) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,UNIQUE KEY `InputIdentity`
            (`Input`)) ENGINE=InnoDB
            """,
            [],
            cancellationToken);

        try
        {
            var rejected = await Record.ExceptionAsync(() => RowsAsync(
                connection,
                transaction,
                """
                INSERT INTO `MySqlClassReference` (`Sequence`,`Input`)
                VALUES (@attempt,@input) ON DUPLICATE KEY UPDATE `Sequence`=`Sequence` RETURNING `Sequence`
                """,
                [Number("attempt", 777), Input(Capture("not-inserted"))],
                cancellationToken));

            string?[] values = ["Alpha", "alpha", null, null, "ss", "\u00df"];
            var actual = new List<long>();

            for (var index = 0; index < values.Length; index++)
            {
                var attempt = index + 1L;
                await ExecuteAsync(
                    connection,
                    transaction,
                    """
                    INSERT INTO `MySqlClassReference` (`Sequence`,`Input`)
                    VALUES (@attempt,@input) ON DUPLICATE KEY UPDATE `Sequence`=`Sequence`
                    """,
                    [Number("attempt", attempt), Input(Capture(values[index]))],
                    cancellationToken);

                var row = Assert.Single(
                    await RowsAsync(
                        connection,
                        transaction,
                        values[index] is null
                            ? "SELECT `Sequence` FROM `MySqlClassReference` WHERE `Sequence`=@attempt"
                            : "SELECT `Sequence` FROM `MySqlClassReference` WHERE `Input` <=> @input",
                        values[index] is null
                            ? [Number("attempt", attempt)]
                            : [Input(Capture(values[index]))],
                        cancellationToken));

                actual.Add(Convert.ToInt64(row[0], CultureInfo.InvariantCulture));
            }

            var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);
            Assert.Equal(
                1064,
                Assert.IsType<MySqlException>(rejected)
                    .Number);

            Assert.Equal(
                new long[]
                {
                    1,
                    1,
                    3,
                    4,
                    5,
                    5,
                },
                actual);

            Assert.True(active);
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        candidate = "upsert-returning-class",
                        qualification = "native-rejected",
                        error = 1064,
                        reference = "bounded-two-command-native",
                        actual,
                        active,
                    }));
        }
        finally
        {
            await ExecuteAsync(
                connection,
                transaction,
                "DROP TEMPORARY TABLE `MySqlClassReference`",
                [],
                CancellationToken.None);
        }
    }

    private static MySqlGraphNativeParameter Capture(
        string? value
    ) => MySqlGraphNativeParameter.CaptureNative(
        new MySqlParameter(
            "@input",
            MySqlDbType.VarChar)
        {
            Value = value is null
                ? DBNull.Value
                : value,
            Size = 96,
            IsNullable = true,
        });

    private static MySqlParameter Input(
        MySqlGraphNativeParameter captured
    ) => captured.CreateNativeParameter();

    private static MySqlParameter Number(
        string name,
        long value
    ) => new($$"""@{{name}}""", MySqlDbType.Int64) { Value = value };

    private static async Task ExecuteAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        IReadOnlyList<MySqlParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;

        // WHY: Bind the prepared native parameters in their declared order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
        {
            var parameter = parameters[parameterIndex];
            command.Parameters.Add(parameter);
        }

        await command.PrepareAsync(cancellationToken);
        Assert.True(command.IsPrepared);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<List<object?[]>> RowsAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string sql,
        IReadOnlyList<MySqlParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;

        // WHY: Bind the prepared native parameters in their declared order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
        {
            var parameter = parameters[parameterIndex];
            command.Parameters.Add(parameter);
        }

        await command.PrepareAsync(cancellationToken);
        Assert.True(command.IsPrepared);
        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        var result = new List<object?[]>();
        while (await native.ReadAsync(cancellationToken))
        {
            var row = new object?[native.FieldCount];
            for (var index = 0; index < row.Length; index++)
            {
                row[index] = native.IsDBNull(index)
                    ? null
                    : native.GetValue(index);
            }

            result.Add(row);
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return result;
    }
}
