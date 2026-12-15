namespace Doka.Graph.Providers.Tests;

/// <summary>Observes owned lookup tuples and native access eligibility during public consumption.</summary>
public sealed partial class ProviderResultLookupTests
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
        var database = resources.Own(await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false));

        var probe = new ResultLookupProbe(database.Target, indexedComponents, installed);
        var host = resources.Own(
            installed
                ? database.CreateContext<InstalledResultLookupContext<TKey>>(options
                    => new InstalledResultLookupContext<TKey>(options, probe))
                : database.CreateContext<ResultLookupContext<TKey>>(options
                    => new ResultLookupContext<TKey>(options, probe)));

        var sourceDrift = drift?.StartsWith("source-", StringComparison.Ordinal) == true;

        if (sourceDrift && database.Target.IsSqlite)
        {
            await CreateDriftedSourceAsync(host, drift!, cancellationToken);
        }
        else
        {
            await host.Database.EnsureCreatedAsync(cancellationToken);
        }

        if (sourceDrift && database.Target.IsPostgres)
        {
            await AlterPostgresSourceAsync(host, drift!, cancellationToken);
        }

        resources.Own(await host.Database.BeginTransactionAsync(ProviderTarget.MutationIsolation, cancellationToken));

        AddTriangle(host, key);
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();

        if (drift is not null)
        {
            if (!sourceDrift)
            {
                await AlterLookupAsync(host, database.Target, drift, cancellationToken);
            }

            // WHY: A lowercase spelling of the actual collation is an equivalent index that must produce results.
            // Temporary result storage has no installed table that a rejection trigger could guard.
            if (drift != "lowercase" && installed)
            {
                await RejectResultInsertsAsync(host, database.Target, cancellationToken);
            }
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

    /// <summary>Adds three keyed nodes connected as the directed cycle 1, 2, 3, 1.</summary>
    private static void AddTriangle<TKey>(
        DbContext host,
        Func<int, TKey> key
    )
        where TKey : notnull
    {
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
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejection.Reason);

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

        var key = drift switch
        {
            "order" => string.Join(", ", columns.Reverse()),
            "expression" => "(" + columns[0] + " || '')",
            _ => string.Join(", ", columns),
        };

        key += drift switch
        {
            "descending" => " DESC",
            "collation" => $$"""

                COLLATE {{sql.DelimitIdentifier(
                    target.IsSqlite
                        ? "BINARY"
                        : "POSIX")}}
                """,
            "rtrim" => " COLLATE RTRIM",
            "lowercase" => " COLLATE nocase",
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

    // WHY: SQLite cannot alter a column's declared type or collation in place. EF's own creation script with one
    // changed source column yields a genuine native domain that differs from the declared model.
    private static async Task CreateDriftedSourceAsync(
        DbContext host,
        string drift,
        CancellationToken cancellationToken
    )
    {
        var script = host.Database.GenerateCreateScript();
        var drifted = script.Replace(
            "\"Key\" TEXT COLLATE NOCASE",
            drift == "source-collation"
                ? "\"Key\" TEXT"
                : "\"Key\" BLOB",
            StringComparison.Ordinal);

        Assert.NotEqual(script, drifted);

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        await host.Database.OpenConnectionAsync(cancellationToken);
        command.CommandText = drifted;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    // WHY: PostgreSQL alters the declared source key column in place; each change keeps the column readable while its
    // native modifier, collation or type no longer matches the model's varchar(96) COLLATE "C" key domain.
    private static async Task AlterPostgresSourceAsync(
        DbContext host,
        string drift,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var node = host
            .Model
            .GetEntityTypes()
            .Single(entity => entity.ClrType.Name.StartsWith("ResultLookupNode", StringComparison.Ordinal));

        var table = sql.DelimitIdentifier(node.GetTableName()!);

        var type = drift switch
        {
            "source-width" => "varchar(120) COLLATE \"C\"",
            "source-collation" => "varchar(96) COLLATE \"POSIX\"",
            "source-type" => "text COLLATE \"C\"",
            _ => throw new ArgumentOutOfRangeException(nameof(drift)),
        };

        var statement = $$"""ALTER TABLE {{table}} ALTER COLUMN "Key" TYPE {{type}}""";
        await host.Database.ExecuteSqlRawAsync(statement, cancellationToken);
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
