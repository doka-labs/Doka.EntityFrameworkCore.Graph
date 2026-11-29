namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphLiteralNodeIdentityTests
{
    private static readonly string[] s_expectedStringLiteralGroupGroupsLiteralUserGroups =
        ["LiteralGroupGroups", "LiteralUserGroups"];

    private readonly GraphDatabaseFixture _fixture;

    public GraphLiteralNodeIdentityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, bool, string> PermutationCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var installed in new[] { false, true })
                {
                    cases.Add(target.Alias, installed, "path");
                    cases.Add(target.Alias, installed, "reachability");
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, string, int> WitnessCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var converted in new[] { false, true })
                {
                    var checkViolation = target.IsMariaDb
                        ? 4025
                        : 3819;

                    cases.Add(target.Alias, converted, "wrong-kind", checkViolation);
                    cases.Add(target.Alias, converted, "wrong-id-locator", 1452);
                    cases.Add(target.Alias, converted, "partial-null", checkViolation);
                    cases.Add(target.Alias, converted, "all-null", checkViolation);
                    cases.Add(target.Alias, converted, "two-selected", checkViolation);
                    cases.Add(target.Alias, converted, "cross-scope", checkViolation);
                    cases.Add(target.Alias, converted, "wrong-original", 1452);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool, byte, int, byte, int, int> PathCases
    {
        get
        {
            var cases = new TheoryData<string, bool, byte, int, byte, int, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var installed in new[] { false, true })
                {
                    cases.Add(
                        target.Alias,
                        installed,
                        0,
                        42,
                        1,
                        42,
                        1);

                    cases.Add(
                        target.Alias,
                        installed,
                        0,
                        42,
                        1,
                        43,
                        2);

                    cases.Add(
                        target.Alias,
                        installed,
                        1,
                        42,
                        0,
                        42,
                        -1);

                    cases.Add(
                        target.Alias,
                        installed,
                        0,
                        43,
                        1,
                        43,
                        -1);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, byte, int, long, bool> LookupCases
    {
        get
        {
            var cases = new TheoryData<string, byte, int, long, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 0, 42, 9, true);
                cases.Add(target.Alias, 1, 42, 9, true);
                cases.Add(target.Alias, 0, 99, 9, false);
                cases.Add(target.Alias, 1, 42, 10, false);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(PermutationCases))]
    public async Task ShortestAsync_SameScalarTypePermutations_KeepCanonicalKindIdentityInNativeTerminals(
        string target,
        bool installed,
        string terminal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigurePermutation(model, installed),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.Add(
                new ByteUser
                {
                    GraphId = 7,
                    Id = 42,
                });

            seed.Add(
                new ByteGroup
                {
                    GraphId = 7,
                    Id = 42,
                });

            seed.Add(
                new ByteEdge
                {
                    GraphId = 7,
                    FromId = 42,
                    ToId = 42,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<ByteGraph>()
            .InGraph(7)
            .Structural();

        var from = new ByteKey(0, 42);
        var to = new ByteKey(1, 42);
        using var observation = database.Probe.Observe();

        // Act
        object answer = terminal == "path"
            ? await graph
                .PathsBetween(from, to)
                .ShortestAsync(cancellationToken)
            : await graph
                .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100 })
                .CanReachAsync(from, to, cancellationToken);

        // Assert
        if (terminal == "path")
        {
            var path = Assert.IsType<GraphPath<long, ByteKey, SimpleEdgeKey<ByteKey>>>(
                Assert.IsType<GraphPathResult<long, ByteKey, SimpleEdgeKey<ByteKey>>>(answer)
                    .Path);

            var step = Assert.Single(path);
            Assert.Equal(from, step.From.Key);
            Assert.Equal(to, step.To.Key);
        }
        else
        {
            Assert.True(Assert.IsType<bool>(answer));
            Assert.Contains(
                database.Probe.Commands,
                command => command.Sql.Contains(
                    installed
                        ? "PermWork"
                        : "CREATE TEMPORARY TABLE",
                    StringComparison.OrdinalIgnoreCase));
        }

        Assert.Contains(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("ByteUsers", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("ByteGroups", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static void ConfigurePermutation(
        ModelBuilder model,
        bool installed
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("ByteScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<ByteUser>()
            .ToTable("ByteUsers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<ByteGroup>()
            .ToTable("ByteGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.Id,
            });

        model
            .Entity<ByteEdge>()
            .ToTable("ByteEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.GraphId,
                row.FromId,
                row.ToId,
            });

        var user = GraphKey.Components(
            (ByteKey key) => new
            {
                key.Kind,
                key.Id,
            },
            parts => new ByteKey(parts.Kind, parts.Id));

        var group = GraphKey.Components(
            (ByteKey key) => new
            {
                key.Id,
                key.Kind,
            },
            parts => new ByteKey(parts.Kind, parts.Id));

        model.HasGraph<ByteGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(row => row.HasGraphKey(value => value.Id));
            graph.HostNodes<ByteUser>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(
                    user,
                    value => new
                    {
                        Kind = (byte)0,
                        value.Id,
                    }));

            graph.HostNodes<ByteGroup>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasNodeKey(
                    group,
                    value => new
                    {
                        value.Id,
                        Kind = (byte)1,
                    }));

            graph.Edges<ByteEdge>(row => row
                .HasGraphKey(value => value.GraphId)
                .HasSource(
                    user,
                    value => new
                    {
                        Kind = (byte)0,
                        Id = value.FromId,
                    })
                .HasTarget(
                    user,
                    value => new
                    {
                        Kind = (byte)1,
                        Id = value.ToId,
                    }));

            if (installed)
            {
                graph.UseInstalledWorksets("PermWork");
            }
        });
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ShortestAsync_ConvertedNativeWitnessAndJoinedPath_KeepPublicGuidAndActualLongLocator(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, true, true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var descriptor = GraphModelMapping.Get(context.Model, typeof(LiteralNativeGraph));
        var shape = descriptor.StorageShape!;
        var digest = Convert.FromHexString(shape.DigestHex);
        var document = Encoding.UTF8.GetBytes(shape.Document);
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO LiteralAdjScope (S0,S1,NextGeneration) VALUES ({7L},{9L},{2UL})
            """,
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO LiteralAdjGeneration
                (S0,S1,Generation,ShapeFormat,ShapeDigest,ShapeDocument,CoverageValidated)
            VALUES ({7L},{9L},{1UL},{shape.Format},{digest},{document},{(byte)1})
            """,
            cancellationToken);

        var inserted = await InsertWitnessArc(context, "valid", cancellationToken, true);
        var groupFrom = IdFor(42)
            .ToString("D");

        var groupTo = IdFor(43)
            .ToString("D");

        // WHY: The known two-edge path requires both original witnesses before the scope
        // can advertise complete coverage. Keep this oracle independent of Graph rebuild.
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO LiteralAdjSimpleArc
                (S0,S1,Generation,Kind,Orientation,F0,F1,T0,T1,Source,E1_0,E1_1,E1_2,
                 From1_0,From1_1,From1_2,From1_3,To1_0,To1_1,To1_2,To1_3)
            VALUES ({7L},{9L},{1UL},{(byte)0},{(byte)0},{(byte)1},{groupFrom},{(byte)1},{groupTo},
                {1},{7L},{9L},{1L},{7L},{9L},{groupFrom},{1L},{7L},{9L},{groupTo},{2L})
            """,
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE LiteralAdjScope SET ActiveGeneration={1UL},ActiveProof={(byte)1},ActiveShape={digest}
            WHERE S0={7L} AND S1={9L}
            """,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var answer = await context
            .Graph<LiteralNativeGraph>()
            .InGraph(new LiteralScopeKey(7, 9))
            .Structural()
            .PathsBetween(new LiteralNodeKey(0, IdFor(42)), new LiteralNodeKey(1, IdFor(43)))
            .ShortestAsync(cancellationToken);

        // Assert
        var path = Assert.IsType<GraphPath<LiteralScopeKey, LiteralNodeKey, SimpleEdgeKey<LiteralNodeKey>>>(
            answer.Path);

        Assert.Equal(1, inserted);
        Assert.Equal(2, path.Count);
        Assert.Equal(new LiteralNodeKey(0, IdFor(42)), path[0].From.Key);
        Assert.Equal(new LiteralNodeKey(1, IdFor(42)), path[0].To.Key);
        Assert.Equal(new LiteralNodeKey(1, IdFor(43)), path[1].To.Key);
        Assert.All(
            descriptor.Adjacency!.Endpoints,
            endpoint => Assert.Contains(
                endpoint.PrincipalTuple,
                property => property.Name == "Id"
                    && property.NativeFacts.All(fact => fact.ProviderClrType == typeof(string)
                        && fact.Collation == "ascii_bin")));

        Assert.All(
            descriptor.Sources.Where(source => source.Kind is GraphSourceKind.Edge),
            source =>
                Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.SourceKey!.BindingKind));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ShortestAsync_LiteralKindEdgeAdmission_PreservesJoinedEndpointMembers(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralNativeGraph>()
            .InGraph(new LiteralScopeKey(7, 9))
            .Structural();

        var from = new LiteralNodeKey(0, IdFor(42));
        var to = new LiteralNodeKey(1, IdFor(42));
        var baseline = await graph
            .PathsBetween(from, to)
            .ShortestAsync(cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var rejected = await graph
            .WhereTraversalEdges(edge => edge.Source.Kind == 1)
            .PathsBetween(from, to)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Single(
            Assert.IsType<GraphPath<LiteralScopeKey, LiteralNodeKey, SimpleEdgeKey<LiteralNodeKey>>>(
                baseline.Path));

        Assert.Equal(GraphPathOutcome.NoRoute, rejected.Outcome);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_NodeAdmission_DoesNotChangeLiteralKindPopulationExistence(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralNativeGraph>()
            .InGraph(new LiteralScopeKey(7, 9))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var exists = await graph
            .WhereTraversalNodes(node => node.Key.Kind == 1)
            .ContainsNodeAsync(new LiteralNodeKey(0, IdFor(42)), cancellationToken);

        // Assert
        Assert.True(exists);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(WitnessCases))]
    public async Task
        InsertWitnessArc_ActualNativeTypedWitnessConstraints_RejectInconsistentKindScopeAndPhysicalIdentity(
            string target,
            bool converted,
            string variant,
            int expectedNumber
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false, true, converted),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var descriptor = GraphModelMapping.Get(context.Model, typeof(LiteralNativeGraph));
        var shape = descriptor.StorageShape!;
        var digest = Convert.FromHexString(shape.DigestHex);
        var document = Encoding.UTF8.GetBytes(shape.Document);
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO LiteralAdjScope (S0,S1,NextGeneration) VALUES ({7L},{9L},{2UL})
            """,
            cancellationToken);

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO LiteralAdjGeneration
                (S0,S1,Generation,ShapeFormat,ShapeDigest,ShapeDocument,CoverageValidated)
            VALUES ({7L},{9L},{1UL},{1},{digest},{document},{(byte)1})
            """,
            cancellationToken);

        await InsertWitnessArc(context, "valid", cancellationToken, converted);
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            DELETE FROM LiteralAdjSimpleArc WHERE S0={7L} AND S1={9L} AND Generation={1UL}
            """,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => InsertWitnessArc(context, variant, cancellationToken, converted));
        var transactionAfter = context.Database.CurrentTransaction;

        // Assert
        Assert.Equal(
            expectedNumber,
            Assert.IsType<MySqlException>(error)
                .Number);

        Assert.Same(transaction, transactionAfter);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Null(context.Model.FindEntityType(typeof(LiteralUser))!.FindProperty("Kind"));
        Assert.Null(context.Model.FindEntityType(typeof(LiteralGroup))!.FindProperty("Kind"));
        Assert.Equal(
            s_expectedStringLiteralGroupGroupsLiteralUserGroups,
            descriptor.Adjacency!.Originals.Select(original => original.PrincipalTable.Name));
    }

    private static Task<int> InsertWitnessArc(
        NativeContext context,
        string variant,
        CancellationToken cancellationToken,
        bool converted = false
    )
    {
        var fromKind = variant == "wrong-kind"
            ? (byte)1
            : (byte)0;

        var fromTenant = variant switch
        {
            "all-null" => null,
            _ => (long?)(variant switch
            {
                "cross-scope" => 8,
                _ => 7,
            }),
        };

        long? fromSource = variant is "all-null"
            ? null
            : 9;

        var fromId = variant switch
        {
            "all-null" => null,
            _ => (Guid?)(variant switch
            {
                "wrong-id-locator" => IdFor(43),
                _ => IdFor(42),
            }),
        };

        long? fromLocator = variant is "partial-null" or "all-null"
            ? null
            : 1;

        long? unselectedTenant = variant == "two-selected"
            ? 7
            : null;

        long? unselectedSource = variant == "two-selected"
            ? 9
            : null;

        Guid? unselectedId = variant == "two-selected"
            ? IdFor(42)
            : null;

        long? unselectedLocator = variant == "two-selected"
            ? 1
            : null;

        var canonicalFrom = variant == "wrong-id-locator"
            ? IdFor(43)
            : IdFor(42);

        long? originalLocator = variant == "wrong-original"
            ? 999
            : 1;

        object canonicalValue = converted
            ? canonicalFrom.ToString("D")
            : canonicalFrom;

        object? selectedValue = converted
            ? fromId?.ToString("D")
            : fromId;

        object? unselectedValue = converted
            ? unselectedId?.ToString("D")
            : unselectedId;

        object targetValue = converted
            ? IdFor(42)
                .ToString("D")
            : IdFor(42);

        return context.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO LiteralAdjSimpleArc
                (S0,S1,Generation,Kind,Orientation,F0,F1,T0,T1,Source,E2_0,E2_1,E2_2,
                 From2_0,From2_1,From2_2,From2_3,From1_0,From1_1,From1_2,From1_3,
                 To1_0,To1_1,To1_2,To1_3)
            VALUES ({7L},{9L},{1UL},{(byte)0},{(byte)0},{fromKind},{canonicalValue},{(byte)1},{targetValue},
                {2},{7L},{9L},{originalLocator},{fromTenant},{fromSource},{selectedValue},{fromLocator},
                {unselectedTenant},{unselectedSource},{unselectedValue},{unselectedLocator},
                {7L},{9L},{targetValue},{1L})
            """,
            cancellationToken);
    }

    [Theory]
    [MemberData(nameof(LookupCases))]
    public async Task ContainsNodeAsync_SeparateNativeRoots_KeepKindAndScopeInPopulationLookup(
        string target,
        byte kind,
        int id,
        long source,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, false),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralNativeGraph>()
            .InGraph(new LiteralScopeKey(7, source))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var exists = await graph.ContainsNodeAsync(new LiteralNodeKey(kind, IdFor(id)), cancellationToken);

        // Assert
        Assert.Equal(expected, exists);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(PathCases))]
    public async Task ShortestAsync_SeparateNativeRoots_KeepKindInShortestPaths(
        string target,
        bool installed,
        byte fromKind,
        int fromId,
        byte toKind,
        int toId,
        int hops
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralNativeGraph>()
            .InGraph(new LiteralScopeKey(7, 9))
            .Structural();

        var from = new LiteralNodeKey(fromKind, IdFor(fromId));
        var to = new LiteralNodeKey(toKind, IdFor(toId));
        using var observation = database.Probe.Observe();

        // Act
        var path = await graph
            .PathsBetween(from, to)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(
            hops >= 0
                ? GraphPathOutcome.Found
                : GraphPathOutcome.NoRoute,
            path.Outcome);

        if (hops >= 0)
        {
            var actual = Assert.IsType<GraphPath<LiteralScopeKey, LiteralNodeKey, SimpleEdgeKey<LiteralNodeKey>>>(
                path.Path);

            Assert.Equal(hops, actual.Count);
            Assert.Equal(from, actual[0].From.Key);
            Assert.Equal(to, actual[^1].To.Key);
        }

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(PathCases))]
    public async Task CanReachAsync_SeparateNativeRoots_KeepKindInTemporaryOrInstalledReachabilityFrontiers(
        string target,
        bool installed,
        byte fromKind,
        int fromId,
        byte toKind,
        int toId,
        int hops
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralNativeGraph>()
            .InGraph(new LiteralScopeKey(7, 9))
            .Structural();

        var from = new LiteralNodeKey(fromKind, IdFor(fromId));
        var to = new LiteralNodeKey(toKind, IdFor(toId));
        var workset = GraphModelMapping.Get(context.Model, typeof(LiteralNativeGraph))
            .Workset;

        var query = context.Model.FindEntityType(workset.NodeEntityName)!;
        using var observation = database.Probe.Observe();

        // Act
        var reachable = await graph
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100 })
            .CanReachAsync(from, to, cancellationToken);

        // Assert
        Assert.Equal(hops >= 0, reachable);
        Assert.Equal(typeof(byte), query.FindProperty("K0")!.ClrType);
        Assert.Equal(typeof(Guid), query.FindProperty("K1")!.ClrType);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                installed
                    ? "LiteralWork"
                    : "CREATE TEMPORARY TABLE",
                StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("K0", StringComparison.Ordinal)
                && command.Sql.Contains("K1", StringComparison.Ordinal));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_SingleFixedKindRecursion_RetainsEveryCanonicalCoordinate(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRecursive,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedRecursiveAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralRecursiveGraph>()
            .InGraph(new LiteralScopeKey(7, 9))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var found = await graph.CanReachAsync(
            new LiteralNodeKey(0, IdFor(42)),
            new LiteralNodeKey(0, IdFor(43)),
            cancellationToken);

        // Assert
        Assert.True(found);
        Assert.Contains(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("WITH RECURSIVE", StringComparison.OrdinalIgnoreCase)
                && command.Sql.Contains("N0", StringComparison.Ordinal)
                && command.Sql.Contains("N1", StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("CREATE TEMPORARY", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_SingleFixedKindPopulationLookup_RejectsAnotherKindWithTheSameId(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRecursive,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedRecursiveAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralRecursiveGraph>()
            .InGraph(new LiteralScopeKey(7, 9))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var missing = await graph.ContainsNodeAsync(new LiteralNodeKey(1, IdFor(42)), cancellationToken);

        // Assert
        Assert.False(missing);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_SingleFixedKindRecursion_RejectsAnotherKindAsARequiredStart(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureRecursive,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedRecursiveAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<LiteralRecursiveGraph>()
            .InGraph(new LiteralScopeKey(7, 9))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => graph.CanReachAsync(
            new LiteralNodeKey(1, IdFor(42)),
            new LiteralNodeKey(0, IdFor(43)),
            cancellationToken));

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(error)
                .Role);

        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("WITH RECURSIVE", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static async Task SeedRecursiveAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(
            new LiteralScope
            {
                Tenant = 7,
                Source = 9,
            });

        seed.AddRange(
            new LiteralUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                Id = IdFor(42),
                Enabled = true,
            },
            new LiteralUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 2,
                Id = IdFor(43),
                Enabled = true,
            });

        seed.Add(
            new LiteralUserUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                FromId = IdFor(42),
                ToId = IdFor(43),
            });

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        object[] rows =
        [
            new LiteralScope
            {
                Tenant = 7,
                Source = 9,
            },
            new LiteralScope
            {
                Tenant = 8,
                Source = 9,
            },
            new LiteralScope
            {
                Tenant = 7,
                Source = 10,
            },
            new LiteralUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                Id = IdFor(42),
                Enabled = true,
            },
            new LiteralUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 2,
                Id = IdFor(43),
                Enabled = true,
            },
            new LiteralUser
            {
                Tenant = 7,
                Source = 9,
                StorageId = 3,
                Id = IdFor(99),
                Enabled = false,
            },
            new LiteralUser
            {
                Tenant = 8,
                Source = 9,
                StorageId = 1,
                Id = IdFor(42),
                Enabled = true,
            },
            new LiteralUser
            {
                Tenant = 7,
                Source = 10,
                StorageId = 1,
                Id = IdFor(42),
                Enabled = true,
            },
            new LiteralGroup
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                Id = IdFor(42),
                Enabled = true,
            },
            new LiteralGroup
            {
                Tenant = 7,
                Source = 9,
                StorageId = 2,
                Id = IdFor(43),
                Enabled = true,
            },
            new LiteralUserGroup
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                FromStorageId = 1,
                ToStorageId = 1,
            },
            new LiteralGroupGroup
            {
                Tenant = 7,
                Source = 9,
                StorageId = 1,
                FromStorageId = 1,
                ToStorageId = 2,
            },
        ];

        // WHY: These physical Arrange rows precede any independent adjacency coverage.
        // Selected ordinary Host saves require the initialized native coordinator.
        foreach (var rowValue in rows)
        {
            await NativeDatabase.InsertMappedFixtureRowAsync(seed, rowValue, cancellationToken);
        }
    }

    private static Guid IdFor(
        int value
    ) => value switch
    {
        42 => new Guid("00000000-0000-0000-0000-000000000042"),
        43 => new Guid("00000000-0000-0000-0000-000000000043"),
        99 => new Guid("00000000-0000-0000-0000-000000000099"),
        _ => throw new ArgumentOutOfRangeException(nameof(value)),
    };

    private static void Configure(
        ModelBuilder model,
        bool installed,
        bool adjacency = false,
        bool converted = false
    )
    {
        Host(model);
        model
            .Entity<LiteralGroup>()
            .ToTable("LiteralGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralGroup>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<LiteralUserGroup>()
            .ToTable("LiteralUserGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralGroupGroup>()
            .ToTable("LiteralGroupGroups")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralUserGroup>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.FromStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LiteralUserGroup>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.ToStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LiteralGroupGroup>()
            .HasOne(row => row.From)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.FromStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        model
            .Entity<LiteralGroupGroup>()
            .HasOne(row => row.To)
            .WithMany()
            .HasForeignKey(row => new
            {
                row.Tenant,
                row.Source,
                row.ToStorageId,
            })
            .OnDelete(DeleteBehavior.Restrict);

        if (converted)
        {
            model
                .Entity<LiteralUser>()
                .Property(row => row.Id)
                .HasConversion<string>()
                .HasMaxLength(36)
                .UseCollation("ascii_bin");

            model
                .Entity<LiteralGroup>()
                .Property(row => row.Id)
                .HasConversion<string>()
                .HasMaxLength(36)
                .UseCollation("ascii_bin");
        }

        var scope = ScopeShape();
        var node = NodeShape();
        model.HasGraph<LiteralNativeGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<LiteralScope>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source)));

            graph.HostNodes<LiteralUser>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasNodeKey(node, value => new LiteralNodeKey(0, value.Id))
                .WhereSource(value => value.Enabled));

            graph.HostNodes<LiteralGroup>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasNodeKey(node, value => new LiteralNodeKey(1, value.Id))
                .WhereSource(value => value.Enabled));

            graph.Edges<LiteralUserGroup>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasSourceReference(value => value.From)
                .HasTargetReference(value => value.To));

            graph.Edges<LiteralGroupGroup>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasSourceReference(value => value.From)
                .HasTargetReference(value => value.To));

            if (installed)
            {
                graph.UseInstalledWorksets("LiteralWork");
            }

            if (adjacency)
            {
                graph.Adjacency(storage => storage.ToTables("LiteralAdj"));
            }
        });
    }

    private static void ConfigureRecursive(
        ModelBuilder model
    )
    {
        Host(model);
        model
            .Entity<LiteralUserUser>()
            .ToTable("LiteralUserUsers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        var scope = ScopeShape();
        var node = NodeShape();
        model.HasGraph<LiteralRecursiveGraph>(graph =>
        {
            graph
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<LiteralScope>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source)));

            graph.HostNodes<LiteralUser>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasNodeKey(node, value => new LiteralNodeKey(0, value.Id)));

            graph.Edges<LiteralUserUser>(row => row
                .HasGraphKey(scope, value => new LiteralScopeKey(value.Tenant, value.Source))
                .HasSource(node, value => new LiteralNodeKey(0, value.FromId))
                .HasTarget(node, value => new LiteralNodeKey(0, value.ToId)));
        });
    }

    private static void Host(
        ModelBuilder model
    )
    {
        model
            .Entity<LiteralScope>()
            .ToTable("LiteralScopes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
            });

        model
            .Entity<LiteralUser>()
            .ToTable("LiteralUsers")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Tenant,
                row.Source,
                row.StorageId,
            });

        model
            .Entity<LiteralUser>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();
    }

    private static GraphKeyShape<LiteralScopeKey, LiteralScopeKey> ScopeShape() => GraphKey.Components(
        (LiteralScopeKey key) => new LiteralScopeKey(key.Tenant, key.Source),
        parts => new LiteralScopeKey(parts.Tenant, parts.Source));

    private static GraphKeyShape<LiteralNodeKey, LiteralNodeKey> NodeShape() => GraphKey.Components(
        (LiteralNodeKey key) => new LiteralNodeKey(key.Kind, key.Id),
        parts => new LiteralNodeKey(parts.Kind, parts.Id));

    public readonly record struct ByteKey(
        byte Kind,
        byte Id
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ByteGraph : GraphAccess<long, ByteKey>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ByteUser : INativeHostEntity
    {
        public long GraphId { get; set; }
        public byte Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ByteGroup : INativeHostEntity
    {
        public long GraphId { get; set; }
        public byte Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class ByteEdge : INativeHostEntity
    {
        public long GraphId { get; set; }
        public byte FromId { get; set; }
        public byte ToId { get; set; }
    }

    public readonly record struct LiteralScopeKey(
        long Tenant,
        long Source
    );

    public readonly record struct LiteralNodeKey(
        byte Kind,
        Guid Id
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralNativeGraph : GraphAccess<LiteralScopeKey, LiteralNodeKey>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralRecursiveGraph : GraphAccess<LiteralScopeKey, LiteralNodeKey>;

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralScope
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralUser : INativeHostEntity
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public Guid Id { get; set; }
        public bool Enabled { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralGroup : INativeHostEntity
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public Guid Id { get; set; }
        public bool Enabled { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralUserGroup : INativeHostEntity
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public LiteralUser From { get; set; } = null!;
        public LiteralGroup To { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralGroupGroup : INativeHostEntity
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public long FromStorageId { get; set; }
        public long ToStorageId { get; set; }
        public LiteralGroup From { get; set; } = null!;
        public LiteralGroup To { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class LiteralUserUser : INativeHostEntity
    {
        public long Tenant { get; set; }
        public long Source { get; set; }
        public long StorageId { get; set; }
        public Guid FromId { get; set; }
        public Guid ToId { get; set; }
    }
}
