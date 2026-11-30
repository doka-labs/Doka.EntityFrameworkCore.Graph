namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks native result lookups and lossless reference storage without timing thresholds.</summary>
public sealed class GraphSetLookupTests
{
    private static readonly bool[] s_expectedBoolTrueTrueFalseFalse = [true, true, false, false];
    private static readonly string[] s_expectedStringAb = ["A", "B"];
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Initializes the service with the borrowed Host context.</summary>
    /// <param name="fixture">The selected native database fixture.</param>
    public GraphSetLookupTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets complete scalar, Guid, composite and wide-key domains for both storage modes.</summary>
    public static TheoryData<string, string, bool> Cases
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
                foreach (var domain in new[]
                    {
                        "long",
                        "guid",
                        "composite",
                        "wide",
                        "unbounded",
                    })
                {
                    cases.Add(target.Alias, domain, false);
                    cases.Add(target.Alias, domain, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets independent corruptions of the installed result lookup inventory.</summary>
    public static TheoryData<string, string> DriftCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var drift in new[]
                    {
                        "missing",
                        "prefix",
                        "unique",
                        "hidden",
                        "extra",
                    })
                {
                    cases.Add(target.Alias, drift);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets native targets for the ordinary producer's actual per-role lookup purposes.</summary>
    public static TheoryData<string> Targets => GraphDirectReadTests.SelectedTargets;

    /// <summary>Checks exact native index tuples, EXPLAIN eligibility and full-value fallback storage.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="domain">The complete mapped coordinate domain.</param>
    /// <param name="installed">Whether result roles are migration-managed installed tables.</param>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CreateLookupAsync_ResultLookupInventoryAndNativePlan_PreserveCompleteCoordinateDomains(
        string target,
        string domain,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var graph = domain switch
        {
            "long" => typeof(NativeDirectedGraph),
            "guid" => typeof(NativeJoinedGraph),
            "composite" => typeof(NativeCompositeGraph),
            _ => typeof(GraphTemporaryWorksetTests.WorkspaceGraph),
        };

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, domain, installed);
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = GraphBinding.Create(context, graph);
        var execution =
            new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 10000 }, cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        GraphInstanceKey graphKey = domain == "composite"
            ? GraphInstanceKey.Of(new NativeScopeKey(1, 7))
            : GraphInstanceKey.Of(7L);

        await using var tables = new MySqlGraphSetTable(session, graphKey);
        var reference = domain is "wide" or "unbounded";
        string[] tuple = true switch
        {
            _ when domain == "composite" => ["K0", "K1"],
            _ when reference => ["O0", "K0"],
            _ => ["K0"],
        };

        var values = Values(domain);
        using var observation = database.Probe.Observe();

        // Act
        var address = await tables.CreateLookupAsync([tuple], cancellationToken);
        await tables.AppendAsync(address, tuple, values, cancellationToken);
        var indexes = await RowsAsync(context, $$"""SHOW INDEX FROM {{address}}""", [], cancellationToken);
        var parameters = tables
            .ReadParameters(address, cancellationToken)
            .ToList();

        List<string> predicate = [];

        for (var index = 0; index < tuple.Length; index++)
        {
            var name = "probe" + index.ToString(CultureInfo.InvariantCulture);
            parameters.Add(
                new MySqlGraphParameter(
                    name,
                    tables.Metadata.FindProperty(tuple[index])!.GetRelationalTypeMapping(),
                    values[0][index],
                    false));

            predicate.Add($$"""`lookup`.{{tables.Quote(tuple[index])}} = @{{name}}""");
        }

        var select = $$"""
            SELECT `Sequence` FROM ({{tables.RelationSql(address)}}) AS `lookup`
            WHERE {{string.Join(" AND ", predicate)}}
            """;

        var plan = await RowsAsync(
            context,
            $$"""
            {{MySqlExplainFacts.TraditionalPrefix(context)}}{{select}}
            """,
            parameters,
            cancellationToken);

