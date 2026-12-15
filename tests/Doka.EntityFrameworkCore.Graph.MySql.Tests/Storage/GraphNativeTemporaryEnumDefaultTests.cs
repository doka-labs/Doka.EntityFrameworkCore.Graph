namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Distinguishes native required ENUM default recipes without changing stage population policy.</summary>
public sealed class GraphNativeTemporaryEnumDefaultTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeTemporaryEnumDefaultTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Compares the two admitted member syntaxes under strict and ordinary assignment modes.</summary>
    public static TheoryData<string, string, bool> Profiles
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var grammar in new[] { "quoted", "hex" })
                {
                    cases.Add(target.Alias, grammar, false);
                    cases.Add(target.Alias, grammar, true);
                }
            }

            return cases;
        }
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Records actual catalog, DEFAULT and isolated omission behavior beside an exact full copy.</summary>
    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task CreateCommand_RequiredEnum_DefaultFactsComeFromActualRecipeAndSessionMode(
        string target,
        string grammar,
        bool strict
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

        // WHY: This producer oracle needs real SHOW visibility; the temp-only MySQL account's
        // hidden columns are independently tested rather than mistaken for absent default metadata.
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
            SET SESSION sql_mode='NO_ENGINE_SUBSTITUTION{{(strict
                ? ",STRICT_ALL_TABLES'"
                : "'")}}
            """,
            cancellationToken);

        var members = grammar is "quoted"
            ? "'first','second'"
            : "X'6669727374',X'7365636F6E64'";

        var columns = $$"""
            `Id` BIGINT NOT NULL PRIMARY KEY,`Value` ENUM({{members}}) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin
            NOT NULL
            """;

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var table in new[] { "Original", "Copied", "OmissionControl" })
        {
            await ExecuteAsync(
                connection,
                $$"""CREATE TEMPORARY TABLE `{{table}}` ({{columns}}) ENGINE=InnoDB""",
                cancellationToken,
                transaction);
        }

        await ExecuteAsync(
            connection,
            "INSERT INTO `Original` (`Id`,`Value`) VALUES (1,2)",
            cancellationToken,
            transaction);

        await MySqlTestSessionFacts.RequireInertTemporaryDeclarationAsync(
            connection,
            transaction,
            "Copied",
            cancellationToken);

        string? catalogDefault;
        string? scalarDefault = null;
        string? omittedValue = null;
        int inserted;

        // Act
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO `Copied` (`Id`,`Value`) SELECT `Id`,`Value` FROM `Original`";
            inserted = await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SHOW FULL COLUMNS FROM `Copied` WHERE Field='Value'";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.True(await native.ReadAsync(cancellationToken));
            var ordinal = native.GetOrdinal("Default");
            catalogDefault = native.IsDBNull(ordinal)
                ? null
                : native.GetString(ordinal);

            Assert.Equal("NO", native.GetString(native.GetOrdinal("Null")));
            var extra = native.GetOrdinal("Extra");
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        target,
                        grammar,
                        strict,
                        catalogDefault,
                        extra = MySqlTestSessionFacts.DescribeCell(native, extra),
                    }));

            if (database.Target.IsMariaDb)
            {
                Assert.Equal(string.Empty, native.GetString(extra));
            }
            else
            {
                // WHY: SHOW renders literal text NULL; the separate native DDL excludes automatic producers.
                Assert.False(native.IsDBNull(extra));
                Assert.Equal("NULL", native.GetString(extra));
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        var defaultFailure = await Record.ExceptionAsync(async () =>
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT HEX(CONVERT(DEFAULT(c.`Value`) USING utf8mb4)) FROM `Copied` AS c";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.True(await native.ReadAsync(cancellationToken));
            scalarDefault = new UTF8Encoding(false, true).GetString(Convert.FromHexString(native.GetString(0)));
            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        });

        // WHY: This separate probe is never a stage writer; it distinguishes unused intrinsic behavior.
        var omissionFailure = await Record.ExceptionAsync(async () => await ExecuteAsync(
            connection,
            "INSERT INTO `OmissionControl` (`Id`) VALUES (1)",
            cancellationToken,
            transaction));

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SELECT HEX(CONVERT(`Value` USING utf8mb4)),`Value` ^ 0 FROM `OmissionControl`";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            if (omissionFailure is null)
            {
                Assert.True(await native.ReadAsync(cancellationToken));
                omittedValue = new UTF8Encoding(false, true).GetString(Convert.FromHexString(native.GetString(0)));
                Assert.Equal(1, native.GetInt64(1));
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """SELECT CONNECTION_ID(),@@sql_mode,`Value`,`Value` ^ 0 FROM `Copied`""";

            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.True(await native.ReadAsync(cancellationToken));
            Assert.Equal(connection.ServerThread, native.GetInt64(0));
            Assert.Equal(
                strict,
                native
                    .GetString(1)
                    .Split(',')
                    .Contains("STRICT_ALL_TABLES", StringComparer.Ordinal));

            Assert.Equal("second", native.GetString(2));
            Assert.Equal(2, native.GetInt64(3));
            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        var transactionActive = await MySqlTestSessionFacts.ReadTransactionActiveAsync(
            connection,
            transaction,
            cancellationToken);

        // Assert
        Assert.True(transactionActive);
        Assert.Equal(1, inserted);
        if (defaultFailure is null)
        {
            Assert.Equal("first", scalarDefault);
        }
        else
        {
            Assert.Equal(
                1364,
                Assert.IsType<MySqlException>(defaultFailure)
                    .Number);

            Assert.Null(catalogDefault);
            Assert.Null(scalarDefault);
        }

        if (omissionFailure is null)
        {
            Assert.Equal("first", omittedValue);
        }
        else
        {
            Assert.Equal(
                1364,
                Assert.IsType<MySqlException>(omissionFailure)
                    .Number);

            Assert.Null(omittedValue);
        }

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    grammar,
                    strict,
                    catalogDefault,
                    scalarDefault,
                    defaultError = (defaultFailure as MySqlException)?.Number,
                    omittedValue,
                    omissionError = (omissionFailure as MySqlException)?.Number,
                }));

        Assert.Same(connection, transaction.Connection);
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
