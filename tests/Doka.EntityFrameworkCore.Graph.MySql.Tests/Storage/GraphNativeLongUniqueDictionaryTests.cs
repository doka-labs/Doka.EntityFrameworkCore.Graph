namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Tests the native dictionary candidate without granting Graph input or row authority.</summary>
public sealed class GraphNativeLongUniqueDictionaryTests
{
    private static readonly string[] s_expectedString410042410062 = ["410042", "410062"];
    private static readonly string[] s_expectedStringRefEqRefRange = ["ref", "eq_ref", "range"];
    private static readonly string[] s_expectedStringSequenceInput = ["Sequence", "Input"];
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphNativeLongUniqueDictionaryTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Uses the selected real MariaDB releases and their original native readers.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    /// <summary>Checks native identity, returned admissions and indexed child matches within 36 attempts.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task Take_NativeLongUniqueDictionary_PreservesIdentityAndIndexedChildResults(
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
            await AssertMySqlCandidateRejectionAsync(context, connection, cancellationToken);

            return;
        }

        await ExecuteAsync(
            connection,
            null,
            """
            CREATE TABLE `DictionaryChildren` (`Scope` BIGINT NOT NULL,`Id` BIGINT NOT NULL,`Owner`
            VARCHAR(96) CHARACTER
            SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,`PadOwner` VARCHAR(32) CHARACTER
            SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,`NoPadOwner` VARCHAR(32) CHARACTER
            SET utf8mb4 COLLATE utf8mb4_unicode_nopad_ci NULL,`BinaryOwner` VARBINARY(32) NULL,PRIMARY KEY
            (`Scope`,`Id`),KEY `OwnerLookup` (`Owner`)) ENGINE=InnoDB
            """,
            [],
            cancellationToken);

        var childValues = new[]
        {
            "ALPHA",
            "ss",
            "left",
            "right",
            "alpha",
            "SS",
            "left",
            "right",
            new string('q', 96),
            "nul\0tail",
        };

        for (var index = 0; index < childValues.Length; index++)
        {
            await ExecuteAsync(
                connection,
                null,
                """
                INSERT INTO `DictionaryChildren` (`Scope`,`Id`,`Owner`,`PadOwner`,`NoPadOwner`,
                `BinaryOwner`) VALUES (7,@id,@owner,'pad','pad',@bytes)
                """,
                [
                    Parameter("id", index + 1L), Parameter("owner", childValues[index]),

                    // WHY: These are binary test values spelled as bytes, not text.
                    // ReSharper disable once UseUtf8StringLiteral
                    Parameter("bytes", new byte[] { 65, 0, 66 }),
                ],
                cancellationToken);
        }

        var childHeader = await RowsAsync(
            connection,
            null,
            "SHOW FULL COLUMNS FROM `DictionaryChildren`",
            [],
            cancellationToken);

        Assert.Equal(
            "utf8mb4_unicode_ci",
            childHeader
                .Single(row => Equals(row[0], "Owner"))[2]);

        Assert.Equal(
            "utf8mb4_unicode_ci",
            childHeader
                .Single(row => Equals(row[0], "PadOwner"))[2]);

        Assert.Equal(
            "utf8mb4_unicode_nopad_ci",
            childHeader
                .Single(row => Equals(row[0], "NoPadOwner"))[2]);

        Assert.Null(
            childHeader
                .Single(row => Equals(row[0], "BinaryOwner"))[2]);

        await using var host = await context.Database.BeginTransactionAsync(cancellationToken);
        var transaction = Assert.IsType<MySqlTransaction>(host.GetDbTransaction());
        var runtime = Assert.Single(
            await RowsAsync(
                connection,
                transaction,
                "SELECT VERSION(),@@sql_mode,@@old_mode,@@max_sort_length,@@in_transaction,CONNECTION_ID()",
                [],
                cancellationToken));

        var sortLength = Convert.ToInt32(runtime[3], CultureInfo.InvariantCulture);
        Assert.True(sortLength > 0);
        Assert.Equal(1L, Convert.ToInt64(runtime[4], CultureInfo.InvariantCulture));
        var longPrefix = new string('q', checked(sortLength + 32));
        var firstLong = longPrefix + "A";
        var secondLong = longPrefix + "B";
        var tables = new[]
        {
            "LongDictionary",
            "CaseDictionary",
            "PadDictionary",
            "NoPadDictionary",
            "BinaryDictionary",
            "DictionaryAssociations",
        };

        var schemas = new Dictionary<string, object>();
        var admissions = new Dictionary<string, Admission>();
        Exception? primary = null;

        // Act
        try
        {
            foreach (var table in tables.Take(5))
            {
                var type = table == "BinaryDictionary"
                    ? "LONGBLOB"
                    : $$"""
                    LONGTEXT CHARACTER SET utf8mb4 COLLATE {{
                        (table == "NoPadDictionary"
                            ? "utf8mb4_unicode_nopad_ci"
                            : "utf8mb4_unicode_ci")
                    }}
                    """;

                await ExecuteAsync(
                    connection,
                    transaction,
                    $$"""
                    CREATE TEMPORARY TABLE `{{table}}` (`Sequence` BIGINT NOT NULL PRIMARY KEY,`Input`
                    {{type}} NULL,UNIQUE KEY `InputIdentity` (`Input`)) ENGINE=InnoDB
                    """,
                    [],
                    cancellationToken);

                schemas.Add(table, await RequireSchemaAsync(connection, transaction, table, cancellationToken));
            }

            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        runtime,
                        childHeader,
                        schemas,
                    }));

            await RequireNativeEqualityAsync(
                connection,
                transaction,
                "Owner",
                "Alpha",
                "alpha",
                true,
                cancellationToken);

            await RequireNativeEqualityAsync(
                connection,
                transaction,
                "Owner",
                "\u00df",
                "ss",
                true,
                cancellationToken,
                child: 2);

            await RequireNativeEqualityAsync(
                connection,
                transaction,
                "Owner",
                "left",
                "right",
                false,
                cancellationToken,
                child: 3);

            await RequireNativeEqualityAsync(
                connection,
                transaction,
                "PadOwner",
                "pad",
                "pad ",
                true,
                cancellationToken);

            await RequireNativeEqualityAsync(
                connection,
                transaction,
                "NoPadOwner",
                "pad",
                "pad ",
                false,
                cancellationToken);

            await RequireNativeEqualityAsync(
                connection,
                transaction,
                "BinaryOwner",

                // WHY: These are binary test values spelled as bytes, not text.
                // ReSharper disable once UseUtf8StringLiteral
                new byte[] { 65, 0, 66 },

                // WHY: These are binary test values spelled as bytes, not text.
                // ReSharper disable once UseUtf8StringLiteral
                new byte[] { 65, 0, 98 },
                false,
                cancellationToken);

            admissions.Add(
                "long",
                await AdmitAsync(
                    connection,
                    transaction,
                    "LongDictionary",
                    [
                        new Input(1, firstLong), new Input(2, secondLong), new Input(3, firstLong), new Input(4, null),
                        new Input(5, null),
                        new Input(6, "different input"), new Input(1, "different PRIMARY input"),
                    ],
                    cancellationToken));

            admissions.Add(
                "case",
                await AdmitAsync(
                    connection,
                    transaction,
                    "CaseDictionary",
                    [
                        new Input(1, "Alpha"), new Input(2, "alpha"), new Input(3, "\u00df"), new Input(4, "ss"),
                        new Input(5, "left"),
                        new Input(6, "right"), new Input(7, "nul\0tail"), new Input(8, "nul\0tail"),
                    ],
                    cancellationToken));

            admissions.Add(
                "pad",
                await AdmitAsync(
                    connection,
                    transaction,
                    "PadDictionary",
                    [new Input(1, "pad"), new Input(2, "pad ")],
                    cancellationToken));

            admissions.Add(
                "nopad",
                await AdmitAsync(
                    connection,
                    transaction,
                    "NoPadDictionary",
                    [new Input(1, "pad"), new Input(2, "pad ")],
                    cancellationToken));

            admissions.Add(
                "binary",
                await AdmitAsync(
                    connection,
                    transaction,
                    "BinaryDictionary",

                    // WHY: These are binary test values spelled as bytes, not text.
                    // ReSharper disable UseUtf8StringLiteral
                    [new Input(1, new byte[] { 65, 0, 66 }), new Input(2, new byte[] { 65, 0, 98 })],

                    // ReSharper restore UseUtf8StringLiteral
                    cancellationToken));

            var ordinaryDuplicate = await Record.ExceptionAsync(async () => await ExecuteAsync(
                connection,
                transaction,
                "INSERT INTO `LongDictionary` (`Sequence`,`Input`) VALUES (8,@value)",
                [Parameter("value", firstLong)],
                cancellationToken));

            Assert.Equal(
                1062,
                Assert.IsType<MySqlException>(ordinaryDuplicate)
                    .Number);

            var ordinaryWarnings = await WarningsAsync(connection, transaction, cancellationToken);
            Assert.All(ordinaryWarnings, warning => Assert.Equal(1062, warning.Code));
            Assert.Equal(
                new long[]
                {
                    1,
                    2,
                    4,
                    5,
                    6,
                },
                admissions["long"].Sequences);

            Assert.Equal(
                new long[]
                {
                    1,
                    3,
                    5,
                    6,
                    7,
                },
                admissions["case"].Sequences);

            Assert.Equal(new long[] { 1 }, admissions["pad"].Sequences);
            Assert.Equal(new long[] { 1, 2 }, admissions["nopad"].Sequences);
            Assert.Equal(new long[] { 1, 2 }, admissions["binary"].Sequences);
            Assert.Equal(
                2L,
                await CountAsync(
                    connection,
                    transaction,
                    "SELECT COUNT(*) FROM `LongDictionary` WHERE `Input` IS NULL",
                    cancellationToken));

            Assert.Equal(
                5L,
                await CountAsync(
                    connection,
                    transaction,
                    "SELECT COUNT(*) FROM `LongDictionary`",
                    cancellationToken));

            var preserved = await RowsAsync(
                connection,
                transaction,
                """
                SELECT `Sequence`,LENGTH(`Input`),RIGHT(`Input`,1) FROM `LongDictionary`
                WHERE `Sequence` IN (1,2) ORDER BY `Sequence`
                """,
                [],
                cancellationToken);

            Assert.Equal(2, preserved.Count);
            Assert.All(
                preserved,
                row => Assert.Equal(
                    firstLong.Length,
                    Convert.ToInt32(row[1], CultureInfo.InvariantCulture)));

            Assert.Equal("A", preserved[0][2]);
            Assert.Equal("B", preserved[1][2]);
            Assert.Empty(
                await RowsAsync(
                    connection,
                    transaction,
                    """
                    SELECT c.`Scope`,c.`Id`
                    FROM `LongDictionary` d STRAIGHT_JOIN `DictionaryChildren` c FORCE INDEX (`OwnerLookup`)
                    ON c.`Owner`=d.`Input` WHERE d.`Input` IS NOT NULL
                    """,
                    [],
                    cancellationToken));

            Assert.Equal(
                "6E756C007461696C",
                Assert
                    .Single(
                        await RowsAsync(
                            connection,
                            transaction,
                            "SELECT HEX(`Input`) FROM `CaseDictionary` WHERE `Sequence`=7",
                            [],
                            cancellationToken))[0]);

            Assert.Equal(
                s_expectedString410042410062,
                (await RowsAsync(
                    connection,
                    transaction,
                    "SELECT HEX(`Input`) FROM `BinaryDictionary` ORDER BY `Sequence`",
                    [],
                    cancellationToken))
                .Select(row => (string)row[0]!));

            var work = new List<object>();
            foreach (var size in new[] { (Children: 4, LastInput: 4L), (Children: 10, LastInput: 8L) })
            {
                const string? sql = """
                    SELECT c.`Scope`,c.`Id`
                    FROM `CaseDictionary` d STRAIGHT_JOIN `DictionaryChildren` c FORCE INDEX (`OwnerLookup`) ON
                    c.`Owner`=d.`Input`
                    WHERE d.`Input` IS NOT NULL AND d.`Sequence`<=@last AND c.`Id`<=@children
                    ORDER BY c.`Scope`,c.`Id`
                    """;

                var parameters = new[] { Parameter("last", size.LastInput), Parameter("children", size.Children) };
                var plan = await RowsAsync(
                    connection,
                    transaction,
                    $$"""
                    EXPLAIN {{sql}}
                    """,
                    parameters,
                    cancellationToken);

                _output.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            size.Children,
                            size.LastInput,
                            plan,
                        }));

                var childPlan = Assert.Single(plan, row => Equals(row[2], "c"));
                Assert.Equal("OwnerLookup", childPlan[5]);
                Assert.Contains(
                    Convert.ToString(childPlan[3], CultureInfo.InvariantCulture),
                    s_expectedStringRefEqRefRange);

                var before = await HandlersAsync(connection, transaction, cancellationToken);
                var actual = await RowsAsync(connection, transaction, sql, parameters, cancellationToken);
                var after = await HandlersAsync(connection, transaction, cancellationToken);
                var direct = await DirectChildrenAsync(
                    connection,
                    transaction,
                    size.Children,
                    (int)size.LastInput,
                    cancellationToken);

                Assert.Equal(JsonSerializer.Serialize(direct), JsonSerializer.Serialize(actual));
                var reads = after.Sum(pair => pair.Value - before[pair.Key]);
                _output.WriteLine(
                    JsonSerializer.Serialize(
                        new
                        {
                            size.Children,
                            size.LastInput,
                            reads,
                            matchedCompleteKeys = actual,
                        }));

                Assert.InRange(reads, 0L, 16L * (size.Children + size.LastInput) + 64L);
                work.Add(
                    new
                    {
                        size.Children,
                        size.LastInput,
                        plan,
                        handlers = after.ToDictionary(
                            pair => pair.Key,
                            pair => pair.Value - before[pair.Key]),
                        matchedCompleteKeys = actual,
                    });
            }

            await ExecuteAsync(
                connection,
                transaction,
                """
                CREATE TEMPORARY TABLE `DictionaryAssociations` (`Parent` BIGINT NOT NULL,`Orientation`
                BIGINT NOT NULL,`Occurrence` BIGINT NOT NULL,`Sequence` BIGINT NOT NULL,PRIMARY KEY
                (`Parent`,`Orientation`,`Occurrence`)) ENGINE=InnoDB
                """,
                [],
                cancellationToken);

            await ExecuteAsync(
                connection,
                transaction,
                """
                INSERT INTO `DictionaryAssociations` (`Parent`,`Orientation`,`Occurrence`,`Sequence`)
                VALUES (101,1,0,1),(102,2,1,1),(103,1,0,3),(104,1,0,5)
                """,
                [],
                cancellationToken);

            var associated = await RowsAsync(
                connection,
                transaction,
                """
                SELECT a.`Parent`,a.`Orientation`,a.`Occurrence`,c.`Scope`,c.`Id`
                FROM `DictionaryAssociations` a JOIN `CaseDictionary` d ON d.`Sequence`=a.`Sequence`
                JOIN `DictionaryChildren` c FORCE INDEX (`OwnerLookup`) ON c.`Owner`=d.`Input`
                ORDER BY a.`Parent`,a.`Orientation`,a.`Occurrence`,c.`Scope`,c.`Id`
                """,
                [],
                cancellationToken);

            var directAssociated = await RowsAsync(
                connection,
                transaction,
                """
                SELECT 101 AS p,1 AS o,0 AS n,c.`Scope`,c.`Id` FROM `DictionaryChildren` c
                WHERE c.`Owner`=@alpha UNION ALL SELECT 102,2,1,c.`Scope`,c.`Id` FROM `DictionaryChildren` c
                WHERE c.`Owner`=@alpha UNION ALL SELECT 103,1,0,c.`Scope`,c.`Id` FROM `DictionaryChildren` c
                WHERE c.`Owner`=@expansion UNION ALL SELECT 104,1,0,c.`Scope`,c.`Id`
                FROM `DictionaryChildren` c WHERE c.`Owner`=@left ORDER BY 1,2,3,4,5
                """,
                [
                    Parameter("alpha", "Alpha"), Parameter("expansion", "\u00df"),
                    Parameter("left", "left"),
                ],
                cancellationToken);

            Assert.Equal(JsonSerializer.Serialize(directAssociated), JsonSerializer.Serialize(associated));
            Assert.Equal(8, associated.Count);
            var continuity = Assert.Single(
                await RowsAsync(
                    connection,
                    transaction,
                    "SELECT @@in_transaction,CONNECTION_ID(),@@sql_mode,@@old_mode,@@max_sort_length",
                    [],
                    cancellationToken));

            Assert.Equal(1L, Convert.ToInt64(continuity[0], CultureInfo.InvariantCulture));
            Assert.Equal(
                Convert.ToInt64(runtime[5], CultureInfo.InvariantCulture),
                Convert.ToInt64(continuity[1], CultureInfo.InvariantCulture));

            Assert.Equal(runtime[1], continuity[2]);
            Assert.Equal(runtime[2], continuity[3]);
            Assert.Equal(runtime[3], continuity[4]);
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        runtime,
                        childHeader,
                        schemas,
                        admissions,
                        ordinaryDuplicate = 1062,
                        ordinaryWarnings,
                        work,
                        associations = associated,
                        attemptedRows = 36,
                    }));

            await host.RollbackAsync(cancellationToken);
            transaction = null;
            foreach (var table in tables.Take(5))
            {
                Assert.Equal(
                    0L,
                    await CountAsync(
                        connection,
                        null,
                        $$"""SELECT COUNT(*) FROM `{{table}}`""",
                        cancellationToken));
            }

            Assert.Equal(
                0L,
                await CountAsync(
                    connection,
                    null,
                    "SELECT COUNT(*) FROM `DictionaryAssociations`",
                    cancellationToken));

            Assert.Equal(
                10L,
                await CountAsync(
                    connection,
                    null,
                    "SELECT COUNT(*) FROM `DictionaryChildren`",
                    cancellationToken));
        }
        catch (Exception failure)
        {
            primary = failure;
        }
        finally
        {
            using var cleanup = TestExecutionPolicy.CreateCleanupWatchdog();
            foreach (var table in tables.Reverse())
            {
                var failure = await Record.ExceptionAsync(async () => await ExecuteAsync(
                    connection,
                    transaction,
                    $$"""DROP TEMPORARY TABLE IF EXISTS `{{table}}`""",
                    [],
                    cleanup.Token));

                if (failure is not null)
                {
                    primary = primary is null
                        ? failure
                        : new AggregateException(primary, failure);
                }
            }
        }

        GraphReadCleanup.Throw(primary);

        // Assert
        Assert.Equal(0L, await CountAsync(connection, null, "SELECT @@in_transaction", cancellationToken));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>
    /// Records an unavailable research candidate while consuming the actual native indexed reference.
    /// </summary>
    private async Task AssertMySqlCandidateRejectionAsync(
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
            CREATE TEMPORARY TABLE `MySqlDictionaryReference` (`Id` BIGINT NOT NULL PRIMARY KEY,`Owner`
            VARCHAR(96) CHARACTER
            SET utf8mb4 COLLATE utf8mb4_unicode_ci NULL,KEY `OwnerLookup` (`Owner`)) ENGINE=InnoDB
            """,
            [],
            cancellationToken);

        try
        {
            string[] owners = ["Alpha", "alpha", "ss", "\u00df"];

            for (var index = 0; index < owners.Length; index++)
            {
                await ExecuteAsync(
                    connection,
                    transaction,
                    """INSERT INTO `MySqlDictionaryReference` (`Id`,`Owner`) VALUES (@id,@owner)""",
                    [Parameter("id", index + 1L), Parameter("owner", owners[index])],
                    cancellationToken);
            }

            // WHY: This research form needs unprefixed, lossless LONGTEXT uniqueness. MySQL's
            // real rejection is qualification evidence; it must not become a skipped target.
            var rejected = await Record.ExceptionAsync(() => ExecuteAsync(
                connection,
                transaction,
                """
                CREATE TEMPORARY TABLE `MySqlLongDictionaryCandidate` (`Input` LONGTEXT NULL,UNIQUE KEY
                `InputIdentity` (`Input`)) ENGINE=InnoDB
                """,
                [],
                cancellationToken));

            var caseRows = await RowsAsync(
                connection,
                transaction,
                """
                SELECT `Id` FROM `MySqlDictionaryReference` FORCE INDEX (`OwnerLookup`) WHERE `Owner`=@value
                ORDER BY `Id`
                """,
                [Parameter("value", "ALPHA")],
                cancellationToken);

            var expansionRows = await RowsAsync(
                connection,
                transaction,
                """
                SELECT `Id` FROM `MySqlDictionaryReference` FORCE INDEX (`OwnerLookup`) WHERE `Owner`=@value
                ORDER BY `Id`
                """,
                [Parameter("value", "\u00df")],
                cancellationToken);

            var active = await MySqlTestSessionFacts.ReadTransactionActiveAsync(context, cancellationToken);
            Assert.Equal(
                1170,
                Assert.IsType<MySqlException>(rejected)
                    .Number);

            Assert.Equal(
                new long[] { 1, 2 },
                caseRows.Select(row =>
                    Convert.ToInt64(row[0], CultureInfo.InvariantCulture)));

            Assert.Equal(
                new long[] { 3, 4 },
                expansionRows.Select(row =>
                    Convert.ToInt64(row[0], CultureInfo.InvariantCulture)));

            Assert.True(active);
            _output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        candidate = "unprefixed-longtext-unique",
                        qualification = "native-rejected",
                        error = 1170,
                        reference = "native-indexed-equality",
                        caseRows,
                        expansionRows,
                        active,
                    }));
        }
        finally
        {
            await ExecuteAsync(
                connection,
                transaction,
                "DROP TEMPORARY TABLE IF EXISTS `MySqlLongDictionaryCandidate`",
                [],
                CancellationToken.None);

            await ExecuteAsync(
                connection,
                transaction,
                "DROP TEMPORARY TABLE `MySqlDictionaryReference`",
                [],
                CancellationToken.None);
        }
    }

    private static MySqlParameter Parameter(
        string name,
        object? value
    ) => new(
        $$"""@{{name}}""",
        true switch
        {
            _ when value is byte[] => MySqlDbType.Blob,
            _ when value is string or null => MySqlDbType.LongText,
            _ => MySqlDbType.Int64,
        }) { Value = value ?? DBNull.Value };

    private static async Task<Admission> AdmitAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string table,
        IReadOnlyList<Input> inputs,
        CancellationToken cancellationToken
    )
    {
        var parameters = inputs
            .SelectMany((input, index) =>
                new[] { Parameter("s" + index, input.Sequence), Parameter("v" + index, input.Value) })
            .ToArray();

        var sql = $$"""
            INSERT IGNORE INTO `{{table}}` (`Sequence`,`Input`) VALUES {{
                string.Join(
                    ',',
                    Enumerable
                        .Range(0, inputs.Count)
                        .Select(index => $$"""(@s{{index}},@v{{index}})"""))
            }} RETURNING `Sequence`
            """;

        var sequences = new List<long>();
        int affected;
        await using (var command = Command(connection, transaction, sql, parameters))
        {
            await using var native = Assert.IsType<MySqlDataReader>(
                await command.ExecuteReaderAsync(cancellationToken));

            Assert.Equal(1, native.FieldCount);
            Assert.Equal("Sequence", native.GetName(0));
            while (await native.ReadAsync(cancellationToken))
            {
                sequences.Add(native.GetInt64(0));
            }

            Assert.False(await native.NextResultAsync(cancellationToken));
            affected = native.RecordsAffected;
        }

        var warnings = await WarningsAsync(connection, transaction, cancellationToken);
        Assert.All(warnings, warning => Assert.Equal(1062, warning.Code));
        var count = await CountAsync(
            connection,
            transaction,
            $$"""SELECT COUNT(*) FROM `{{table}}`""",
            cancellationToken);

        Assert.Equal(sequences.Count, count);

        return new Admission(sequences, affected, warnings, count);
    }

    private static async Task<IReadOnlyList<Warning>> WarningsAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        CancellationToken cancellationToken
    )
    {
        var rows = await RowsAsync(connection, transaction, "SHOW WARNINGS", [], cancellationToken);

        return rows
            .Select(row => new Warning(
                (string)row[0]!,
                Convert.ToInt32(row[1], CultureInfo.InvariantCulture),
                (string)row[2]!))
            .ToArray();
    }

    private static async Task<object> RequireSchemaAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string table,
        CancellationToken cancellationToken
    )
    {
        var create = await RowsAsync(
            connection,
            transaction,
            $$"""SHOW CREATE TABLE `{{table}}`""",
            [],
            cancellationToken);

        var ddl = Assert.IsType<string>(
            Assert
                .Single(create)[1]);

        Assert.Contains("ENGINE=InnoDB", ddl, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("USING HASH", ddl, StringComparison.OrdinalIgnoreCase);
        var columns = await RowsAsync(
            connection,
            transaction,
            $$"""SHOW FULL COLUMNS FROM `{{table}}`""",
            [],
            cancellationToken);

        Assert.Equal(s_expectedStringSequenceInput, columns.Select(row => (string)row[0]!));
        Assert.Equal("YES", columns[1][3]);
        var indexes = await RowsAsync(
            connection,
            transaction,
            $$"""SHOW INDEX FROM `{{table}}`""",
            [],
            cancellationToken);

        Assert.Equal(2, indexes.Count);
        Assert.All(indexes, row => Assert.Null(row[7]));
        var identity = Assert.Single(indexes, row => Equals(row[2], "InputIdentity"));
        Assert.Equal(0L, Convert.ToInt64(identity[1], CultureInfo.InvariantCulture));
        Assert.Equal("Input", identity[4]);

        return new
        {
            create,
            columns,
            indexes,
        };
    }

    private static async Task RequireNativeEqualityAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        string column,
        object first,
        object second,
        bool expected,
        CancellationToken cancellationToken,
        long child = 1
    )
    {
        var sql = $$"""
            SELECT c.`{{column}}` <=> @first,c.`{{column}}` <=> @second FROM `DictionaryChildren` c
            WHERE c.`Scope`=7 AND c.`Id`=@child
            """;

        var values = Assert.Single(
            await RowsAsync(
                connection,
                transaction,
                sql,
                [Parameter("first", first), Parameter("second", second), Parameter("child", child)],
                cancellationToken));

        Assert.Equal(1L, Convert.ToInt64(values[0], CultureInfo.InvariantCulture));
        Assert.Equal(
            expected
                ? 1L
                : 0L,
            Convert.ToInt64(values[1], CultureInfo.InvariantCulture));
    }

    private static Task<IReadOnlyList<object?[]>> DirectChildrenAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        int children,
        int lastInput,
        CancellationToken cancellationToken
    )
    {
        var values = new[]
        {
            "Alpha",
            "alpha",
            "\u00df",
            "ss",
            "left",
            "right",
            "nul\0tail",
            "nul\0tail",
        };

        var parameters = values
            .Take(lastInput)
            .Select((value, index) => Parameter("v" + index, value))
            .Append(Parameter("children", children))
            .ToArray();

        var sql = $$"""
            SELECT c.`Scope`,c.`Id` FROM `DictionaryChildren` c WHERE c.`Id`<=@children AND ({{
                string.Join(
                    " OR ",
                    Enumerable
                        .Range(0, lastInput)
                        .Select(index => $$"""c.`Owner`=@v{{index}}"""))
            }})
            ORDER BY c.`Scope`,c.`Id`
            """;

        return RowsAsync(connection, transaction, sql, parameters, cancellationToken);
    }

    private static async Task<IReadOnlyDictionary<string, long>> HandlersAsync(
        MySqlConnection connection,
        MySqlTransaction transaction,
        CancellationToken cancellationToken
    )
    {
        var rows = await RowsAsync(
            connection,
            transaction,
            "SHOW SESSION STATUS LIKE 'Handler_read%'",
            [],
            cancellationToken);

        return rows.ToDictionary(
            row => (string)row[0]!,
            row => Convert.ToInt64(row[1], CultureInfo.InvariantCulture),
            StringComparer.Ordinal);
    }

    private static async Task<IReadOnlyList<object?[]>> RowsAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        IReadOnlyList<MySqlParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(connection, transaction, sql, parameters);
        await using var native = Assert.IsType<MySqlDataReader>(await command.ExecuteReaderAsync(cancellationToken));
        var rows = new List<object?[]>();
        while (await native.ReadAsync(cancellationToken))
        {
            var row = new object?[native.FieldCount];
            for (var index = 0; index < row.Length; index++)
            {
                row[index] = native.IsDBNull(index)
                    ? null
                    : native.GetValue(index);
            }

            rows.Add(row);
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return rows;
    }

    private static async Task<long> CountAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken
    )
    {
        var row = Assert.Single(await RowsAsync(connection, transaction, sql, [], cancellationToken));

        return Convert.ToInt64(row[0], CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        IReadOnlyList<MySqlParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = Command(connection, transaction, sql, parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static MySqlCommand Command(
        MySqlConnection connection,
        MySqlTransaction? transaction,
        string sql,
        IReadOnlyList<MySqlParameter> parameters
    )
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddRange(
            parameters
                .Select(parameter => new MySqlParameter(
                    parameter.ParameterName,
                    parameter.MySqlDbType) { Value = parameter.Value })
                .ToArray());

        return command;
    }

    private sealed record Input(
        long Sequence,
        object? Value
    );

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record Warning(
        string Level,
        int Code,
        string Message
    );

    // WHY: System.Text.Json reads these properties for the diagnostic report.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record Admission(
        IReadOnlyList<long> Sequences,
        int RecordsAffected,
        IReadOnlyList<Warning> Warnings,
        long Count
    );
}
