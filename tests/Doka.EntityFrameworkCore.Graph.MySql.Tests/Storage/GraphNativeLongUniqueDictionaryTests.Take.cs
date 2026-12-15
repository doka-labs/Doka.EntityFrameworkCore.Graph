namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeLongUniqueDictionaryTests
{
    private static readonly string[] s_childOwners =
    [
        "ALPHA",
        "ss",
        "left",
        "right",
        "alpha",
        "SS",
        "left",
        "right",
        new('q', 96),
        "nul\0tail",
    ];

    private static readonly string[] s_dictionaryTables =
    [
        "LongDictionary",
        "CaseDictionary",
        "PadDictionary",
        "NoPadDictionary",
        "BinaryDictionary",
        "DictionaryAssociations",
    ];

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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

        for (var index = 0; index < s_childOwners.Length; index++)
        {
            await ExecuteAsync(
                connection,
                null,
                """
                INSERT INTO `DictionaryChildren` (`Scope`,`Id`,`Owner`,`PadOwner`,`NoPadOwner`,
                `BinaryOwner`) VALUES (7,@id,@owner,'pad','pad',@bytes)
                """,
                [
                    Parameter("id", index + 1L), Parameter("owner", s_childOwners[index]),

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

        AssertChildCollations(childHeader);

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
        var schemas = new Dictionary<string, object>();
        var admissions = new Dictionary<string, Admission>();
        Exception? primary = null;

        // Act
        try
        {
            foreach (var table in s_dictionaryTables.Take(5))
            {
                var type = InputColumnType(table);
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
                    [
                        // WHY: This is a binary test value spelled as bytes, not text.
                        // ReSharper disable once UseUtf8StringLiteral
                        new Input(1, new byte[] { 65, 0, 66 }),

                        // WHY: This is a binary test value spelled as bytes, not text.
                        // ReSharper disable once UseUtf8StringLiteral
                        new Input(2, new byte[] { 65, 0, 98 }),
                    ],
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
            AssertAdmittedSequences(admissions);
            Assert.Equal(
                2L,
                await CountAsync(
                    connection,
                    transaction,
                    "SELECT COUNT(*) FROM `LongDictionary` WHERE `Input` IS NULL",
                    cancellationToken));

            Assert.Equal(
                5L,
                await CountAsync(connection, transaction, "SELECT COUNT(*) FROM `LongDictionary`", cancellationToken));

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
                row => Assert.Equal(firstLong.Length, Convert.ToInt32(row[1], CultureInfo.InvariantCulture)));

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
                    cancellationToken)).Select(row => (string)row[0]!));

            List<object> work = [];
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
                        handlers = after.ToDictionary(pair => pair.Key, pair => pair.Value - before[pair.Key]),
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

            AssertSessionContinuity(runtime, continuity);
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
            foreach (var table in s_dictionaryTables.Take(5))
            {
                Assert.Equal(
                    0L,
                    await CountAsync(connection, null, $$"""SELECT COUNT(*) FROM `{{table}}`""", cancellationToken));
            }

            Assert.Equal(
                0L,
                await CountAsync(connection, null, "SELECT COUNT(*) FROM `DictionaryAssociations`", cancellationToken));

            Assert.Equal(
                10L,
                await CountAsync(connection, null, "SELECT COUNT(*) FROM `DictionaryChildren`", cancellationToken));
        }
        catch (Exception failure)
        {
            primary = failure;
        }
        finally
        {
            using var cleanup = TestExecutionPolicy.CreateCleanupWatchdog();
            foreach (var table in s_dictionaryTables.Reverse())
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
        var inTransaction = await CountAsync(connection, null, "SELECT @@in_transaction", cancellationToken);

        // Assert
        Assert.Equal(0L, inTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static string InputColumnType(
        string table
    ) => table == "BinaryDictionary"
        ? "LONGBLOB"
        : $$"""
        LONGTEXT CHARACTER SET utf8mb4 COLLATE {{
            (table == "NoPadDictionary"
                ? "utf8mb4_unicode_nopad_ci"
                : "utf8mb4_unicode_ci")
        }}
        """;

    private static void AssertChildCollations(
        IReadOnlyList<object?[]> childHeader
    )
    {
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
    }

    private static void AssertAdmittedSequences(
        Dictionary<string, Admission> admissions
    )
    {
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
    }

    private static void AssertSessionContinuity(
        object?[] runtime,
        object?[] continuity
    )
    {
        Assert.Equal(1L, Convert.ToInt64(continuity[0], CultureInfo.InvariantCulture));
        Assert.Equal(
            Convert.ToInt64(runtime[5], CultureInfo.InvariantCulture),
            Convert.ToInt64(continuity[1], CultureInfo.InvariantCulture));

        Assert.Equal(runtime[1], continuity[2]);
        Assert.Equal(runtime[2], continuity[3]);
        Assert.Equal(runtime[3], continuity[4]);
    }
}
