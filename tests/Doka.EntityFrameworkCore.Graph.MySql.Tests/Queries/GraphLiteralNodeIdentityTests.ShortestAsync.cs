namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLiteralNodeIdentityTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
            command => command.Sql.Contains("ByteUsers", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("ByteGroups", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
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
            source => Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.SourceKey!.BindingKind));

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
            Assert.IsType<GraphPath<LiteralScopeKey, LiteralNodeKey, SimpleEdgeKey<LiteralNodeKey>>>(baseline.Path));

        Assert.Equal(GraphPathOutcome.NoRoute, rejected.Outcome);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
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
            var actual =
                Assert.IsType<GraphPath<LiteralScopeKey, LiteralNodeKey, SimpleEdgeKey<LiteralNodeKey>>>(path.Path);

            Assert.Equal(hops, actual.Count);
            Assert.Equal(from, actual[0].From.Key);
            Assert.Equal(to, actual[^1].To.Key);
        }

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }
}
