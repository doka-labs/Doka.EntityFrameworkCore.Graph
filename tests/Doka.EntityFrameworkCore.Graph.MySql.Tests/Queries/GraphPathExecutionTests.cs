namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks native path witnesses against literal originals and bounded physical-source continuation.</summary>
public sealed class GraphPathExecutionTests
{
    private const long FixtureGraphId = 7;

    private static readonly SimpleCase[] s_simpleCases =
    [
        new("directed", 1, 2, 1), new("directed", 2, 1, 1), new("directed", 2, 5, 3),
        new("directed", 4, 1, -1), new("directed", 4, 4, 0), new("directed", 6, 6, 0),
        new("undirected", 3, 9, 1), new("undirected", 9, 3, 1), new("undirected", 4, 9, 2),
        new("undirected", 4, 4, 0), new("undirected", 8, 8, 0), new("undirected", 8, 9, -1),
        new("mixed", 1, 2, 1), new("mixed", 2, 1, 1), new("mixed", 2, 5, 1),
        new("mixed", 5, 2, 1), new("mixed", 1, 5, 2), new("mixed", 3, 5, 4),
        new("mixed", 3, 3, 0), new("mixed", 1, 6, -1),
    ];

    private static readonly LiteralEdge[] s_undirected =
    [
        new(9, 3, EdgeKind.Undirected), new(3, 4, EdgeKind.Undirected), new(4, 4, EdgeKind.Undirected),
        new(4, 5, EdgeKind.Undirected), new(5, 9, EdgeKind.Undirected),
    ];

    private static readonly LiteralEdge[] s_mixed =
    [
        new(1, 2, EdgeKind.Directed), new(2, 1, EdgeKind.Directed), new(5, 2, EdgeKind.Undirected),
        new(5, 3, EdgeKind.Directed), new(3, 3, EdgeKind.Undirected), new(3, 4, EdgeKind.Undirected),
        new(4, 1, EdgeKind.Directed),
    ];

