namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeTemporaryDomainAlternativeTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Reports absent native defaults while complete explicit native copy supplies every field.</summary>
    [Theory]
    [MemberData(nameof(LiteralModes))]
    public async Task CreateCommand_RequiredEnumNo_DefaultRecipePreservesCompleteExplicitCopyAndTransaction(
        string target,
        bool noBackslashEscapes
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

        await using var administrator = database.CreateContext();
        await administrator.Database.OpenConnectionAsync(cancellationToken);
        await using var account = await TemporaryAccount.CreateAsync(administrator, database.Name, cancellationToken);

        // WHY: This oracle needs actual default metadata. MySQL's restricted SHOW filtering is a
        // separate negative boundary; no extra Graph-consumer privilege is inferred from this test.
        await using var producer = database.CreateContext();
        await using var connection = new MySqlConnection(
            database.Target.IsMariaDb
                ? account.ConnectionString
                : producer.Database.GetDbConnection()
                    .ConnectionString);

        await connection.OpenAsync(cancellationToken);
        await SetModeAsync(connection, noBackslashEscapes, cancellationToken);
        var members = new[] { "\U0001F642", "chosen\\value", "quote'value" };
        var value = $$"""
            ENUM({{string.Join(",", members.Select(HexLiteral))}}) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT
            NULL
            """;

        var columns = $$"""
            `OperationId` BINARY(16) NOT NULL,`Sequence` BIGINT NOT NULL,`Value` {{value}},PRIMARY KEY
            (`OperationId`,`Sequence`)
            """;

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(
            connection,
            $$"""CREATE TEMPORARY TABLE `Original` ({{columns}}) ENGINE=InnoDB""",
            cancellationToken,
            transaction);

        await ExecuteAsync(
            connection,
            $$"""CREATE TEMPORARY TABLE `Copied` ({{columns}}) ENGINE=InnoDB""",
            cancellationToken,
            transaction);

        await ExecuteAsync(
            connection,
            """
            INSERT INTO `Original` (`OperationId`,`Sequence`,`Value`)
            VALUES (X'00112233445566778899AABBCCDDEEFF',1,2),(X'00112233445566778899AABBCCDDEEFF',2,3)
            """,
            cancellationToken,
            transaction);

        await MySqlTestSessionFacts.RequireInertTemporaryDeclarationAsync(
            connection,
            transaction,
            "Copied",
            cancellationToken);

        List<string> actual = [];
        int inserted;

        // Act
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
            INSERT INTO `Copied` (`OperationId`,`Sequence`,`Value`)
            SELECT `OperationId`,`Sequence`,`Value`
            FROM `Original`
            ORDER BY `Sequence`
            """;

            inserted = await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
            SELECT `Sequence`,`Value` ^ 0,HEX(CONVERT(`Value` USING utf8mb4))
            FROM `Copied`
            ORDER BY `Sequence`
            """;

            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            for (var index = 0; index < 2; index++)
            {
                Assert.True(await native.ReadAsync(cancellationToken));
                Assert.Equal(index + 1, native.GetInt64(0));
                Assert.Equal(index + 2, native.GetInt64(1));
                actual.Add(new UTF8Encoding(false, true).GetString(Convert.FromHexString(native.GetString(2))));
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SHOW FULL COLUMNS FROM `Copied` WHERE Field='Value'";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.True(await native.ReadAsync(cancellationToken));
            Assert.Equal("NO", native.GetString(3));
            var catalogDefault = native.IsDBNull(5)
                ? null
                : native.GetString(5);

            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        target,
                        catalogDefault,
                        extra = MySqlTestSessionFacts.DescribeCell(native, 6),
                    }));

            if (database.Target.IsMariaDb)
            {
                Assert.Equal(string.Empty, native.GetString(6));
            }
            else
            {
                // WHY: SHOW renders literal text NULL; the separate native DDL excludes automatic producers.
                Assert.False(native.IsDBNull(6));
                Assert.Equal("NULL", native.GetString(6));
            }

            Assert.Null(catalogDefault);
            _output.WriteLine(JsonSerializer.Serialize(new { catalogDefault }));
            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        var defaultFailure = await Record.ExceptionAsync(async () =>
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
            SELECT HEX(CONVERT(DEFAULT(c.`Value`) USING utf8mb4))
            FROM `Copied` AS c
            ORDER BY c.`Sequence` LIMIT 1
            """;

            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.True(await native.ReadAsync(cancellationToken));
            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        });

        Assert.Equal(
            1364,
            Assert.IsType<MySqlException>(defaultFailure)
                .Number);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT CONNECTION_ID(),COUNT(*) FROM `Copied`";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.True(await native.ReadAsync(cancellationToken));
            Assert.Equal(connection.ServerThread, native.GetInt64(0));
            Assert.Equal(2, native.GetInt64(1));
            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        var transactionActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(
            connection,
            transaction,
            cancellationToken);

        // Assert
        Assert.True(transactionActive);
        Assert.Equal(2, inserted);
        Assert.Equal(members.Skip(1), actual);
        Assert.Same(connection, transaction.Connection);
        Assert.DoesNotContain("DEFAULT", columns, StringComparison.Ordinal);
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    noBackslashEscapes,
                    actual,
                    inserted,
                }));

        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
