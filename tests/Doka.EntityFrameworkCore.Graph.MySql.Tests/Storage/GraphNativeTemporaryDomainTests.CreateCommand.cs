namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeTemporaryDomainTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

        List<ColumnRow> columns = [];
        List<IndexRow> indexes = [];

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

        var sourceDenied = await Record.ExceptionAsync(async () => await ExecuteAsync(
            connection,
            "SELECT `Id` FROM `NativeGraphs`",
            cancellationToken));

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

        List<ColumnRow> columns = [];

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
}
