namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Tests temporary finite domains without source grants or transaction-ending ALTER.</summary>
public sealed class GraphNativeTemporaryDomainAlternativeTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeTemporaryDomainAlternativeTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses both literal modes on every actual selected server profile.</summary>
    public static TheoryData<string, bool> LiteralModes
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Checks MariaDB cursor inheritance and MySQL's rejected grammar plus native CTAS reference.</summary>
    [Theory]
    [MemberData(nameof(LiteralModes))]
    public async Task ObserveCursorFiniteAsync_CursorRowTypeof_PreservesFiniteOrderAndSetBit63WithoutSourceGrants(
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
        await using var connection = new MySqlConnection(account.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await SetModeAsync(connection, noBackslashEscapes, cancellationToken);
        var members = new[]
        {
            "a",
            "A",
            "q'uote",
            "back\\slash",
            "\U0001F642",
        };

        var labels = Enumerable
            .Range(1, 64)
            .Select(index => "s" + index.ToString(CultureInfo.InvariantCulture))
            .ToArray();

        await ExecuteAsync(
            connection,
            $$"""
            CREATE TEMPORARY TABLE `Finite` (`E`
            ENUM({{string.Join(",", members.Select(member => Literal(member, noBackslashEscapes)))}})
            CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL,`S`
            SET({{string.Join(",", labels.Select(member => Literal(member, noBackslashEscapes)))}})
            CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL) ENGINE=InnoDB
            """,
            cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var enumActual = new List<string>();
        var setActual = new List<string>();

        // Act
        await ObserveCursorFiniteAsync(
            connection,
            transaction,
            "Finite",
            "E",
            members.Length,
            false,
            enumActual,
            database.Target.IsMariaDb,
            cancellationToken);

        await ObserveCursorFiniteAsync(
            connection,
            transaction,
            "Finite",
            "S",
            labels.Length,
            true,
            setActual,
            database.Target.IsMariaDb,
            cancellationToken);

        // Assert
        Assert.Equal(members, enumActual);
        Assert.Equal(labels, setActual);
        Assert.Same(connection, transaction.Connection);
        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    noBackslashEscapes,
                    enumActual,
                    setActual,
                }));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Checks the pinned hex member grammar against original Unicode and control bytes.</summary>
    [Theory]
    [MemberData(nameof(LiteralModes))]
    public async Task ObserveCursorFiniteAsync_HexMembers_PreserveControlQuoteBackslashAndUnicodeInBothSqlModes(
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
        await using var connection = new MySqlConnection(account.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await SetModeAsync(connection, noBackslashEscapes, cancellationToken);
        var members = new[]
        {
            "a",
            "A",
            "nul\0inside",
            "line\nfeed",
            "carriage\rreturn",
            "sub\u001ainside",
            "q'uote",
            "back\\slash",
            "\U0001F642",
        };

        var declaration = string.Join(",", members.Select(HexLiteral));
        await ExecuteAsync(
            connection,
            $$"""
            CREATE TEMPORARY TABLE `HexFinite` (`E` ENUM({{declaration}}) CHARACTER SET utf8mb4 COLLATE
            utf8mb4_bin NULL,`S` SET({{declaration}}) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL)
            ENGINE=InnoDB
            """,
            cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var enumActual = new List<string>();
        var setActual = new List<string>();
        var catalog = new List<string>();

        // Act
        await ObserveCursorFiniteAsync(
            connection,
            transaction,
            "HexFinite",
            "E",
            members.Length,
            false,
            enumActual,
            database.Target.IsMariaDb,
            cancellationToken);

        await ObserveCursorFiniteAsync(
            connection,
            transaction,
            "HexFinite",
            "S",
            members.Length,
            true,
            setActual,
            database.Target.IsMariaDb,
            cancellationToken);

        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "SHOW FULL COLUMNS FROM `HexFinite`";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            while (await native.ReadAsync(cancellationToken))
            {
                catalog.Add(native.GetString(1));
                _output.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            target,
                            field = native.GetString(0),
                            extra = MySqlTestSessionFacts.DescribeCell(native, 6),
                        }));

                Assert.Equal("utf8mb4_bin", native.GetString(2));
                Assert.True(native.IsDBNull(5));
                Assert.Equal(string.Empty, native.GetString(6));
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        // Assert
        Assert.Equal(members, enumActual);
        Assert.Equal(members, setActual);
        Assert.Equal(
            database.Target.IsMariaDb
                ? 2
                : 0,
            catalog.Count);

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    noBackslashEscapes,
                    enumActual,
                    setActual,
                    catalog,
                }));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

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

        var actual = new List<string>();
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

        // Assert
        Assert.True(await MySqlTestSessionFacts.ReadTransactionActiveAsync(connection, transaction, cancellationToken));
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

    private static async Task ObserveCursorFiniteAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string table,
        string column,
        int count,
        bool set,
        List<string> values,
        bool maria,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $$"""
            BEGIN NOT ATOMIC DECLARE c CURSOR FOR
            SELECT `{{column}}` AS x
            FROM `{{table}}`; BEGIN DECLARE v ROW TYPE OF c; DECLARE n INT UNSIGNED DEFAULT 1; WHILE n <=
            {{count.ToString(CultureInfo.InvariantCulture)}} DO SET v.x={{(set
                ? "CAST(1 AS UNSIGNED) << (n-1)"
                : "n")}};
            SELECT n,CAST(v.x ^ 0 AS UNSIGNED),HEX(CONVERT(v.x USING utf8mb4)),CHARSET(v.x),COLLATION(v.x); SET
            n=n+1; END WHILE; END;
            SELECT @@in_transaction,CONNECTION_ID(); END
            """;

        if (!maria)
        {
            // WHY: Anonymous cursor/ROW TYPE OF blocks are MariaDB grammar. MySQL must reject
            // that recipe and qualify its own inherited finite column through native CTAS instead.
            var unsupported = await Record.ExceptionAsync(async () =>
            {
                await using var rejected = await command.ExecuteReaderAsync(cancellationToken);
            });

            Assert.Equal(
                1064,
                Assert.IsType<MySqlException>(unsupported)
                    .Number);

            await ObserveProjectedFiniteAsync(
                connection,
                transaction,
                table,
                column,
                count,
                set,
                values,
                cancellationToken);

            return;
        }

        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        for (var index = 0; index < count; index++)
        {
            Assert.Equal(5, native.FieldCount);
            Assert.True(await native.ReadAsync(cancellationToken));
            Assert.Equal(index + 1, native.GetInt32(0));
            Assert.Equal(
                set
                    ? 1UL << index
                    : (ulong)(index + 1),
                native.GetUInt64(1));

            values.Add(new UTF8Encoding(false, true).GetString(Convert.FromHexString(native.GetString(2))));
            Assert.Equal("utf8mb4", native.GetString(3));
            Assert.Equal("utf8mb4_bin", native.GetString(4));
            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.True(await native.NextResultAsync(cancellationToken));
        }

        Assert.Equal(2, native.FieldCount);
        Assert.True(await native.ReadAsync(cancellationToken));
        Assert.True(native.GetBoolean(0));
        Assert.Equal(connection.ServerThread, native.GetInt64(1));
        Assert.False(await native.ReadAsync(cancellationToken));
        while (await native.NextResultAsync(cancellationToken))
        {
            Assert.Equal(0, native.FieldCount);
            Assert.False(await native.ReadAsync(cancellationToken));
        }
    }

    private static async Task ObserveProjectedFiniteAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string table,
        string column,
        int count,
        bool set,
        List<string> values,
        CancellationToken cancellationToken
    )
    {
        const string copied = "`ProjectedFinite`";
        await ExecuteAsync(
            connection,
            $$"""
            CREATE TEMPORARY TABLE {{copied}} ENGINE=InnoDB AS
            SELECT CAST(0 AS UNSIGNED) AS `n`,`{{column}}` AS `v`
            FROM `{{table}}` LIMIT 0
            """,
            cancellationToken,
            transaction);

        try
        {
            var insert = new StringBuilder("INSERT INTO ")
                .Append(copied)
                .Append(" (`n`,`v`) VALUES ");

            for (var index = 0; index < count; index++)
            {
                if (index != 0)
                {
                    insert.Append(',');
                }

                insert
                    .Append('(')
                    .Append((index + 1).ToString(CultureInfo.InvariantCulture))
                    .Append(',')
                    .Append(
                        (set
                            ? 1UL << index
                            : (ulong)(index + 1)).ToString(CultureInfo.InvariantCulture))
                    .Append(')');
            }

            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = insert.ToString();
            Assert.Equal(count, await command.ExecuteNonQueryAsync(cancellationToken));
            command.CommandText = $$"""
                SELECT `n`,CAST(`v` ^ 0 AS UNSIGNED),HEX(CONVERT(`v` USING utf8mb4)),CHARSET(`v`),COLLATION(`v`)
                FROM {{copied}}
                ORDER BY `n`
                """;

            await using (var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken)))
            {
                Assert.Equal(5, native.FieldCount);

                for (var index = 0; index < count; index++)
                {
                    Assert.True(await native.ReadAsync(cancellationToken));
                    Assert.Equal(index + 1, native.GetInt32(0));
                    Assert.Equal(
                        set
                            ? 1UL << index
                            : (ulong)(index + 1),
                        native.GetUInt64(1));

                    values.Add(new UTF8Encoding(false, true).GetString(Convert.FromHexString(native.GetString(2))));
                    Assert.Equal("utf8mb4", native.GetString(3));
                    Assert.Equal("utf8mb4_bin", native.GetString(4));
                }

                Assert.False(await native.ReadAsync(cancellationToken));
                Assert.False(await native.NextResultAsync(cancellationToken));
            }

            Assert.True(
                await MySqlTestSessionFacts.ReadTransactionActiveAsync(
                    connection,
                    transaction,
                    cancellationToken));

            command.CommandText = "SELECT CONNECTION_ID()";
            await using var state = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
            Assert.True(await state.ReadAsync(cancellationToken));
            Assert.Equal(connection.ServerThread, state.GetInt64(0));
            Assert.False(await state.ReadAsync(cancellationToken));
            Assert.False(await state.NextResultAsync(cancellationToken));
        }
        finally
        {
            await ExecuteAsync(
                connection,
                $$"""
                DROP TEMPORARY TABLE {{copied}}
                """,
                CancellationToken.None,
                transaction);
        }
    }

    private static string HexLiteral(
        string value
    ) => $$"""X'{{Convert.ToHexString(new UTF8Encoding(false, true).GetBytes(value))}}'""";

    private static string Literal(
        string value,
        bool noBackslashEscapes
    ) => $$"""
        '{{(noBackslashEscapes
                ? value
                : value.Replace("\\", "\\\\", StringComparison.Ordinal))
            .Replace("'", "''", StringComparison.Ordinal)}}'
        """;

    private static Task SetModeAsync(
        MySqlConnection connection,
        bool noBackslashEscapes,
        CancellationToken cancellationToken
    ) => ExecuteAsync(
        connection,
        $$"""
        SET SESSION sql_mode='STRICT_ALL_TABLES,NO_ENGINE_SUBSTITUTION{{(noBackslashEscapes
            ? ",NO_BACKSLASH_ESCAPES'"
            : "'")}}
        """,
        cancellationToken);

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

    private sealed class TemporaryAccount
        : IAsyncDisposable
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
