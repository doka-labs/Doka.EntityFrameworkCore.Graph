namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Tests unused fixed scratch TIMESTAMP defaults without session ALTER or source-value changes.</summary>
public sealed class GraphNativeTemporaryTimestampTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeTemporaryTimestampTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Includes both legacy default modes, extreme fixed offsets and boundary precisions.</summary>
    public static TheoryData<string, bool, string, int> Profiles
    {
        get
        {
            var cases = new TheoryData<string, bool, string, int>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var explicitDefaults in new[] { false, true })
                {
                    foreach (var timeZone in new[] { "-12:59", "+13:00" })
                    {
                        foreach (var precision in new[] { 0, 6 })
                        {
                            cases.Add(target.Alias, explicitDefaults, timeZone, precision);
                        }
                    }
                }
            }

            return cases;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Supplies every copied field explicitly while the actual schema has no automatic update.</summary>
    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task CreateCommand_FixedInteriorTimestamp_DefaultIsUnusedByCompleteNativeCopy(
        string target,
        bool explicitDefaults,
        string timeZone,
        int precision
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

        // WHY: This case qualifies producer facets. MySQL filters SHOW COLUMNS for a temp-only
        // account; that restricted-visibility boundary has its own native acceptance case.
        await using var producer = database.CreateContext();
        await using var connection = new MySqlConnection(
            database.Target.IsMariaDb
                ? account.ConnectionString
                : producer.Database.GetDbConnection()
                    .ConnectionString);

        await connection.OpenAsync(cancellationToken);
        await ExecuteAsync(
            connection,
            $$"""
            SET SESSION explicit_defaults_for_timestamp={{(explicitDefaults
                ? "ON"
                : "OFF")}}
            """,
            cancellationToken);

        await ExecuteAsync(connection, $$"""SET SESSION time_zone='{{timeZone}}'""", cancellationToken);
        var valueType = $$"""timestamp({{precision.ToString(CultureInfo.InvariantCulture)}})""";
        var columns = $$"""
            `OperationId` BINARY(16) NOT NULL,`Sequence` BIGINT NOT NULL,`Value` {{valueType}} NOT NULL DEFAULT
            '2000-01-01 00:00:00',PRIMARY KEY (`OperationId`,`Sequence`)
            """;

        var first = $$"""
            2001-02-03 04:05:06{{(precision == 6
                ? ".123456"
                : string.Empty)}}
            """;

        var second = $$"""
            2002-03-04 05:06:07{{(precision == 6
                ? ".654321"
                : string.Empty)}}
            """;

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(
            connection,
            $$"""CREATE TEMPORARY TABLE `TimestampOriginal` ({{columns}}) ENGINE=InnoDB""",
            cancellationToken,
            transaction);

        await ExecuteAsync(
            connection,
            $$"""CREATE TEMPORARY TABLE `TimestampCopied` ({{columns}}) ENGINE=InnoDB""",
            cancellationToken,
            transaction);

        await ExecuteAsync(
            connection,
            $$"""
            INSERT INTO `TimestampOriginal` (`OperationId`,`Sequence`,`Value`)
            VALUES
            (X'00112233445566778899AABBCCDDEEFF',1,'{{first}}'),(X'00112233445566778899AABBCCDDEEFF',2,
            '{{second}}')
            """,
            cancellationToken,
            transaction);

        await MySqlTestSessionFacts.RequireInertTemporaryDeclarationAsync(
            connection,
            transaction,
            "TimestampCopied",
            cancellationToken);

        List<string> actual = [];
        string? actualDefault;
        int inserted;

        // Act
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
            INSERT INTO `TimestampCopied` (`OperationId`,`Sequence`,`Value`)
            SELECT `OperationId`,`Sequence`,`Value`
            FROM `TimestampOriginal`
            ORDER BY `Sequence`
            """;

            inserted = await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SHOW FULL COLUMNS FROM `TimestampCopied` WHERE Field='Value'";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.True(await native.ReadAsync(cancellationToken));
            Assert.Equal(
                precision == 0
                    ? "timestamp"
                    : valueType,
                native.GetString(1));

            Assert.Equal("NO", native.GetString(3));
            actualDefault = native.GetString(5);
            Assert.Contains("2000-01-01 00:00:00", actualDefault, StringComparison.Ordinal);
            Assert.DoesNotContain("current_timestamp", actualDefault, StringComparison.OrdinalIgnoreCase);
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        target,
                        explicitDefaults,
                        timeZone,
                        precision,
                        actualDefault,
                        extra = MySqlTestSessionFacts.DescribeCell(native, 6),
                    }));

            if (database.Target.IsMariaDb)
            {
                Assert.Equal(string.Empty, native.GetString(6));
            }
            else
            {
                // WHY: This SHOW result uses literal text NULL; the separate native DDL proves no producer.
                Assert.False(native.IsDBNull(6));
                Assert.Equal("NULL", native.GetString(6));
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
            SELECT s.`Value` <=>
            c.`Value`,s.`Sequence`,DATE_FORMAT(c.`Value`,'%Y-%m-%d %H:%i:%s.%f'),
            CAST(UNIX_TIMESTAMP(s.`Value`) AS DECIMAL(20,6)),CAST(UNIX_TIMESTAMP(c.`Value`) AS
            DECIMAL(20,6))
            FROM `TimestampOriginal` AS s
            INNER JOIN `TimestampCopied` AS c ON s.`OperationId`=c.`OperationId` AND
            s.`Sequence`=c.`Sequence`
            ORDER BY s.`Sequence`
            """;

            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            for (var index = 0; index < 2; index++)
            {
                Assert.True(await native.ReadAsync(cancellationToken));
                Assert.True(native.GetBoolean(0));
                Assert.Equal(index + 1, native.GetInt64(1));
                actual.Add(native.GetString(2));
                Assert.Equal(native.GetDecimal(3), native.GetDecimal(4));
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
            SELECT
            DATE_FORMAT(DEFAULT(c.`Value`),'%Y-%m-%d %H:%i:%s.%f'),CONNECTION_ID(),
            @@explicit_defaults_for_timestamp,@@time_zone
            FROM `TimestampCopied` AS c
            ORDER BY c.`Sequence` LIMIT 1
            """;

            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.True(await native.ReadAsync(cancellationToken));
            Assert.Equal("2000-01-01 00:00:00.000000", native.GetString(0));
            Assert.Equal(connection.ServerThread, native.GetInt64(1));
            Assert.Equal(explicitDefaults, native.GetBoolean(2));
            Assert.Equal(timeZone, native.GetString(3));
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
        Assert.Equal(
            new[]
            {
                first
                + (precision == 0
                    ? ".000000"
                    : string.Empty),
                second
                + (precision == 0
                    ? ".000000"
                    : string.Empty),
            },
            actual);

        Assert.Same(connection, transaction.Connection);
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    explicitDefaults,
                    timeZone,
                    precision,
                    actualDefault,
                    actual,
                }));

        Assert.Equal(0, database.Probe.OpenReaders);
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

    // WHY: Releasing it runs database I/O (dropping the temporary account), which this code performs only through
    // asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class TemporaryAccount : IAsyncDisposable
    {
        private readonly string _account;
        private readonly DbContext _administrator;

        private TemporaryAccount(
            DbContext administrator,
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
            await using var command = _administrator
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = $$"""DROP USER {{_account}}""";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        internal static async Task<TemporaryAccount> CreateAsync(
            DbContext administrator,
            string database,
            CancellationToken cancellationToken
        )
        {
            var name = GraphFixtureIdentifier.AccountName("stage");
            var password = Guid
                .NewGuid()
                .ToString("N");

            var mapping = administrator
                    .GetService<IRelationalTypeMappingSource>()
                    .FindMapping(typeof(string))
                ?? throw new InvalidOperationException("The native temporary fixture has no text mapping.");

            var account = $$"""{{mapping.GenerateSqlLiteral(name)}}@'%'""";
            await using var command = administrator
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.CommandText = $$"""CREATE USER {{account}} IDENTIFIED BY @password""";
            var input = command.CreateParameter();
            input.ParameterName = "@password";
            input.DbType = DbType.String;
            input.Value = password;
            command.Parameters.Add(input);
            await command.ExecuteNonQueryAsync(cancellationToken);

            try
            {
                command.Parameters.Clear();
                command.CommandText = $$"""
                    GRANT CREATE TEMPORARY TABLES ON {{administrator
                        .GetService<ISqlGenerationHelper>()
                        .DelimitIdentifier(database)}}.* TO {{account}}
                    """;

                await command.ExecuteNonQueryAsync(cancellationToken);
                var transport = new MySqlConnectionStringBuilder(
                    administrator.Database.GetDbConnection()
                        .ConnectionString)
                {
                    UserID = name,
                    Password = password,
                    Pooling = false,
                };

                return new TemporaryAccount(administrator, account, transport.ConnectionString);
            }
            catch (Exception primary)
            {
                command.Parameters.Clear();
                command.CommandText = $$"""DROP USER {{account}}""";
                var cleanup = await Record.ExceptionAsync(async ()
                    => await command.ExecuteNonQueryAsync(CancellationToken.None));

                if (cleanup is not null)
                {
                    throw new AggregateException(primary, cleanup);
                }

                throw;
            }
        }
    }
}
