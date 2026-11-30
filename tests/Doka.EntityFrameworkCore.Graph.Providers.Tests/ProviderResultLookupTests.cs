namespace Doka.Graph.Providers.Tests;

/// <summary>Observes owned lookup tuples and native access eligibility during public consumption.</summary>
public sealed class ProviderResultLookupTests
{
    private static readonly string[] s_expectedProviderResultLookup1 = ["S0", "T0", "E0", "Kind"];

    private static readonly string[] s_expectedProviderResultLookup2 =
        ["Owner", "ResultVisited", "ResultCurrent", "ResultNext"];

    private readonly ProviderDatabaseFixture _fixture;

    public ProviderResultLookupTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Pairs selected primary native targets with temporary and installed result storage.</summary>
    public static TheoryData<string, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            foreach (var target in PrimaryTargets())
            {
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Combines actual native providers with independently malformed text-key access paths.</summary>
    public static TheoryData<string, string> DriftCases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            foreach (var target in PrimaryTargets())
            {
                foreach (var drift in new[]
                    {
                        "missing",
                        "unique",
                        "filtered",
                        "descending",
                        "collation",
                        "extra",
                    })
                {
                    cases.Add(target.Alias, drift);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets the selected primary native targets for the composite-key column-order drift.</summary>
    public static TheoryData<string> OrderDriftCases
    {
        get
        {
            var cases = new TheoryData<string>();

            foreach (var target in PrimaryTargets())
            {
                cases.Add(target.Alias);
            }

            return cases;
        }
    }

    /// <summary>Finds the fixed-key access path of a scalar integer key.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReachableFrom_LongKey_FindsTheOwnedLookupAndPreservesCompleteKeys(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => (long)index,
            1,
            installed,
            null,
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>Finds the fixed-key access path of a GUID key.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReachableFrom_GuidKey_FindsTheOwnedLookupAndPreservesCompleteKeys(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new Guid(index, 0, 0, new byte[8]),
            1,
            installed,
            null,
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>Finds the fixed-key access path of a converted text key.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReachableFrom_TextKey_FindsTheOwnedLookupAndPreservesCompleteKeys(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new LookupTextKey("key-" + index),
            1,
            installed,
            null,
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>Finds the fixed-key access path of a two-component key.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReachableFrom_CompositeKey_FindsTheOwnedLookupAndPreservesCompleteKeys(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new LookupCompositeKey(17L, new Guid(index, 0, 0, new byte[8])),
            2,
            installed,
            null,
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>Preserves wide identities with long common prefixes without a lookup index.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ReachableFrom_WideKey_PreservesWideIdentitiesWithLongCommonPrefixes(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new string('x', 5000) + index,
            0,
            installed,
            null,
            cancellationToken);

        // Act
        var reached = await lookup.ReachAsync(cancellationToken);

        // Assert
        AssertReached(lookup, reached);
    }

    /// <summary>Rejects native text-key index drift before publishing a result root and releases operation rows.</summary>
    [Theory]
    [MemberData(nameof(DriftCases))]
    public async Task ReachableFrom_InstalledTextKeyIndexDrift_IsRejectedBeforePublication(
        string target,
        string drift
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new LookupTextKey("key-" + index),
            1,
            true,
            drift,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => lookup.ReachAsync(cancellationToken));
        var installedRows = await InstalledRowsAsync(lookup.Host, cancellationToken);

        // Assert
        AssertDriftRejected(lookup, failure, installedRows);
    }

    /// <summary>Rejects a reordered composite-key index before publishing a result root and releases operation rows.</summary>
    [Theory]
    [MemberData(nameof(OrderDriftCases))]
    public async Task ReachableFrom_InstalledCompositeKeyOrderDrift_IsRejectedBeforePublication(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var resources = new GraphTestResources();
        var lookup = await ArrangeAsync(
            resources,
            target,
            static index => new LookupCompositeKey(17L, new Guid(index, 0, 0, new byte[8])),
            2,
            true,
            "order",
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => lookup.ReachAsync(cancellationToken));
        var installedRows = await InstalledRowsAsync(lookup.Host, cancellationToken);

        // Assert
        AssertDriftRejected(lookup, failure, installedRows);
    }

    /// <summary>Qualifies secondary SQL Server schema generation without claiming a native engine execution.</summary>
    [Fact]
    public void GetService_SqlServerOfflineDdlDeclares_CompleteNonuniqueLookupKeys()
    {
        // Arrange
        var options = new DbContextOptionsBuilder<InstalledResultLookupContext<Guid>>()
            .UseSqlServer(
                "Server=unused;Database=LookupOffline;Integrated Security=true",
                native => native.UseGraphs())
            .Options;

        var probe = new ResultLookupProbe(new ProviderTarget("sqlserver-offline", null, 17), 1, true);
        using var host = new InstalledResultLookupContext<Guid>(options, probe);

        // Act
        var model = host.GetService<IDesignTimeModel>()
            .Model;

        var operations = host
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, model.GetRelationalModel());

        var indexes = operations
            .OfType<CreateIndexOperation>()
            .Where(index => index.Table == "LookupWorkResultVisited")
            .ToArray();

        var script = host.Database.GenerateCreateScript();

        // Assert
        Assert.Contains(
            indexes,
            index => index.Columns.SequenceEqual(new[] { "K0" })
                && index is { IsUnique: false, Filter: null });

        Assert.Equal(3, indexes.Length);
        Assert.DoesNotContain(indexes, index => index.Columns.SequenceEqual(s_expectedProviderResultLookup1));
        Assert.Contains(
            indexes,
            index => index
                    .Columns
                    .Take(4)
                    .SequenceEqual(
                        s_expectedProviderResultLookup1)
                && index is { IsUnique: false, Filter: null });

        Assert.Contains(
            indexes,
            index => index.Columns.SequenceEqual(
                    new[]
                    {
                        "S0",
                        "T0",
                        "E0",
                        "Kind",
                        "O0",
                        "K0",
                    })
                && index is { IsUnique: false, Filter: null });

        Assert.All(indexes, index => Assert.StartsWith("DokaLookup_", index.Name, StringComparison.Ordinal));
        Assert.Contains("CREATE INDEX [DokaLookup_", script, StringComparison.Ordinal);
        Assert.Contains("[K0] uniqueidentifier", script, StringComparison.Ordinal);
    }

    private async Task<Lookup<TKey>> ArrangeAsync<TKey>(
        GraphTestResources resources,
        string target,
        Func<int, TKey> key,
        int indexedComponents,
        bool installed,
        string? drift,
        CancellationToken cancellationToken
    )
        where TKey : notnull
    {
        var database = resources.Own(
            await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false));

        var probe = new ResultLookupProbe(database.Target, indexedComponents, installed);
        var host = resources.Own(
            installed
                ? database.CreateContext<InstalledResultLookupContext<TKey>>(options =>
                    new InstalledResultLookupContext<TKey>(options, probe))
                : database.CreateContext<ResultLookupContext<TKey>>(options =>
                    new ResultLookupContext<TKey>(options, probe)));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        resources.Own(
            await host.Database.BeginTransactionAsync(
                ProviderTarget.MutationIsolation,
                cancellationToken));

        host.AddRange(
            Enumerable
                .Range(1, 3)
                .Select(index => new ResultLookupNode<TKey>
                {
                    StorageId = index,
                    Key = key(index),
                    Part = 17,
                    GuidPart = new Guid(index, 0, 0, new byte[8]),
                }));

        host.AddRange(
            new ResultLookupEdge<TKey>
            {
                Id = 11,
                FromId = 1,
                ToId = 2,
            },
            new ResultLookupEdge<TKey>
            {
                Id = 12,
                FromId = 2,
                ToId = 3,
            },
            new ResultLookupEdge<TKey>
            {
                Id = 13,
                FromId = 3,
                ToId = 1,
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();

        if (drift is not null)
        {
            await AlterLookupAsync(host, database.Target, drift, cancellationToken);
            await RejectResultInsertsAsync(host, database.Target, cancellationToken);
        }

        probe.Enabled = true;

        return new Lookup<TKey>(
            host,
            probe,
            key,
            indexedComponents,
            host
                .Graph<ResultLookupGraph<TKey>>()
                .InGraph(1L));
    }

    private static void AssertReached<TKey>(
        Lookup<TKey> lookup,
        IReadOnlyList<TKey> reached
    )
        where TKey : notnull
    {
        Assert.Equal(2, reached.Count);
        Assert.Contains(lookup.Key(2), reached);
        Assert.Contains(lookup.Key(3), reached);
        Assert.True(lookup.Probe.ObservedResult, "No genuine owned result table reached the public native consumer.");

        if (lookup.IndexedComponents == 0)
        {
            Assert.False(lookup.Probe.ObservedLookup);
            Assert.True(lookup.Probe.ObservedReference);
        }
        else
        {
            Assert.True(
                lookup.Probe.ObservedLookup,
                "No full canonical K tuple exists in the actual native inventory.");

            Assert.True(lookup.Probe.ObservedIndexPlan, "EXPLAIN did not establish native lookup eligibility.");
        }

        Assert.Empty(lookup.Host.ChangeTracker.Entries());
    }

    private static void AssertDriftRejected<TKey>(
        Lookup<TKey> lookup,
        Exception? failure,
        long installedRows
    )
        where TKey : notnull
    {
        var rejection = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            rejection.Reason);

        Assert.Contains("lookup index inventory", rejection.Message, StringComparison.Ordinal);
        Assert.False(lookup.Probe.ObservedResult);
        Assert.Equal(0L, installedRows);
    }

    private static async Task AlterLookupAsync(
        DbContext host,
        ProviderTarget target,
        string drift,
        CancellationToken cancellationToken
    )
    {
        var model = host.GetService<IDesignTimeModel>()
            .Model;

        var row = model
            .GetEntityTypes()
            .Single(entity => entity.GetTableName() == "LookupWorkResultVisited");

        var lookup = row
            .GetIndexes()
            .Single(index => index.Properties.All(property => property.Name.StartsWith('K')));

        var sql = host.GetService<ISqlGenerationHelper>();
        var name = sql.DelimitIdentifier(lookup.GetDatabaseName()!);
        var table = sql.DelimitIdentifier(row.GetTableName()!, row.GetSchema());
        var columns = lookup
            .Properties
            .Select(property => sql.DelimitIdentifier(property.Name))
            .ToArray();

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();

        if (drift != "extra")
        {
            command.CommandText = $$"""DROP INDEX {{name}}""";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        if (drift == "missing")
        {
            return;
        }

        var key = drift == "order"
            ? string.Join(", ", columns.Reverse())
            : string.Join(", ", columns);

        key += drift switch
        {
            "descending" => " DESC",
            "collation" => $$"""

                COLLATE {{sql.DelimitIdentifier(
                    target.IsSqlite
                        ? "BINARY"
                        : "POSIX")}}
                """,
            _ => string.Empty,
        };

        command.CommandText = $$"""
            CREATE {{
                (drift == "unique"
                    ? "UNIQUE "
                    : string.Empty)
            }}INDEX {{
                (drift == "extra"
                    ? sql.DelimitIdentifier("UnexpectedLookup")
                    : name)
            }} ON {{table}}
            ({{key}}){{
                (drift == "filtered"
                    ? $$""" WHERE {{columns[0]}} IS NOT NULL"""
                    : string.Empty)
            }}
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long> InstalledRowsAsync(
        DbContext host,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            SELECT {{
                string.Join(
                    " + ",
                    s_expectedProviderResultLookup2.Select(role =>
                        $$"""(SELECT COUNT(*) FROM {{sql.DelimitIdentifier("LookupWork" + role)}})"""))
            }}
            """;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task RejectResultInsertsAsync(
        DbContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();

        if (target.IsPostgres)
        {
            command.CommandText = $$"""
                CREATE FUNCTION {{sql.DelimitIdentifier("RejectLookupWrites")}}()
                RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
                RAISE EXCEPTION 'Unexpected private result INSERT before lookup qualification'; END;
                $$
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var role in new[] { "Visited", "Current", "Next" })
        {
            // WHY: A real native rejection makes any result INSERT observable even if later
            // cleanup would remove the row. Operation-owner cleanup remains independently checked.
            command.CommandText = $$"""
                CREATE TRIGGER {{sql.DelimitIdentifier("RejectLookup" + role)}}
                BEFORE INSERT ON {{sql.DelimitIdentifier("LookupWorkResult" + role)}}{{
                    (target.IsSqlite
                        ? """
                         BEGIN SELECT RAISE(ABORT, 'Unexpected private result INSERT before lookup qualification'); END
                        """
                        : $$"""

                        FOR EACH STATEMENT EXECUTE FUNCTION {{sql.DelimitIdentifier("RejectLookupWrites")}}()
                        """)
                }}
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static IEnumerable<ProviderTarget> PrimaryTargets() => ProviderTarget
        .Selected()
        .Where(target => !target.IsSqlServer);

    /// <summary>Holds one seeded result-lookup graph and the probe that observes its native consumption.</summary>
    private sealed record Lookup<TKey>(
        ResultLookupContext<TKey> Host,
        ResultLookupProbe Probe,
        Func<int, TKey> Key,
        int IndexedComponents,
        GraphScope<long, TKey, long> Graph
    )
        where TKey : notnull
    {
        internal async Task<IReadOnlyList<TKey>> ReachAsync(
            CancellationToken cancellationToken
        ) => (await Graph
                .ReachableFrom(Key(1))
                .ToListAsync(cancellationToken))
            .Select(node => node.Key)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}

internal readonly record struct LookupCompositeKey(
    long Part,
    Guid GuidPart
);

internal readonly record struct LookupTextKey(string Value);

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ResultLookupGraph<TKey> : GraphAccess<long, TKey, long>
    where TKey : notnull;

internal class ResultLookupContext<TKey> : DbContext
    where TKey : notnull
{
    private readonly ResultLookupProbe _probe;

    public ResultLookupContext(
        DbContextOptions options,
        ResultLookupProbe probe
    )
        : base(options)
    {
        _probe = probe;
    }

    protected virtual bool Installed => false;

    protected override void OnConfiguring(
        DbContextOptionsBuilder optionsBuilder
    ) => optionsBuilder.AddInterceptors(_probe);

    protected override void OnModelCreating(
        ModelBuilder model
    )
    {
        var nodes = model.Entity<ResultLookupNode<TKey>>();
        nodes
            .ToTable("LookupNodes")
            .HasKey(row => row.StorageId);

        nodes
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        if (typeof(TKey) == typeof(LookupCompositeKey))
        {
            nodes.Ignore(row => row.Key);
        }
        else
        {
            nodes
                .Property(row => row.Key)
                .ValueGeneratedNever();

            if (typeof(TKey) == typeof(LookupTextKey))
            {
                nodes
                    .Property<LookupTextKey>(nameof(ResultLookupNode<>.Key))
                    .HasConversion(
                        new ValueConverter<LookupTextKey, string>(
                            value => value.Value,
                            value => new LookupTextKey(value)))
                    .HasMaxLength(96)
                    .UseCollation(IdentityNativeCollation.For(Database.ProviderName));
            }
        }

        var edges = model.Entity<ResultLookupEdge<TKey>>();
        edges
            .ToTable("LookupEdges")
            .HasKey(row => row.Id);

        edges
            .Property(row => row.Id)
            .ValueGeneratedNever();

        edges
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => row.FromId)
            .OnDelete(DeleteBehavior.Restrict);

        edges
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => row.ToId)
            .OnDelete(DeleteBehavior.Restrict);

        model.HasGraph<ResultLookupGraph<TKey>>(graph =>
        {
            graph
                .HasIdentity("providers.result-lookup")
                .FixedInstance(1L)
                .IsDirected()
                .IsMultigraph();

            if (typeof(TKey) == typeof(LookupCompositeKey))
            {
                var key = GraphKey.Components(
                    (LookupCompositeKey value) => new
                    {
                        value.Part,
                        value.GuidPart,
                    },
                    parts => new LookupCompositeKey(parts.Part, parts.GuidPart));

                graph.Nodes<ResultLookupNode<TKey>>(node => node.HasNodeKey(
                    key,
                    row => new
                    {
                        row.Part,
                        row.GuidPart,
                    }));
            }
            else
            {
                graph.Nodes<ResultLookupNode<TKey>>(node => node.HasNodeKey(row => row.Key));
            }

            graph.Edges<ResultLookupEdge<TKey>>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSourceReference(row => row.From)
                .HasTargetReference(row => row.To));

            if (Installed)
            {
                graph.UseInstalledWorksets("LookupWork");
            }
        });
    }
}

internal sealed class InstalledResultLookupContext<TKey> : ResultLookupContext<TKey>
    where TKey : notnull
{
    public InstalledResultLookupContext(
        DbContextOptions<InstalledResultLookupContext<TKey>> options,
        ResultLookupProbe probe
    )
        : base(options, probe) { }

    protected override bool Installed => true;
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ResultLookupNode<TKey>
    where TKey : notnull
{
    public long StorageId { get; set; }
    public TKey Key { get; set; } = default!;
    public long Part { get; set; }
    public Guid GuidPart { get; set; }
}

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ResultLookupEdge<TKey>
    where TKey : notnull
{
    public long Id { get; set; }
    public long FromId { get; set; }
    public long ToId { get; set; }
    public ResultLookupNode<TKey> From { get; set; } = null!;
    public ResultLookupNode<TKey> To { get; set; } = null!;
}

internal sealed class ResultLookupProbe
    : DbCommandInterceptor
{
    private readonly int _components;
    private readonly bool _installed;
    private readonly ProviderTarget _target;

    public ResultLookupProbe(
        ProviderTarget target,
        int components,
        bool installed
    )
    {
        _target = target;
        _components = components;
        _installed = installed;
    }

    internal bool Enabled { get; set; }
    internal bool ObservedResult { get; private set; }
    internal bool ObservedLookup { get; private set; }
    internal bool ObservedIndexPlan { get; private set; }
    internal bool ObservedReference { get; private set; }

    /// <inheritdoc />
    public override async ValueTask<InterceptionResult<DbDataReader>>
        ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
    {
        var tablePrefix = _installed
            ? "LookupWorkResult"
            : "dg_";

        if (!Enabled
            || ObservedIndexPlan
            || !command.CommandText.Contains(tablePrefix, StringComparison.Ordinal))
        {
            return result;
        }

        ObservedReference |= command.CommandText.Contains("unindexed reference lookup", StringComparison.Ordinal);
        await using var catalog = command.Connection!.CreateCommand();
        catalog.Transaction = command.Transaction;
        var schema = _installed
            ? "main"
            : "temp";

        catalog.CommandText = _target.IsSqlite
            ? $$"""
            SELECT t.name, i.name, x.name, x.seqno
            FROM {{schema}}.sqlite_master t
            LEFT JOIN {{schema}}.sqlite_master i ON i.tbl_name = t.name AND i.type = 'index'
            LEFT JOIN pragma_index_info(i.name, '{{schema}}') x ON 1 = 1
            WHERE t.type = 'table' AND t.name LIKE '{{tablePrefix}}%'
            ORDER BY t.name, i.name, x.seqno
            """
            : $$"""
            SELECT t.relname, i.relname, a.attname, k.ordinality - 1
            FROM pg_class t
            LEFT JOIN pg_index ix ON ix.indrelid = t.oid AND ix.indisvalid AND ix.indisready
            LEFT JOIN pg_class i ON i.oid = ix.indexrelid
            LEFT JOIN LATERAL unnest(ix.indkey) WITH ORDINALITY k(attnum, ordinality) ON true
            LEFT JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
            WHERE t.relnamespace = {{
                (_installed
                    ? "current_schema()::regnamespace"
                    : "pg_my_temp_schema()")
            }} AND t.relkind = 'r' AND t.relname LIKE
            '{{tablePrefix}}%'
            ORDER BY t.relname, i.relname, k.ordinality
            """;

        var indexes = new Dictionary<(string Table, string Index), List<string>>();

        await using (var reader = await catalog.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var table = reader.GetString(0);

                if (!command.CommandText.Contains(table, StringComparison.Ordinal))
                {
                    continue;
                }

                ObservedResult = true;

                if (reader.IsDBNull(1)
                    || reader.IsDBNull(2)
                    || !reader
                        .GetString(1)
                        .StartsWith(
                            _installed
                                ? "DokaLookup_"
                                : "dg_lk_",
                            StringComparison.Ordinal))
                {
                    continue;
                }

                var identity = (table, reader.GetString(1));

                if (!indexes.TryGetValue(identity, out var columns))
                {
                    indexes.Add(identity, columns = []);
                }

                columns.Add(reader.GetString(2));
            }
        }

        ObservedLookup |= indexes.Count != 0;
        var expected = Enumerable
            .Range(0, _components)
            .Select(index => "K" + index)
            .ToArray();

        foreach (var index in indexes.Where(index => _components > 0 && index.Value.SequenceEqual(expected)))
        {
            var table = Quote(index.Key.Table);
            var predicate = string.Join(" AND ", expected.Select(column => $$"""{{Quote(column)}} IS NOT NULL"""));
            await using var explain = command.Connection.CreateCommand();
            explain.Transaction = command.Transaction;
            string? previousSequentialScan = null;

            if (_target.IsPostgres)
            {
                // WHY: This proves eligibility on a deliberately tiny fixture, not a cost-model speed claim.
                explain.CommandText = "SHOW enable_seqscan";
                previousSequentialScan = Convert.ToString(
                    await explain.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);

                explain.CommandText = "SET LOCAL enable_seqscan = off";
                await explain.ExecuteNonQueryAsync(cancellationToken);
            }

            try
            {
                explain.CommandText = $$"""
                    {{
                        (_target.IsSqlite
                            ? "EXPLAIN QUERY PLAN "
                            : "EXPLAIN ")
                    }}SELECT {{string.Join(", ", expected.Select(Quote))}}
                    FROM {{table}}
                    WHERE {{predicate}}
                    """;

                await using var reader = await explain.ExecuteReaderAsync(cancellationToken);

                while (await reader.ReadAsync(cancellationToken))
                {
                    var plan = reader.GetString(
                        _target.IsSqlite
                            ? 3
                            : 0);

                    ObservedIndexPlan |= plan.Contains(index.Key.Index, StringComparison.Ordinal)
                        && plan.Contains(
                            _target.IsSqlite
                                ? "INDEX"
                                : "Index",
                            StringComparison.Ordinal);
                }
            }
            finally
            {
                if (_target.IsPostgres)
                {
                    explain.CommandText = $$"""
                        SET LOCAL enable_seqscan = {{
                            (previousSequentialScan == "off"
                                ? "off"
                                : "on")
                        }}
                        """;

                    await explain.ExecuteNonQueryAsync(cancellationToken);
                }
            }
        }

        return result;
    }

    private static string Quote(
        string name
    ) => $$"""
        "{{name.Replace("\"", "\"\"", StringComparison.Ordinal)}}"
        """;
}