        var matching = await RowsAsync(context, select, parameters, cancellationToken);
        var distinct = await RowsAsync(
            context,
            $$"""
            SELECT COUNT(*) AS `Count` FROM (SELECT {{string.Join(", ", tuple.Select(tables.Quote))}}
            FROM ({{tables.RelationSql(address)}}) AS `stored`
            GROUP BY {{string.Join(", ", tuple.Select(tables.Quote))}}) AS `distinctKeys`
            """,
            tables.ReadParameters(address, cancellationToken),
            cancellationToken);

        var echo = reference
            ? await RowsAsync(
                context,
                $$"""
                SELECT HEX(`O0`) AS `Origin`,HEX(`K0`) AS `Key`
                FROM ({{tables.RelationSql(address)}}) AS `stored` ORDER BY `Sequence`
                """,
                tables.ReadParameters(address, cancellationToken),
                cancellationToken)
            : [];

        var creates = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE",
                StringComparison.Ordinal))
            .Select(command => command.Sql)
            .ToArray();

        // WHY: Release owned set-lookup tables before checking the final native-command and retained-resource
        // results.
        // ReSharper disable once DisposeOnUsingVariable
        await tables.DisposeAsync();

        // Assert
        var lookups = indexes
            .Where(row => !Equals(row["Key_name"], "PRIMARY"))
            .ToArray();

        if (reference)
        {
            Assert.DoesNotContain(lookups, row => Equals(row["Column_name"], "O0"));
            Assert.Equal(
                values.Length,
                Convert.ToInt32(
                    Assert
                        .Single(distinct)["Count"],
                    CultureInfo.InvariantCulture));

            Assert.Equal(
                values.Select(row => Convert.ToHexString(Encoding.UTF8.GetBytes((string)row[0]!))),
                echo.Select(row => (string)row["Origin"]!));

            Assert.Equal(
                values.Select(row => Convert.ToHexString(Encoding.UTF8.GetBytes((string)row[1]!))),
                echo.Select(row => (string)row["Key"]!));

            if (!installed)
            {
                Assert.Contains("unindexed reference lookup: O0,K0", Assert.Single(creates), StringComparison.Ordinal);
            }
        }
        else
        {
            var lookup = lookups
                .GroupBy(row => (string)row["Key_name"]!)
                .Single(group =>
                    group
                        .OrderBy(row => Convert.ToInt32(row["Seq_in_index"], CultureInfo.InvariantCulture))
                        .Select(row => (string)row["Column_name"]!)
                        .SequenceEqual(tuple));

            Assert.All(
                lookup,
                row =>
                {
                    Assert.Equal(1, Convert.ToInt32(row["Non_unique"], CultureInfo.InvariantCulture));
                    Assert.Null(row["Sub_part"]);
                    Assert.Equal("BTREE", row["Index_type"]);
                });

            Assert.Contains(
                plan,
                row => Convert
                    .ToString(row["possible_keys"], CultureInfo.InvariantCulture)
                    ?
                    .Split(',')
                    .Contains(lookup.Key, StringComparer.Ordinal) is true);

            Assert.Contains(
                plan,
                row => Equals(row["key"], lookup.Key)
                    && row["type"] is "ref" or "eq_ref" or "const");

            if (installed)
            {
                var declared = lookups
                    .GroupBy(row => (string)row["Key_name"]!)
                    .ToArray();

                var endpoints = tuple
                    .Select(column => "S" + column[1..])
                    .Concat(tuple.Select(column => "T" + column[1..]))
                    .Append("Kind")
                    .ToArray();

                Assert.Equal(3, declared.Length);
                Assert.DoesNotContain(
                    declared,
                    index => index
                        .OrderBy(row => Convert.ToInt32(row["Seq_in_index"], CultureInfo.InvariantCulture))
                        .Select(row => (string)row["Column_name"]!)
                        .SequenceEqual(endpoints));

                Assert.Contains(
                    declared,
                    index => index
                        .OrderBy(row => Convert.ToInt32(row["Seq_in_index"], CultureInfo.InvariantCulture))
                        .Select(row => (string)row["Column_name"]!)
                        .Take(endpoints.Length)
                        .SequenceEqual(endpoints));
            }
        }

        Assert.Single(matching);
        Assert.Equal(
            installed
                ? 0
                : 1,
            creates.Length);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.StartsWith("ALTER TABLE", StringComparison.Ordinal)
                || command.Sql.StartsWith("CREATE INDEX", StringComparison.Ordinal));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Builds only each live role's consumed tuple while retaining the existing three roles.</summary>
    /// <param name="target">The native database target.</param>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task ToListAsync_OrdinaryReachableProducer_IndexesOnlyItsActualRolePurposes(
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

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var reached = await scope
            .ReachableFrom(1)
            .SelectConnections()
            .OrderBy(connection => connection.Node.Key)
            .ToListAsync(cancellationToken);

        var creates = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith(
                    "CREATE TEMPORARY TABLE",
                    StringComparison.Ordinal)
                && command.Sql.Contains("`Direct`", StringComparison.Ordinal))
            .Select(command => command.Sql)
            .ToArray();

        // Assert
        Assert.Equal(new long[] { 2, 3, 4, 5 }, reached.Select(connection => connection.Node.Key));
        Assert.Equal(s_expectedBoolTrueTrueFalseFalse, reached.Select(connection => connection.IsDirect));
        Assert.Equal(3, creates.Length);
        Assert.Contains("KEY `DokaLookup0` (`O0`, `K0`)", creates[0], StringComparison.Ordinal);
        Assert.Contains("KEY `DokaLookup1` (`K0`)", creates[0], StringComparison.Ordinal);
        Assert.Contains("KEY `DokaLookup0` (`K0`)", creates[1], StringComparison.Ordinal);
        Assert.DoesNotContain("DokaLookup1", creates[1], StringComparison.Ordinal);
        Assert.Contains("KEY `DokaLookup0` (`O0`, `K0`)", creates[2], StringComparison.Ordinal);
        Assert.DoesNotContain("DokaLookup1", creates[2], StringComparison.Ordinal);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Rejects incomplete, prefixed, unique, hidden and undeclared installed result indexes.</summary>
    /// <param name="target">The native database target.</param>
    /// <param name="drift">The independent native inventory corruption.</param>
    [Theory]
    [MemberData(nameof(DriftCases))]
    public async Task ToListAsync_InstalledResultLookupInventoryDrift_RejectsBeforeResultWrites(
        string target,
        string drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model, "composite", true);
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphNativeIdentityTests.SeedCompositeAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        var change = drift switch
        {
            "missing" => "DROP INDEX `DokaLookup0`",
            "prefix" => "DROP INDEX `DokaLookup0`, ADD KEY `DokaLookup0` (`K0`,`K1`(8))",
            "unique" => "DROP INDEX `DokaLookup0`, ADD UNIQUE KEY `DokaLookup0` (`K0`,`K1`)",
            "hidden" => $$"""
                ALTER INDEX `DokaLookup0` {{(database.Target.IsMariaDb ? "IGNORED" : "INVISIBLE")}}
                """,
            _ => "ADD KEY `UndeclaredResultLookup` (`Direct`)",
        };

        await context.Database.OpenConnectionAsync(cancellationToken);

        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.CommandText = $$"""
                ALTER TABLE {{
                    context
                        .GetService<ISqlGenerationHelper>()
                        .DelimitIdentifier("LookupResultVisited")
                }} {{change}}
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(1, 7))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Assert.ThrowsAsync<GraphQueryException>(() => scope.Nodes.ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, failure.Reason);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                    "INSERT INTO",
                    StringComparison.Ordinal)
                && command.Sql.Contains("LookupResult", StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "CREATE TEMPORARY TABLE",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static void Configure(
        ModelBuilder model,
        string domain,
        bool installed
    )
    {
        if (domain == "long")
        {
            NativeGraphDefinitions.ConfigureScalar(model);

            if (installed)
            {
                model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("Lookup"));
            }
        }
        else if (domain == "guid")
        {
            NativeGraphDefinitions.ConfigureJoined(model);

            if (installed)
            {
                model.HasGraph<NativeJoinedGraph>(graph => graph.UseInstalledWorksets("Lookup"));
            }
        }
        else if (domain == "composite")
        {
            NativeGraphDefinitions.ConfigureComposite(model);

            if (installed)
            {
                model.HasGraph<NativeCompositeGraph>(graph => graph.UseInstalledWorksets("Lookup"));
            }
        }
        else
        {
            model
                .Entity<GraphTemporaryWorksetTests.WorkspaceNode>()
                .ToTable("LookupWideNodes")
                .UseStorageEngine("InnoDB")
                .HasKey(row => row.StorageId);

            model
                .Entity<GraphTemporaryWorksetTests.WorkspaceNode>()
                .Property(row => row.StorageId)
                .ValueGeneratedNever();

            model
                .Entity<GraphTemporaryWorksetTests.WorkspaceNode>()
                .Property(row => row.Id)
                .IsRequired()
                .HasColumnType(
                    domain == "wide"
                        ? "varchar(760)"
                        : "longtext")
                .UseCollation("utf8mb4_bin");

            model.HasGraph<GraphTemporaryWorksetTests.WorkspaceGraph>(graph =>
            {
                graph
                    .HasIdentity("lookup.wide")
                    .IsDirected()
                    .IsMultigraph()
                    .FixedInstance(7L);

                graph.Nodes<GraphTemporaryWorksetTests.WorkspaceNode>(node => node
                    .HasNodeKey(row => row.Id)
                    .WhereSource(row => row.StorageId > 0));

                if (installed)
                {
                    graph.UseInstalledWorksets("Lookup");
                }
            });
        }
    }

    private static object?[][] Values(
        string domain
    ) => domain switch
    {
        "long" => Enumerable
            .Range(1, 128)
            .Select(index => new object?[] { (long)index })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray(),
        "guid" => Enumerable
            .Range(1, 128)
            .Select(index => new object?[]
            {
                Guid.Parse("11111111-1111-1111-1111-" + index.ToString("D12", CultureInfo.InvariantCulture)),
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray(),
        "composite" => Enumerable
            .Range(1, 128)
            .Select(index => new object?[] { 1, "node" + index.ToString(CultureInfo.InvariantCulture) })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray(),
        _ => s_expectedStringAb
            .Select(suffix => new object?[]
            {
                new string(
                    'x',
                    domain == "wide"
                        ? 759
                        : 1500)
                + suffix,
                new string(
                    'y',
                    domain == "wide"
                        ? 759
                        : 1500)
                + suffix,
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray(),
    };

    /// <summary>Reads native metadata or plans on the test's existing connection and transaction.</summary>
    internal static async Task<List<Dictionary<string, object?>>> RowsAsync(
        NativeContext context,
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        // WHY: Bind the supplied lookup parameters in their declared order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var parameterIndex = 0; parameterIndex < parameters.Count; parameterIndex++)
        {
            var parameter = parameters[parameterIndex];
            command.Parameters.Add(MySqlGraphCommand.BindNativeParameter(command, parameter));
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var native = Assert.IsType<MySqlDataReader>(reader);
        List<Dictionary<string, object?>> rows = [];

        while (await native.ReadAsync(cancellationToken))
        {
            var row = new Dictionary<string, object?>(StringComparer.Ordinal);

            for (var index = 0; index < native.FieldCount; index++)
            {
                row.Add(
                    native.GetName(index),
                    native.IsDBNull(index)
                        ? null
                        : native.GetValue(index));
            }

            rows.Add(row);
        }

        Assert.False(await native.NextResultAsync(cancellationToken));

        return rows;
    }
}
