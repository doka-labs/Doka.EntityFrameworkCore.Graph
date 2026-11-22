namespace Doka.Graph.Providers.Tests;

/// <summary>Exercises native key composition, endpoint joins, physical continuation and comparison domains.</summary>
public sealed class ProviderIdentityContractTests
{
    private static readonly string[] s_expectedProviderIdentityContract1 = ["Beta", "Gamma"];
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderIdentityContractTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets native targets paired with each independently ordered physical locator representation.</summary>
    public static TheoryData<string, string> LocatorTargets
    {
        get
        {
            var data = new TheoryData<string, string>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                foreach (var locator in new[] { "guid", "binary", "text" })
                {
                    data.Add(target.Alias, locator);
                }
            }

            return data;
        }
    }

    /// <summary>Reads composed enum/Guid identities and writes endpoint FKs through native principal joins.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AddNamedEdgeAsync_CompositeConvertedKeys_PreservePrincipalJoinReadsAndWrites(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<JoinedIdentityContext>(options => new JoinedIdentityContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var first = new JoinedIdentityKey(
            JoinedIdentityKind.User,
            new JoinedIdentityId(Guid.Parse("018dbeef-1234-4567-8901-000000000001")));

        var second = new JoinedIdentityKey(
            JoinedIdentityKind.Group,
            new JoinedIdentityId(Guid.Parse("018dbeef-1234-4567-8901-000000000002")));

        var third = new JoinedIdentityKey(
            JoinedIdentityKind.Group,
            new JoinedIdentityId(Guid.Parse("018dbeef-1234-4567-8901-000000000003")));

        host.AddRange(
            JoinedIdentityNode.Create(11, first),
            JoinedIdentityNode.Create(22, second),
            JoinedIdentityNode.Create(33, third));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var graph = host
            .Graph<JoinedIdentityGraph>()
            .InGraph(1L);

        // Act
        var added = await graph
            .Mutations()
            .AddNamedEdgeAsync(41L, new EdgeInput<JoinedIdentityKey>(first, second), cancellationToken);

        var tail = await graph
            .Mutations()
            .AddNamedEdgeAsync(42L, new EdgeInput<JoinedIdentityKey>(second, third), cancellationToken);

        var reached = await graph
            .ReachableFrom(first)
            .ToListAsync(cancellationToken);

        var persisted = await host
            .Set<JoinedIdentityEdge>()
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, added.Outcome);
        Assert.Equal(GraphAddOutcome.Added, tail.Outcome);
        Assert.Equal(
            new[] { second, third },
            reached
                .Select(node => node.Key)
                .OrderBy(key => key.Id.Value));

        Assert.Equal(new long[] { 11, 22 }, persisted.Select(row => row.FromStorageId));
        Assert.Equal(new long[] { 22, 33 }, persisted.Select(row => row.ToStorageId));
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Uses explicit shadow and private field mappings without reading CLR entity getters.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task AddNamedEdgeAsync_ShadowAndFieldKeys_RemainWritableAndQueryableNativeIdentities(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<FieldIdentityContext>(options => new FieldIdentityContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var shadow = new ShadowIdentityNode { StorageId = 11 };
        host.Add(shadow);
        host
            .Entry(shadow)
            .Property<long>("Canonical")
            .CurrentValue = 101;

        host.AddRange(new FieldIdentityNode(22, 202), new FieldIdentityNode(33, 303));
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var graph = host
            .Graph<FieldIdentityGraph>()
            .InGraph(1L);

        // Act
        var first = await graph
            .Mutations()
            .AddNamedEdgeAsync(1L, new EdgeInput<long>(101, 202), cancellationToken);

        var second = await graph
            .Mutations()
            .AddNamedEdgeAsync(2L, new EdgeInput<long>(202, 303), cancellationToken);

        var reached = await graph
            .ReachableFrom(101)
            .ToListAsync(cancellationToken);

        var path = await graph
            .PathsBetween(101, 303)
            .ShortestAsync(cancellationToken);

        var fields = await host
            .Set<FieldIdentityNode>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, first.Outcome);
        Assert.Equal(GraphAddOutcome.Added, second.Outcome);
        Assert.Equal(
            new long[] { 202, 303 },
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Equal(new long[] { 1, 2 }, path.Path!.Select(step => step.Edge.Key));
        Assert.Equal(
            new long[] { 202, 303 },
            fields
                .Select(node => node.ReadIdentity())
                .Order());

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Forces native continuation beyond 128 incidences for Guid, binary and text locators.</summary>
    [Theory]
    [MemberData(nameof(LocatorTargets))]
    public async Task ToListAsync_NativeLocatorContinuation_PreservesEveryIncidentOriginal(
        string target,
        string locator
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        var probe = new IdentitySeekProbe();
        await using var host = CreateSeekContext(database, locator, probe);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        await SeedSeekAsync(host, cancellationToken);
        var graph = host
            .Graph<SeekIdentityGraph>()
            .InGraph(1L);

        probe.Reset();

        // Act
        var reached = await graph
            .ReachableFrom(1)
            .ToListAsync(cancellationToken);

        var originals = await graph
            .OutgoingOrientedEdgesOf(1)
            .ToListAsync(cancellationToken);

        // WHY: Set relations use their own SQL producer. A complete pair proof to an existing
        // isolated node must exhaust the 160-incidence cursor, including its native continuation.
        var exhausted = await graph
            .PathsBetween(1, 162)
            .FindAsync(cancellationToken);

        var seekCommands = probe.SeekCommands;

        // Assert
        Assert.Equal(
            Enumerable
                .Range(2, 160)
                .Select(value => (long)value),
            reached
                .Select(node => node.Key)
                .Order());

        Assert.Equal(
            Enumerable
                .Range(1, 160)
                .Select(value => (long)value),
            originals
                .Select(step => step.Edge.Key)
                .Order());

        Assert.Equal(GraphPathOutcome.NoRoute, exhausted.Outcome);
        Assert.True(seekCommands > 0, "The test must execute a native dg_seek_ continuation predicate.");
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Compares graph aliases with an independent SQL oracle under explicit native collations.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_NativeAliasAndWorkspaceEquality_MatchTheIndependentSqlOracle(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<CollatedIdentityContext>(options => new CollatedIdentityContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var fold = database.Target.IsSqlite;
        host.AddRange(
            new CollatedIdentityNode { Id = "Alpha" },
            new CollatedIdentityNode { Id = "Beta" },
            new CollatedIdentityNode { Id = "Gamma" });

        // WHY: EF's tracked string key comparison does not establish dependencies for differently
        // cased aliases. Persist native principals before their NOCASE-dependent edge rows.
        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        host.AddRange(
            new CollatedIdentityEdge
            {
                Id = 1,
                From = fold
                    ? "ALPHA"
                    : "Alpha",
                To = fold
                    ? "BETA"
                    : "Beta",
            },
            new CollatedIdentityEdge
            {
                Id = 2,
                From = fold
                    ? "beta"
                    : "Beta",
                To = fold
                    ? "GAMMA"
                    : "Gamma",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var origin = fold
            ? "alpha"
            : "Alpha";

        var expected = await AliasOracleAsync(host, origin, cancellationToken);
        var graph = host
            .Graph<CollatedIdentityGraph>()
            .InGraph(1L);

        // Act
        var reached = await graph
            .ReachableFrom(origin)
            .ToListAsync(cancellationToken);

        var aliasCount = await NativeAliasCountAsync(host, "alpha", cancellationToken);
        var missingAlias = fold
            ? null
            : await Record.ExceptionAsync(() => graph
                .ReachableFrom("alpha")
                .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(s_expectedProviderIdentityContract1, expected.Order(StringComparer.Ordinal));
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            reached
                .Select(node => node.Key)
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            fold
                ? 1L
                : 0L,
            aliasCount);

        if (!fold)
        {
            Assert.Equal(
                GraphReferenceRole.Node,
                Assert.IsType<GraphReferenceException>(missingAlias)
                    .Role);
        }

        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Rejects an installed workspace coordinate with a conflicting actual native collation.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_ChangedInstalledWorkspaceCollation_IsRejectedBeforeQueryResults(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<CollatedIdentityContext>(options => new CollatedIdentityContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.AddRange(
            new CollatedIdentityNode { Id = "Alpha" },
            new CollatedIdentityNode { Id = "Beta" },
            new CollatedIdentityEdge
            {
                Id = 1,
                From = "Alpha",
                To = "Beta",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        await RecreateWorkspaceWithDifferentCollationAsync(host, database.Target, cancellationToken);
        var graph = host
            .Graph<CollatedIdentityGraph>()
            .InGraph(1L);

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .ReachableFrom("Alpha")
            .ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Rejects nontranslatable caller predicates without invoking their bodies or returning results.</summary>
    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ToListAsync_CallerPredicateWithoutSqlTranslation_NeverFallsBackToLocalExecution(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host =
            database.CreateContext<CollatedIdentityContext>(options => new CollatedIdentityContext(options));

        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.AddRange(
            new CollatedIdentityNode { Id = "Alpha" },
            new CollatedIdentityNode { Id = "Beta" },
            new CollatedIdentityEdge
            {
                Id = 1,
                From = "Alpha",
                To = "Beta",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
        var probe = new CallerPredicateProbe();
        var graph = host
            .Graph<CollatedIdentityGraph>()
            .InGraph(1L);

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .WhereTraversalNodes(node => probe.Accepts(node.Key))
            .ReachableFrom("Alpha")
            .ToListAsync(cancellationToken));

        // Assert
        Assert.IsType<InvalidOperationException>(failure, exactMatch: false);
        Assert.Equal(0, probe.Calls);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    private static DbContext CreateSeekContext(
        ProviderDatabase database,
        string locator,
        IdentitySeekProbe probe
    ) => locator switch
    {
        "guid" => database.CreateContext<SeekIdentityContext<Guid>>(options =>
            new SeekIdentityContext<Guid>(options, probe)),
        "binary" => database.CreateContext<SeekIdentityContext<byte[]>>(options =>
            new SeekIdentityContext<byte[]>(options, probe)),
        "text" => database.CreateContext<SeekIdentityContext<string>>(options =>
            new SeekIdentityContext<string>(options, probe)),
        _ => throw new ArgumentOutOfRangeException(nameof(locator)),
    };

    private static Task SeedSeekAsync(
        DbContext context,
        CancellationToken cancellationToken
    ) => context switch
    {
        SeekIdentityContext<Guid> host => SeedSeekAsync(host, LocatorGuid, cancellationToken),
        SeekIdentityContext<byte[]> host => SeedSeekAsync(
            host,
            index => LocatorGuid(index)
                .ToByteArray(),
            cancellationToken),
        SeekIdentityContext<string> host => SeedSeekAsync(
            host,
            index => index % 2 == 0
                ? LocatorGuid(index)
                    .ToString("N")
                    .ToUpperInvariant()
                : LocatorGuid(index)
                    .ToString("N"),
            cancellationToken),
        _ => throw new ArgumentException("An actual typed native seek context is required.", nameof(context)),
    };

    private static async Task SeedSeekAsync<TLocator>(
        SeekIdentityContext<TLocator> host,
        Func<int, TLocator> locator,
        CancellationToken cancellationToken
    )
        where TLocator : notnull
    {
        host.AddRange(
            Enumerable
                .Range(1, 162)
                .Select(value => new SeekIdentityNode { Id = value }));

        host.AddRange(
            Enumerable
                .Range(1, 160)
                .Select(value => new SeekIdentityEdge<TLocator>
                {
                    Id = value,
                    StorageId = locator(value),
                    From = 1,
                    To = value + 1,
                }));

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();
    }

    private static Guid LocatorGuid(
        int index
    ) => new(
        index % 17,
        (short)(index % 11),
        (short)(index % 7),
        (byte)(index % 13),
        (byte)(index % 5),
        0,
        0,
        0,
        0,
        (byte)(index >> 8),
        (byte)index);

    private static async Task<List<string>> AliasOracleAsync(
        DbContext host,
        string input,
        CancellationToken cancellationToken
    )
    {
        var sql = host.GetService<ISqlGenerationHelper>();
        var nodes = sql.DelimitIdentifier("CollatedNodes");
        var edges = sql.DelimitIdentifier("CollatedEdges");
        var id = sql.DelimitIdentifier("Id");
        var from = sql.DelimitIdentifier("From");
        var to = sql.DelimitIdentifier("To");
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = $$"""
            SELECT n.{{id}}
            FROM {{nodes}} n
            JOIN {{edges}} e ON n.{{id}} = e.{{to}}
            WHERE e.{{from}} = @origin
            UNION SELECT n.{{id}}
            FROM {{nodes}} n
            JOIN {{edges}} b ON n.{{id}} = b.{{to}}
            JOIN {{edges}} a ON a.{{to}} = b.{{from}}
            WHERE a.{{from}} = @origin
            """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "origin";
        parameter.DbType = DbType.String;
        parameter.Value = input;
        command.Parameters.Add(parameter);
        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private static async Task<long> NativeAliasCountAsync(
        DbContext host,
        string input,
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
            SELECT COUNT(*)
            FROM {{sql.DelimitIdentifier("CollatedNodes")}}
            WHERE {{sql.DelimitIdentifier("Id")}} = @alias
            """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "alias";
        parameter.DbType = DbType.String;
        parameter.Value = input;
        command.Parameters.Add(parameter);

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task RecreateWorkspaceWithDifferentCollationAsync(
        DbContext host,
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        var model = host.GetService<IDesignTimeModel>()
            .Model;

        var operations = host
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(null, model.GetRelationalModel());

        const string table = "CollationWorkResultVisited";
        var create = operations
            .OfType<CreateTableOperation>()
            .Single(operation => operation.Name == table);

        var coordinate = create.Columns.Single(column => column.Name == "K0");
        coordinate.Collation = true switch
        {
            _ when target.IsSqlite => "BINARY",
            _ when target.IsPostgres => "POSIX",
            _ => "Latin1_General_100_CI_AS",
        };

        var selected = operations
            .Where(operation => operation == create
                || operation is CreateIndexOperation { Table: table })
            .ToArray();

        var generator = host.GetService<IMigrationsSqlGenerator>();
        var connection = host.GetService<IRelationalConnection>();
        var drop = generator.Generate(
            [
                new DropTableOperation
                {
                    Name = table,
                    Schema = create.Schema,
                },
            ],
            model);

        var commands = generator.Generate(selected, model);

        // WHY: Execute genuine generated migration commands through their native relational
        // owner. Rewrapping generated text as Host raw SQL loses that command provenance.
        // WHY: Execute the indexed native migration command list sequentially with its original connection and token.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < drop.Count; index++)
        {
            var command = drop[index];

            await command.ExecuteNonQueryAsync(connection, null, cancellationToken);
        }

        // WHY: Execute the indexed native migration command list sequentially with its original connection and token.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < commands.Count; index++)
        {
            var command = commands[index];

            await command.ExecuteNonQueryAsync(connection, null, cancellationToken);
        }
    }

    private sealed class CallerPredicateProbe
    {
        internal int Calls { get; private set; }

        public bool Accepts(
            string key
        )
        {
            Calls++;

            return key.Length > 0;
        }
    }
}
