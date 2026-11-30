namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphWorksetPhysicalIdentityTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphWorksetPhysicalIdentityTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsync_PropertyLatin1BinaryCollation_OverridesUtf8Mb4ModelDefaultsInTemporaryIdentity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigurePropertyLatin1,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedCaseVariantsAsync(context, cancellationToken);
        var source = await ColumnFactsAsync(context, "ConvertedNodes", "Id", cancellationToken);
        _output.WriteLine("Actual source column: " + source);
        RequireColumn(source, "latin1|latin1_bin");
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7);

        var caseExists = await graph.ContainsNodeAsync(new NativeCode("Case"), cancellationToken);
        var upperExists = await graph.ContainsNodeAsync(new NativeCode("CASE"), cancellationToken);
        var modelCharset = context
            .GetService<IDesignTimeModel>()
            .Model
            .FindAnnotation("Doka:MySql:CharSet")
            ?.Value as string;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(graph.Binding, execution, true, cancellationToken);
        long added = -1;
        NativeCode[] frontier = [];
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var workset = await MySqlGraphTemporaryWorkset<NativeCode>.CreateAsync(
                session,
                GraphInstanceKey.Of(7L),
                cancellationToken);

            await workset.SeedAsync(new NativeCode("Start"), cancellationToken);
            await GraphTemporaryWorksetTests.DrainAsync(workset, 8, cancellationToken);
            added = await workset.AddNextBatchAsync(
                new NativeCode[] { new("Case"), new("CASE") },
                cancellationToken);

            await workset.AdvanceAsync(cancellationToken);
            frontier = await GraphTemporaryWorksetTests.DrainAsync(workset, 8, cancellationToken);
        });

        // Assert
        Assert.Equal("utf8mb4", modelCharset);
        Assert.Equal("latin1|latin1_bin", source);
        Assert.True(caseExists);
        Assert.True(upperExists);
        Assert.Null(error);
        Assert.Equal(2, added);
        Assert.Equal(new[] { new NativeCode("Case"), new NativeCode("CASE") }, frontier);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateAsync_InstalledColumnCollationDrift_PreservesSourceIdentityOrRejectsBeforeOwnerClaim(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureInstalledBinary,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await SeedCaseVariantsAsync(context, cancellationToken);
        var source = await ColumnFactsAsync(context, "ConvertedNodes", "Id", cancellationToken);
        RequireColumn(source, "utf8mb4|utf8mb4_bin");
        var before = await KeyShapeAsync(context, "IdentityWorkNext", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE `IdentityWorkNext` MODIFY COLUMN `K0` varchar(64) CHARACTER SET utf8mb4 COLLATE
            utf8mb4_unicode_ci NOT NULL
            """,
            cancellationToken);

        var after = await KeyShapeAsync(context, "IdentityWorkNext", cancellationToken);
        var next = await ColumnFactsAsync(context, "IdentityWorkNext", "K0", cancellationToken);
        _output.WriteLine("Actual source column: " + source + "; actual Next column after drift: " + next);
        RequireColumn(next, "utf8mb4|utf8mb4_unicode_ci");
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7);

        var caseExists = await graph.ContainsNodeAsync(new NativeCode("Case"), cancellationToken);
        var upperExists = await graph.ContainsNodeAsync(new NativeCode("CASE"), cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1000 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(graph.Binding, execution, true, cancellationToken);
        long added = -1;
        NativeCode[] frontier = [];
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var workset = await MySqlGraphInstalledWorkset<NativeCode>.CreateAsync(
                session,
                GraphInstanceKey.Of(7L),
                cancellationToken);

            await workset.SeedAsync(new NativeCode("Start"), cancellationToken);
            await GraphTemporaryWorksetTests.DrainAsync(workset, 8, cancellationToken);
            added = await workset.AddNextBatchAsync(
                new NativeCode[] { new("Case"), new("CASE") },
                cancellationToken);

            await workset.AdvanceAsync(cancellationToken);
            frontier = await GraphTemporaryWorksetTests.DrainAsync(workset, 8, cancellationToken);
        });

        // Assert
        Assert.Equal("utf8mb4|utf8mb4_bin", source);
        Assert.Equal("utf8mb4|utf8mb4_unicode_ci", next);
        Assert.NotEmpty(before);
        Assert.Equal(before, after);
        Assert.Contains(before, row => row.StartsWith("I|PRIMARY|", StringComparison.Ordinal));
        Assert.Contains(before, row => row.StartsWith("F|", StringComparison.Ordinal));
        Assert.True(caseExists);
        Assert.True(upperExists);

        if (error is GraphQueryException { Reason: GraphQueryFailureReason.UnsupportedCombination })
        {
            Assert.DoesNotContain(
                database.Probe.Commands,
                command =>
                    command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        }
        else
        {
            Assert.Null(error);
            Assert.Equal(2, added);
            Assert.Equal(new[] { new NativeCode("Case"), new NativeCode("CASE") }, frontier);
        }

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Exercises a column override independently of the ordinary UTF-8 test database defaults.</summary>

    // WHY: Deliberately different column metadata exposes accidental reuse of model defaults when
    // copying native identity into worksets; both case-distinct keys must survive that copy.
    private static void ConfigurePropertyLatin1(
        ModelBuilder model
    ) => ConfigureBinary(model, "latin1_bin");

    private static void ConfigureInstalledBinary(
        ModelBuilder model
    )
    {
        ConfigureBinary(model, "utf8mb4_bin");
        model.HasGraph<NativeConvertedGraph>(graph => graph.UseInstalledWorksets("IdentityWork"));
    }

    private static void ConfigureBinary(
        ModelBuilder model,
        string collation
    )
    {
        NativeGraphDefinitions.ConfigureConverted(model);
        model.HasCharSet("utf8mb4");
        model
            .Entity<NativeConvertedNode>()
            .Property(row => row.Id)
            .UseCollation(collation);

        model
            .Entity<NativeConvertedEdge>()
            .Property(row => row.From)
            .UseCollation(collation);

        model
            .Entity<NativeConvertedEdge>()
            .Property(row => row.To)
            .UseCollation(collation);
    }

    private static async Task SeedCaseVariantsAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            "INSERT INTO `NativeGraphs` (`Id`) VALUES ({0})",
            new object[] { 7L },
            cancellationToken);

        // WHY: Native parameter inserts exercise database identity without EF's tracker merging aliases.
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `ConvertedNodes` (`StorageId`, `GraphId`, `Id`)
            VALUES ({0}, {1}, {2}), ({3}, {4}, {5}), ({6}, {7}, {8})
            """,
            new object[]
            {
                1L,
                7L,
                "Start",
                2L,
                7L,
                "Case",
                3L,
                7L,
                "CASE",
            },
            cancellationToken);
    }

    private static async Task<string> ColumnFactsAsync(
        NativeContext context,
        string table,
        string column,
        CancellationToken cancellationToken
    )
    {
        var rows = await ReadSchemaAsync(
            context,
            """
            SELECT CONCAT(CHARACTER_SET_NAME, '|', COLLATION_NAME)
            FROM information_schema.COLUMNS
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table AND COLUMN_NAME = @column
            """,
            table,
            column,
            cancellationToken);

        return rows.Single();
    }

    private static Task<string[]> KeyShapeAsync(
        NativeContext context,
        string table,
        CancellationToken cancellationToken
    ) => ReadSchemaAsync(
        context,
        """
        SELECT CONCAT('I|', INDEX_NAME, '|', SEQ_IN_INDEX, '|', COLUMN_NAME, '|', COALESCE(SUB_PART, 0),
        '|', NON_UNIQUE, '|', INDEX_TYPE) AS shape
        FROM information_schema.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table
        UNION ALL
        SELECT CONCAT('F|', CONSTRAINT_NAME, '|', ORDINAL_POSITION, '|', COLUMN_NAME, '|',
        REFERENCED_TABLE_NAME, '|', REFERENCED_COLUMN_NAME) AS shape
        FROM information_schema.KEY_COLUMN_USAGE
        WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @table AND REFERENCED_TABLE_NAME IS NOT NULL
        ORDER BY shape
        """,
        table,
        null,
        cancellationToken);

    private static async Task<string[]> ReadSchemaAsync(
        NativeContext context,
        string sql,
        string table,
        string? column,
        CancellationToken cancellationToken
    )
    {
        var opened = context.Database.GetDbConnection()
            .State is not ConnectionState.Open;

        if (opened)
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
        }

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = sql;
            command.Parameters.Add(new MySqlParameter("@table", table));

            if (column is not null)
            {
                command.Parameters.Add(new MySqlParameter("@column", column));
            }

            List<string> values = [];
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                values.Add(reader.GetString(0));
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            return values.ToArray();
        }
        finally
        {
            if (opened)
            {
                await context.Database.CloseConnectionAsync();
            }
        }
    }

    private static void RequireColumn(
        string actual,
        string expected
    )
    {
        if (!StringComparer.Ordinal.Equals(actual, expected))
        {
            throw new InvalidOperationException(
                "The physical identity fixture requires column "
                + expected
                + " but the server created "
                + actual
                + ".");
        }
    }
}