    private static readonly ParallelOriginal[] s_parallel =
    [
        new(new PathEdgeId(101), 1, 2), new(new PathEdgeId(102), 1, 2),
        new(new PathEdgeId(201), 2, 1), new(new PathEdgeId(301), 2, 3),
        new(new PathEdgeId(302), 2, 3), new(new PathEdgeId(401), 3, 3),
    ];

    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Creates tests using the assembly's explicitly selected native targets.</summary>
    /// <param name="fixture">The owner of each isolated native database.</param>
    public GraphPathExecutionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets literal direction, cycle, self-edge and isolated-node cases for both public terminals.</summary>
    public static TheoryData<string, string, long, long, int, bool> SimpleCases
    {
        get
        {
            var data = new TheoryData<string, string, long, long, int, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: The selected target list supports direct ordered index access.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                foreach (var item in s_simpleCases)
                {
                    foreach (var shortest in new[] { false, true })
                    {
                        data.Add(
                            targets[targetIndex].Alias,
                            item.Profile,
                            item.From,
                            item.To,
                            item.MinimumHops,
                            shortest);
                    }
                }
            }

            return data;
        }
    }

    /// <summary>Gets typed parallel-edge, opposite-edge, cycle and reflexive cases for both terminals.</summary>
    public static TheoryData<string, long, long, int, bool> ParallelCases
    {
        get
        {
            var data = new TheoryData<string, long, long, int, bool>();
            var targets = MariaDbTarget.Selected();
            var cases = new (long From, long To, int Hops)[]
            {
                (1, 3, 2),
                (1, 2, 1),
                (2, 1, 1),
                (3, 3, 0),
                (4, 4, 0),
                (3, 1, -1),
            };

            // WHY: The selected target list supports direct ordered index access.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                foreach (var item in cases)
                {
                    foreach (var shortest in new[] { false, true })
                    {
                        data.Add(targets[targetIndex].Alias, item.From, item.To, item.Hops, shortest);
                    }
                }
            }

            return data;
        }
    }

    /// <summary>Gets two full physical-source pages with either a unique late witness or exact-budget EOF.</summary>
    public static TheoryData<string, bool, bool> PagingCases
    {
        get
        {
            var data = new TheoryData<string, bool, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: The selected target list supports direct ordered index access.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                foreach (var reachable in new[] { false, true })
                {
                    foreach (var shortest in new[] { false, true })
                    {
                        data.Add(targets[targetIndex].Alias, reachable, shortest);
                    }
                }
            }

            return data;
        }
    }

    /// <summary>Checks simple-edge witnesses across graph kinds, reflexive routes and disconnection.</summary>
    /// <param name="target">The selected MariaDB profile.</param>
    /// <param name="profile">The declared directed, undirected or mixed graph mapping.</param>
    /// <param name="source">The required starting node.</param>
    /// <param name="destination">The required ending node.</param>
    /// <param name="minimumHops">The manual minimum, or minus one for proved disconnection.</param>
    /// <param name="shortest">Whether to invoke Shortest rather than admissible Find.</param>
    [Theory]
    [MemberData(nameof(SimpleCases))]
    public async Task ShortestAsync_SimplePaths_PreserveLiteralKindIdentityAndStoredOrientation(
        string target,
        string profile,
        long source,
        long destination,
        int minimumHops,
        bool shortest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Action<ModelBuilder> configure = profile switch
        {
            "directed" => NativeGraphDefinitions.ConfigureScalar,
            "undirected" => ConfigureUndirected,
            "mixed" => ConfigureMixed,
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedSimpleAsync(database, profile, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = profile switch
        {
            "directed" => context
                .Graph<NativeDirectedGraph>()
                .InGraph(FixtureGraphId),
            "undirected" => context
                .Graph<UndirectedPathGraph>()
                .InGraph(FixtureGraphId),
            "mixed" => context
                .Graph<MixedPathGraph>()
                .InGraph(FixtureGraphId),
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };

        var query = scope
            .Structural()
            .PathsBetween(source, destination);

        using var observation = database.Probe.Observe();

        // Act
        var result = shortest
            ? await query.ShortestAsync(cancellationToken)
            : await query.FindAsync(cancellationToken);

        // Assert
        Assert.Equal(
            minimumHops < 0
                ? GraphPathOutcome.NoRoute
                : GraphPathOutcome.Found,
            result.Outcome);

        if (minimumHops < 0)
        {
            Assert.Null(result.Path);
        }
        else
        {
            var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);

            if (shortest)
            {
                Assert.Equal(minimumHops, path.Count);
            }

            AssertSimpleWitness(path, source, destination, profile);
        }

        AssertReadOwnership(database, context, transaction);
    }

    /// <summary>Accepts any admissible parallel original while preserving its typed independent identity.</summary>
    /// <param name="target">The selected MariaDB profile.</param>
    /// <param name="source">The required starting node.</param>
    /// <param name="destination">The required ending node.</param>
    /// <param name="minimumHops">The manual minimum, or minus one for proved disconnection.</param>
    /// <param name="shortest">Whether to invoke Shortest rather than admissible Find.</param>
    [Theory]
    [MemberData(nameof(ParallelCases))]
    public async Task ShortestAsync_ParallelPaths_RetainIndependentTypedOriginalsWithoutFixingATieWinner(
        string target,
        long source,
        long destination,
        int minimumHops,
        bool shortest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureParallel,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedParallelAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<ParallelPathGraph>()
            .InGraph(FixtureGraphId)
            .Structural()
            .PathsBetween(source, destination);

        using var observation = database.Probe.Observe();

        // Act
        var result = shortest
            ? await query.ShortestAsync(cancellationToken)
            : await query.FindAsync(cancellationToken);

        // Assert
        Assert.Equal(
            minimumHops < 0
                ? GraphPathOutcome.NoRoute
                : GraphPathOutcome.Found,
            result.Outcome);

        if (minimumHops < 0)
        {
            Assert.Null(result.Path);
        }
        else
        {
            var path = Assert.IsType<GraphPath<long, long, PathEdgeId>>(result.Path);
            Assert.Equal(source, path.Start.Key);
            Assert.Equal(destination, path.End.Key);

            if (shortest)
            {
                Assert.Equal(minimumHops, path.Count);
            }

            for (var index = 0; index < path.Count; index++)
            {
                var step = path[index];
                var original = Assert.Single(s_parallel, edge => edge.Id == step.Edge.Key);
                Assert.Equal(
                    index == 0
                        ? source
                        : path[index - 1].To.Key,
                    step.From.Key);

                Assert.Equal(original.From, step.From.Key);
                Assert.Equal(original.To, step.To.Key);
                Assert.Equal(original.From, step.Edge.Source);
                Assert.Equal(original.To, step.Edge.Target);
                Assert.Equal(FixtureGraphId, step.Edge.Graph.Key);
                Assert.Equal(EdgeKind.Directed, step.Edge.Kind);
                Assert.False(step.IsReversed);
            }
        }

        AssertReadOwnership(database, context, transaction);
    }

    /// <summary>Checks bounded source-local pagination and exact EOF without another transition allowance.</summary>
    /// <param name="target">The selected MariaDB profile.</param>
    /// <param name="reachable">Whether the sole exit from the last source is stored.</param>
    /// <param name="shortest">Whether to invoke Shortest rather than admissible Find.</param>
    [Theory]
    [MemberData(nameof(PagingCases))]
    public async Task ShortestAsync_FullOriginalPages_ContinueAcrossSourcesAndProveExactBudgetEof(
        string target,
        bool reachable,
        bool shortest
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigurePaged,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedPagedAsync(database, reachable, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<PagedPathGraph>()
            .InGraph(FixtureGraphId)
            .Structural()
            .WithQueryOptions(
                new GraphQueryOptions
                {
                    MaxExaminedTransitions = reachable
                        ? 257
                        : 256,
                })
            .PathsBetween(1, 9999);

        using var observation = database.Probe.Observe();

        // Act
        var result = shortest
            ? await query.ShortestAsync(cancellationToken)
            : await query.FindAsync(cancellationToken);

        var commands = database.Probe.Commands;

        // Assert
        Assert.Equal(
            reachable
                ? GraphPathOutcome.Found
                : GraphPathOutcome.NoRoute,
            result.Outcome);

        if (reachable)
        {
            var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);
            Assert.Equal(2, path.Count);
            Assert.Equal(1, path.Start.Key);
            Assert.Equal(9999, path.End.Key);
            Assert.Equal(257, path[0].To.Key);
            Assert.Equal(new SimpleEdgeKey<long>(1, 257, EdgeKind.Directed), path[0].Edge.Key);
            Assert.Equal(new SimpleEdgeKey<long>(257, 9999, EdgeKind.Directed), path[1].Edge.Key);
            Assert.False(path[0].IsReversed);
            Assert.False(path[1].IsReversed);
        }
        else
        {
            Assert.Null(result.Path);
            Assert.Contains(
                commands,
                command => command.Sql.Contains("PathPageSecondEdges", StringComparison.Ordinal)
                    && command.Sql.Contains("EXISTS", StringComparison.OrdinalIgnoreCase)
                    && !command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)
                    && HasRootParameter(command)
                    && HasPhysicalSeek(command, 8000));
        }

        AssertBoundedOriginalPages(commands, "PathPageFirstEdges");
        AssertBoundedOriginalPages(commands, "PathPageSecondEdges");
        AssertReadOwnership(database, context, transaction);
    }

    private static void AssertSimpleWitness(
        GraphPath<long, long, SimpleEdgeKey<long>> path,
        long source,
        long destination,
        string profile
    )
    {
        Assert.Equal(source, path.Start.Key);
        Assert.Equal(destination, path.End.Key);

        for (var index = 0; index < path.Count; index++)
        {
            var step = path[index];
            Assert.Equal(
                index == 0
                    ? source
                    : path[index - 1].To.Key,
                step.From.Key);

            Assert.Equal(FixtureGraphId, step.Edge.Graph.Key);

            if (profile == "directed")
            {
                Assert.Contains((step.Edge.Source, step.Edge.Target), GraphDirectReadTests.LiteralEdges);
                Assert.Equal(EdgeKind.Directed, step.Edge.Kind);
            }
            else
            {
                var originals = profile == "mixed"
                    ? s_mixed
                    : s_undirected;

                Assert.Single(
                    originals,
                    edge => edge.From == step.Edge.Source
                        && edge.To == step.Edge.Target
                        && edge.Kind == step.Edge.Kind);
            }

            Assert.Equal(step.Edge.Source, step.Edge.Key.First);
            Assert.Equal(step.Edge.Target, step.Edge.Key.Second);
            Assert.Equal(step.Edge.Kind, step.Edge.Key.Kind);
            Assert.Equal(
                step.IsReversed
                    ? step.Edge.Target
                    : step.Edge.Source,
                step.From.Key);

            Assert.Equal(
                step.IsReversed
                    ? step.Edge.Source
                    : step.Edge.Target,
                step.To.Key);

            if (step.Edge.Kind is EdgeKind.Directed
                || step.Edge.Source == step.Edge.Target)
            {
                Assert.False(step.IsReversed);
            }
        }
    }

    private static void AssertReadOwnership(
        NativeDatabase database,
        NativeContext context,
        IDbContextTransaction transaction
    )
    {
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.All(database.Probe.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);
    }

    private static void AssertBoundedOriginalPages(
        IReadOnlyList<NativeCommandObservation> commands,
        string table
    )
    {
        var pages = commands
            .Where(command => HasRootParameter(command)
                && Regex.IsMatch(
                    command.Sql,
                    @"\ASELECT\s+`[^`]+`\.`StorageId`\s+FROM\s+`" + table + "`",
                    RegexOptions.CultureInvariant | RegexOptions.IgnoreCase))
            .ToArray();

        Assert.NotEmpty(pages);
        Assert.DoesNotContain(pages[0].Parameters, parameter => parameter.Name.TrimStart('@') == "seek_l0");

        foreach (var page in pages)
        {
            Assert.Contains("ORDER BY", page.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("OFFSET", page.Sql, StringComparison.OrdinalIgnoreCase);
            Assert.InRange(ReadSqlBound(page, "LIMIT"), 1L, 128L);
            Assert.DoesNotContain(
                page.Parameters,
                parameter => parameter
                        .Name
                        .TrimStart('@')
                        .StartsWith("seek_l", StringComparison.Ordinal)
                    && parameter.Name.TrimStart('@') != "seek_l0");
        }
    }

    private static bool HasPhysicalSeek(
        NativeCommandObservation command,
        long expected
    ) => command.Sql.Contains("@seek_l0", StringComparison.Ordinal)
        && command.Parameters.Any(parameter => parameter.Name.TrimStart('@') == "seek_l0"
            && parameter is { DbType: DbType.Int64, NativeType: "Int64", Value: long actual }
            && actual == expected);

    private static bool HasRootParameter(
        NativeCommandObservation command
    ) => command.Parameters.Any(parameter => parameter is { DbType: DbType.Int64, Value: 1L });

    /// <summary>Reads observed pagination bounds independently of the literal graph-answer expectations.</summary>
    private static long ReadSqlBound(
        NativeCommandObservation command,
        string keyword
    )
    {
        var match = Regex.Match(
            command.Sql,
            @"\b" + keyword + @"\s+(?<value>@\w+|\d+)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            return 0;
        }

        var value = match.Groups["value"].Value;

        if (!value.StartsWith('@'))
        {
            return long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
        }

        var parameter = Assert.Single(
            command.Parameters,
            item =>
                string.Equals(item.Name.TrimStart('@'), value.TrimStart('@'), StringComparison.Ordinal));

        return parameter.Value switch
        {
            int number => number,
            long number => number,
            _ => throw new InvalidOperationException("Expected an integer pagination parameter."),
        };
    }

    internal static async Task SeedSimpleAsync(
        NativeDatabase database,
        string profile,
        CancellationToken cancellationToken
    )
    {
        if (profile == "directed")
        {
            await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);

            return;
        }

        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = FixtureGraphId });
        var nodes = profile == "mixed"
            ? new long[]
            {
                1,
                2,
                3,
                4,
                5,
                6,
            }
            : new long[]
            {
                3,
                4,
                5,
                8,
                9,
            };

        foreach (var node in nodes)
        {
            seed.Add(
                new NativeNode
                {
                    GraphId = FixtureGraphId,
                    Id = node,
                });
        }

        var originals = profile == "mixed"
            ? s_mixed
            : s_undirected;

        for (var index = 0; index < originals.Length; index++)
        {
            var original = originals[index];
            seed.Add(
                new OrientationEdge
                {
                    StorageId = 7000 - index * 17,
                    GraphId = FixtureGraphId,
                    FromId = original.From,
                    ToId = original.To,
                    Kind = original.Kind,
                });
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedParallelAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = FixtureGraphId });

        foreach (var node in new long[] { 1, 2, 3, 4 })
        {
            seed.Add(
                new NativeNode
                {
                    GraphId = FixtureGraphId,
                    Id = node,
                });
        }

        for (var index = 0; index < s_parallel.Length; index++)
        {
            var original = s_parallel[index];
            seed.Add(
                new ParallelEdge
                {
                    StorageId = 9000 - index * 19,
                    GraphId = FixtureGraphId,
                    Id = original.Id,
                    FromId = original.From,
                    ToId = original.To,
                });
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedPagedAsync(
        NativeDatabase database,
        bool reachable,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = FixtureGraphId });

        for (var node = 1; node <= 257; node++)
        {
            seed.Add(
                new NativeNode
                {
                    GraphId = FixtureGraphId,
                    Id = node,
                });
        }

        seed.Add(
            new NativeNode
            {
                GraphId = FixtureGraphId,
                Id = 9999,
            });

        for (var index = 0; index < 128; index++)
        {
            // WHY: The two physical sources deliberately reuse locators while their logical edges remain disjoint.
            seed.Add(
                new PageFirstEdge
                {
                    StorageId = 8000 - index * 23,
                    GraphId = FixtureGraphId,
                    FromId = 1,
                    ToId = index + 2,
                });

            seed.Add(
                new PageSecondEdge
                {
                    StorageId = 8000 - index * 23,
                    GraphId = FixtureGraphId,
                    FromId = 1,
                    ToId = index + 130,
                });
        }

        if (reachable)
        {
            seed.Add(
                new PageSecondEdge
                {
                    StorageId = 19000,
                    GraphId = FixtureGraphId,
                    FromId = 257,
                    ToId = 9999,
                });
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static void ConfigureNodeTables(
        ModelBuilder model
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("PathGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeNode>()
            .ToTable("PathNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeNode>()
            .Property(row => row.Payload)
            .HasMaxLength(1024);
    }

    internal static void ConfigureUndirected(
        ModelBuilder model
    ) => ConfigureOrientation<UndirectedPathGraph>(model, false);

    private static void ConfigureMixed(
        ModelBuilder model
    ) => ConfigureOrientation<MixedPathGraph>(model, true);

    private static void ConfigureOrientation<TGraph>(
        ModelBuilder model,
        bool mixed
    )
        where TGraph : GraphAccess
    {
        ConfigureNodeTables(model);
        model
            .Entity<OrientationEdge>()
            .ToTable("PathOrientationEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<OrientationEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model.HasGraph<TGraph>(graph =>
        {
            graph
                .HasIdentity(
                    mixed
                        ? "native.path.mixed"
                        : "native.path.undirected")
                .AllowSelfEdges();

            if (mixed)
            {
                graph.IsMixed();
            }
            else
            {
                graph.IsUndirected();
            }

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<OrientationEdge>(edge =>
            {
                edge
                    .HasGraphKey(row => row.GraphId)
                    .HasSource(row => row.FromId)
                    .HasTarget(row => row.ToId);

                if (mixed)
                {
                    edge.HasKind(row => row.Kind);
                }
            });
        });
    }

    private static void ConfigureParallel(
        ModelBuilder model
    )
    {
        ConfigureNodeTables(model);
        model
            .Entity<ParallelEdge>()
            .ToTable("PathParallelEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<ParallelEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<ParallelEdge>()
            .Property(row => row.Id)
            .HasConversion<PathEdgeIdConverter>();

        model.HasGraph<ParallelPathGraph>(graph =>
        {
            graph
                .HasIdentity("native.path.parallel")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ParallelEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    private static void ConfigurePaged(
        ModelBuilder model
    )
    {
        ConfigureNodeTables(model);
        model
            .Entity<PageFirstEdge>()
            .ToTable("PathPageFirstEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<PageFirstEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<PageSecondEdge>()
            .ToTable("PathPageSecondEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<PageSecondEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model.HasGraph<PagedPathGraph>(graph =>
        {
            graph
                .HasIdentity("native.path.paged")
                .IsDirected();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<PageFirstEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));

            graph.Edges<PageSecondEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    private readonly record struct SimpleCase(
        string Profile,
        long From,
        long To,
        int MinimumHops
    );

    private readonly record struct LiteralEdge(
        long From,
        long To,
        EdgeKind Kind
    );

    private readonly record struct ParallelOriginal(
        PathEdgeId Id,
        long From,
        long To
    );

    /// <summary>An independent logical multiedge identity, unrelated to the host's physical locator.</summary>
    /// <param name="Value">The logical edge value retained in typed path witnesses.</param>
    public readonly record struct PathEdgeId(
        long Value
    );

    /// <summary>Maps the explicit logical edge wrapper through the host's ordinary EF converter.</summary>
    public sealed class PathEdgeIdConverter : ValueConverter<PathEdgeId, long>
    {
        /// <summary>Preserves the independent logical ID in its native long column.</summary>
        public PathEdgeIdConverter()
            : base(value => value.Value, value => new PathEdgeId(value)) { }
    }

    /// <summary>The undirected simple graph exercised through public path terminals.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UndirectedPathGraph : GraphAccess<long, long>;

    /// <summary>The mixed simple graph with an actual mapped direction discriminator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class MixedPathGraph : GraphAccess<long, long>;

    /// <summary>The multigraph retaining typed independent edge IDs.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ParallelPathGraph : GraphAccess<long, long, PathEdgeId>;

    /// <summary>The simple graph whose originals span two physical edge sources.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PagedPathGraph : GraphAccess<long, long>;

    /// <summary>An ordinary stored original whose endpoint order must survive undirected traversal.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class OrientationEdge : INativeHostEntity
    {
        /// <summary>Observes host construction during the measured graph terminal.</summary>
        public OrientationEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph instance.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the stored first endpoint.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the stored second endpoint.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the stored direction kind.</summary>
        public EdgeKind Kind { get; set; }
    }

    /// <summary>An original with independent logical identity and a separate physical locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ParallelEdge : INativeHostEntity
    {
        /// <summary>Observes host construction during the measured graph terminal.</summary>
        public ParallelEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph instance.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the independent logical ID.</summary>
        public PathEdgeId Id { get; set; }

        /// <summary>Gets or sets the stored source.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the stored target.</summary>
        public long ToId { get; set; }
    }

    /// <summary>The first independently located physical original relation in the paged graph.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PageFirstEdge : INativeHostEntity
    {
        /// <summary>Observes host construction during the measured graph terminal.</summary>
        public PageFirstEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator within this source.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph instance.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the stored source.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the stored target.</summary>
        public long ToId { get; set; }
    }

    /// <summary>The second physical original relation, allowed to reuse first-source locator values.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class PageSecondEdge : INativeHostEntity
    {
        /// <summary>Observes host construction during the measured graph terminal.</summary>
        public PageSecondEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical locator within this source.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph instance.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the stored source.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the stored target.</summary>
        public long ToId { get; set; }
    }
}
