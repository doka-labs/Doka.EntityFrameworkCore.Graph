namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Qualifies original temporary metadata before it can become a copied-domain witness.</summary>
public sealed class GraphNativeTemporaryDomainTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeTemporaryDomainTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Exercises both native literal modes without adding privileges on business tables.</summary>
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

    /// <summary>Checks actual engine catalog visibility and full indexes on the same restricted connection.</summary>
    [Theory]
    [MemberData(nameof(LiteralModes))]
    public async Task CreateCommand_OwnedTemporaryCatalogs_PreserveEngineVisibilityUnderRestrictedPrivileges(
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
        var maria = database.Target.IsMariaDb;
        await SetModeAsync(connection, noBackslashEscapes, cancellationToken);
        var members = new[]
        {
            "a",
            "A",
            "q'uote",
            "back\\slash",
            "\U0001F642",
        };

        var finite = $$"""enum({{string.Join(",", members.Select(member => Literal(member, noBackslashEscapes)))}})""";
        await ExecuteAsync(
            connection,
            $$"""
            CREATE TEMPORARY TABLE `Observed` (`OperationId` BINARY(16) NOT NULL,`Sequence` BIGINT NOT
            NULL,`L0` INT NOT NULL,`L1` VARCHAR(32) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci NOT
            NULL,`P0` BIGINT UNSIGNED NULL,`P1` DECIMAL(10,3) UNSIGNED NULL,`Tiny` TINYINT(1) NULL,`Small`
            SMALLINT NULL,`Medium` MEDIUMINT NULL,`Single` FLOAT NULL,`Double` DOUBLE NULL,`Bits` BIT(63)
            NULL,`FixedText` CHAR(1) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL,`FixedBytes` BINARY(16)
            NULL,`Bytes` VARBINARY(16) NULL,`Date` DATE NULL,`Time` TIME(6) NULL,`DateTime` DATETIME(6)
            NULL,`Timestamp` TIMESTAMP(6) NULL,`Year` YEAR NULL,`Finite` {{finite}} CHARACTER SET utf8mb4
            COLLATE utf8mb4_bin NULL,`SetValue` SET('a','b') CHARACTER SET utf8mb4 COLLATE utf8mb4_bin
            NULL,PRIMARY KEY (`OperationId`,`Sequence`),UNIQUE KEY `Source` (`L0`,`L1`),KEY `Principal`
            (`P0`),KEY `Canonical` (`P1`,`P0`)) ENGINE=InnoDB ROW_FORMAT=DYNAMIC
            """,
            cancellationToken);

        var columns = new List<ColumnRow>();
        var indexes = new List<IndexRow>();

        // Act
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SHOW FULL COLUMNS FROM `Observed`";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            AssertHeader(
                native,
                [
                    "Field", "Type", "Collation", "Null", "Key", "Default", "Extra",
                    "Privileges", "Comment",
                ]);

            while (await native.ReadAsync(cancellationToken))
            {
                columns.Add(
                    new ColumnRow(
                        native.GetString(0),
                        native.GetString(1),
                        Text(native, 2),
                        native.GetString(3),
                        Text(native, 5),
                        Text(native, 6)));
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SHOW INDEX FROM `Observed`";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            AssertHeader(
                native,
                maria
                    ?
                    [
                        "Table", "Non_unique", "Key_name", "Seq_in_index", "Column_name", "Collation", "Cardinality",
                        "Sub_part", "Packed", "Null", "Index_type", "Comment", "Index_comment", "Ignored",
                    ]
                    :
                    [
                        "Table", "Non_unique", "Key_name", "Seq_in_index", "Column_name", "Collation", "Cardinality",
                        "Sub_part", "Packed", "Null", "Index_type", "Comment", "Index_comment", "Visible", "Expression",
                    ]);

            while (await native.ReadAsync(cancellationToken))
            {
                Assert.Equal("Observed", native.GetString(0));
                indexes.Add(
                    new IndexRow(
                        native.GetString(2),
                        native.GetInt32(3),
                        native.GetString(4),
                        native.GetInt32(1) == 0,
                        Text(native, 5),
                        native.IsDBNull(7),
                        native.GetString(10),
                        native.GetString(13)));

                if (!maria)
                {
                    Assert.True(native.IsDBNull(14));
                }
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        var sourceDenied = await Record.ExceptionAsync(async () =>
            await ExecuteAsync(connection, "SELECT `Id` FROM `NativeGraphs`", cancellationToken));

        if (!maria)
        {
            // WHY: With only CREATE TEMPORARY TABLES, MySQL's SHOW COLUMNS returns no visible rows.
            // The same owner can still use its actual table and an inherited CTAS projection.
            await ExecuteAsync(
                connection,
                """CREATE TEMPORARY TABLE `ObservedCopy` ENGINE=InnoDB AS SELECT * FROM `Observed` LIMIT 0""",
                cancellationToken);

            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT * FROM `ObservedCopy` LIMIT 0";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            AssertHeader(
                native,
                [
                    "OperationId", "Sequence", "L0", "L1", "P0", "P1", "Tiny", "Small", "Medium",
                    "Single", "Double", "Bits", "FixedText", "FixedBytes", "Bytes", "Date", "Time", "DateTime",
                    "Timestamp", "Year", "Finite", "SetValue",
                ]);

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        // Assert
        if (maria)
        {
            Assert.Equal(22, columns.Count);
            Assert.Equal(
                columns.Count,
                columns
                    .Select(column => column.Name)
                    .Distinct(StringComparer.Ordinal)
                    .Count());

            Assert.All(
                columns,
                column =>
                {
                    Assert.Null(column.Default);
                    Assert.Equal(string.Empty, column.Extra);
                });

            Assert.Equal(
                "NO",
                columns.Single(column => column.Name == "L0")
                    .Nullable);

            Assert.Equal(
                "YES",
                columns.Single(column => column.Name == "Finite")
                    .Nullable);

            Assert.Equal(
                "utf8mb4_unicode_ci",
                columns.Single(column => column.Name == "L1")
                    .Collation);

            Assert.Equal(
                "utf8mb4_bin",
                columns.Single(column => column.Name == "Finite")
                    .Collation);

            Assert.Equal(
                "decimal(10,3) unsigned",
                columns.Single(column => column.Name == "P1")
                    .Type);

            Assert.Equal(
                "varbinary(16)",
                columns.Single(column => column.Name == "Bytes")
                    .Type);

            Assert.Equal(
                "bit(63)",
                columns.Single(column => column.Name == "Bits")
                    .Type);

            Assert.True(
                MySqlGraphFiniteTextFacetReader.TryReadCatalog(
                    columns.Single(column => column.Name == "Finite")
                        .Type,
                    out var set,
                    out var count));

            Assert.False(set);
            Assert.Equal(members.Length, count);
            Assert.True(MySqlGraphFiniteTextFacetReader.EquivalentMembers(finite, false, members));
        }
        else
        {
            Assert.Empty(columns);
        }

        AssertIndex(indexes, "PRIMARY", true, ["OperationId", "Sequence"], maria);
        AssertIndex(indexes, "Source", true, ["L0", "L1"], maria);
        AssertIndex(indexes, "Principal", false, ["P0"], maria);
        AssertIndex(indexes, "Canonical", false, ["P1", "P0"], maria);
        Assert.Equal(7, indexes.Count);
        Assert.Equal(
            1142,
            Assert.IsType<MySqlException>(sourceDenied)
                .Number);

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    noBackslashEscapes,
                    columns,
                    indexes,
                }));

        Assert.Empty(administrator.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Records actual producer facets independently of copied value-domain compatibility.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateCommand_TemporarySHOW_ExposesDefaultsGeneratedColumnsAutoincrementAndOnupdate(
        string target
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

        // WHY: The restricted SHOW-visibility boundary is tested separately. This case needs actual
        // producer metadata; MySQL filters it for the account holding only CREATE TEMPORARY TABLES.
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
            CREATE TEMPORARY TABLE `Produced` (`Auto` BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,`Literal`
            INT NULL DEFAULT 17,`Expression` INT NULL DEFAULT (1+2),`Virtual` INT GENERATED ALWAYS AS
            (`Literal`+1) VIRTUAL,`Stored` INT GENERATED ALWAYS AS (`Literal`+2)
            {{(database.Target.IsMariaDb
                ? "PERSISTENT,"
                : "STORED,")}}`Updated` DATETIME(6) NULL DEFAULT NULL ON UPDATE CURRENT_TIMESTAMP(6))
            ENGINE=InnoDB
            """,
            cancellationToken);

        var columns = new List<ColumnRow>();

        // Act
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SHOW FULL COLUMNS FROM `Produced`";
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            while (await native.ReadAsync(cancellationToken))
            {
                columns.Add(
                    new ColumnRow(
                        native.GetString(0),
                        native.GetString(1),
                        Text(native, 2),
                        native.GetString(3),
                        Text(native, 5),
                        Text(native, 6)));
            }

            Assert.False(await native.ReadAsync(cancellationToken));
            Assert.False(await native.NextResultAsync(cancellationToken));
        }

        // Assert
        Assert.Equal(6, columns.Count);
        Assert.Contains(
            "auto_increment",
            columns.Single(column => column.Name == "Auto")
                .Extra!);

        Assert.Equal(
            "17",
            columns.Single(column => column.Name == "Literal")
                .Default);

        Assert.NotNull(
            columns.Single(column => column.Name == "Expression")
                .Default);

        Assert.Contains(
            "VIRTUAL",
            columns.Single(column => column.Name == "Virtual")
                .Extra!);

        Assert.Contains(
            "STORED",
            columns.Single(column => column.Name == "Stored")
                .Extra!);

        Assert.Contains(
            "on update",
            columns.Single(column => column.Name == "Updated")
                .Extra!);

        _output.WriteLine(JsonSerializer.Serialize(columns));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Rejects ALTER as a scratch-table strategy because it commits the active host transaction.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_RemovingATemporaryEnum_DefaultPreservesItsDomainButCommitsTheTransaction(
        string target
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

        // WHY: Read producer facets with actual catalog visibility; the restricted account remains
        // independently covered by OwnedTemporaryCatalogsPreserveEngineVisibilityUnderRestrictedPrivileges.
        await using var producer = database.CreateContext();
        await using var connection = new MySqlConnection(
            database.Target.IsMariaDb
                ? account.ConnectionString
                : producer.Database.GetDbConnection()
                    .ConnectionString);

        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ExecuteAsync(
            connection,
            """
            CREATE TEMPORARY TABLE `EnumDefault` (`Value` ENUM('first','second') CHARACTER SET utf8mb4
            COLLATE utf8mb4_bin NOT NULL DEFAULT 'second') ENGINE=InnoDB
            """,
            cancellationToken,
            transaction);

        var before = await OneColumnAsync(connection, "EnumDefault", cancellationToken, transaction);
        await RequireTransactionAsync(connection, transaction, cancellationToken);

        // Act
        await ExecuteAsync(
            connection,
            "ALTER TABLE `EnumDefault` ALTER COLUMN `Value` DROP DEFAULT",
            cancellationToken,
            transaction);

        await RequireTransactionAsync(connection, transaction, cancellationToken, expectedActive: false);
        var after = await OneColumnAsync(connection, "EnumDefault", cancellationToken, transaction);
        await MySqlTestSessionFacts.RequireInertTemporaryDeclarationAsync(
            connection,
            transaction,
            "EnumDefault",
            cancellationToken);

        // Assert
        Assert.NotNull(before.Default);
        Assert.Null(after.Default);
        Assert.Equal(before.Type, after.Type);
        Assert.Equal(before.Collation, after.Collation);
        Assert.Equal("NO", after.Nullable);

        // WHY: MySQL's SHOW output renders absent temporary Extra as literal NULL, independently of native DDL.
        Assert.Equal(
            database.Target.IsMariaDb
                ? string.Empty
                : "NULL",
            after.Extra);

        _output.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    before,
                    after,
                }));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Records MariaDB's privilege requirement and MySQL's genuine unsupported TYPE OF syntax.</summary>
    [Theory]
    [MemberData(nameof(LiteralModes))]
    public async Task ObserveFiniteAsync_TemporaryFiniteTypeof_ReportsNativeSyntaxOrPrivilegeBoundary(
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
        var enumFailure = await Record.ExceptionAsync(() => ObserveFiniteAsync(
            connection,
            transaction,
            "E",
            members.Length,
            false,
            enumActual,
            cancellationToken));

        var setFailure = await Record.ExceptionAsync(() => ObserveFiniteAsync(
            connection,
            transaction,
            "S",
            labels.Length,
            true,
            setActual,
            cancellationToken));

        // Assert
        var expectedError = database.Target.IsMariaDb
            ? 1142
            : 1064;

        Assert.Equal(
            expectedError,
            Assert.IsType<MySqlException>(enumFailure)
                .Number);

        Assert.Equal(
            expectedError,
            Assert.IsType<MySqlException>(setFailure)
                .Number);

        Assert.Empty(enumActual);
        Assert.Empty(setActual);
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

    private static async Task ObserveFiniteAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string column,
        int count,
        bool set,
        List<string> values,
        CancellationToken cancellationToken
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $$"""
            BEGIN NOT ATOMIC DECLARE v TYPE OF `Finite`.`{{column}}`; DECLARE n INT UNSIGNED DEFAULT 1; WHILE n
            <= {{count.ToString(CultureInfo.InvariantCulture)}} DO SET v = {{(set
                ? "CAST(1 AS UNSIGNED) << (n-1)"
                : "n")}};
            SELECT n,CAST(v ^ 0 AS UNSIGNED),HEX(CONVERT(v USING utf8mb4)),CHARSET(v),COLLATION(v); SET n=n+1;
            END WHILE;
            SELECT @@in_transaction,CONNECTION_ID(); END
            """;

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

    private static void AssertIndex(
        IReadOnlyList<IndexRow> rows,
        string name,
        bool unique,
        string[] columns,
        bool maria
    )
    {
        var selected = rows
            .Where(row => row.Name == name)
            .OrderBy(row => row.Position)
            .ToArray();

        Assert.Equal(columns, selected.Select(row => row.Column));
        Assert.Equal(Enumerable.Range(1, columns.Length), selected.Select(row => row.Position));
        Assert.All(
            selected,
            row =>
            {
                Assert.Equal(unique, row.Unique);
                Assert.True(row.Full);
                Assert.Equal("A", row.Direction);
                Assert.Equal("BTREE", row.Type);
                Assert.Equal(
                    maria
                        ? "NO"
                        : "YES",
                    row.Availability);
            });
    }

    private static void AssertHeader(
        MySqlDataReader native,
        string[] names
    )
    {
        Assert.Equal(names.Length, native.FieldCount);
        for (var index = 0; index < names.Length; index++)
        {
            Assert.Equal(names[index], native.GetName(index));
        }
    }

    private static string? Text(
        MySqlDataReader native,
        int ordinal
    ) => native.IsDBNull(ordinal)
        ? null
        : native.GetString(ordinal);

    private static async Task<ColumnRow> OneColumnAsync(
        MySqlConnection connection,
        string table,
        CancellationToken cancellationToken,
        MySqlTransaction? transaction = null
    )
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $$"""SHOW FULL COLUMNS FROM `{{table}}`""";
        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        Assert.True(await native.ReadAsync(cancellationToken));
        var result = new ColumnRow(
            native.GetString(0),
            native.GetString(1),
            Text(native, 2),
            native.GetString(3),
            Text(native, 5),
            Text(native, 6));

        Assert.False(await native.ReadAsync(cancellationToken));
        Assert.False(await native.NextResultAsync(cancellationToken));

        return result;
    }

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

    private static string Literal(
        string value,
        bool noBackslashEscapes
    ) => $$"""
        '{{(noBackslashEscapes
                ? value
                : value.Replace("\\", "\\\\", StringComparison.Ordinal))
            .Replace("'", "''", StringComparison.Ordinal)}}'
        """;

    private static async Task RequireTransactionAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        CancellationToken cancellationToken,
        bool expectedActive = true
    )
    {
        Assert.Equal(
            expectedActive,
            await MySqlTestSessionFacts.ReadTransactionActiveAsync(
                connection,
                transaction,
                cancellationToken));

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT CONNECTION_ID()";
        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        Assert.Equal(1, native.FieldCount);
        Assert.True(await native.ReadAsync(cancellationToken));
        Assert.Equal(connection.ServerThread, native.GetInt64(0));
        Assert.False(await native.ReadAsync(cancellationToken));
        Assert.False(await native.NextResultAsync(cancellationToken));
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

    private sealed record ColumnRow(
        string Name,
        string Type,
        string? Collation,
        string Nullable,
        string? Default,
        string? Extra
    );

    private sealed record IndexRow(
        string Name,
        int Position,
        string Column,
        bool Unique,
        string? Direction,
        bool Full,
        string Type,
        string Availability
    );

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
