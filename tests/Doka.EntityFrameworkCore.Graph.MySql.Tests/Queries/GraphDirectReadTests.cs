namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphDirectReadTests
{
    private static readonly string[] s_expectedString0Off = ["0", "OFF"];

    private static readonly string[] s_expectedStringNativeEdgesNativeGraphsNativeNodes =
        ["NativeEdges", "NativeGraphs", "NativeNodes"];

    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphDirectReadTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    public static TheoryData<string> SelectedTargets
    {
        get
        {
            var data = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias);
            }

            return data;
        }
    }

    public static TheoryData<string, long, long, bool> ReachabilityCases
    {
        get
        {
            var data = new TheoryData<string, long, long, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, 1, 4, true);
                data.Add(target.Alias, 4, 1, false);
                data.Add(target.Alias, 1, 6, false);
                data.Add(target.Alias, 6, 6, true);
                data.Add(target.Alias, 1, 1, true);
                data.Add(target.Alias, 6, 1, false);
            }

            return data;
        }
    }

    public static TheoryData<string, long, long, int> ShortestPathCases
    {
        get
        {
            var data = new TheoryData<string, long, long, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, 1, 4, 2);
                data.Add(target.Alias, 1, 5, 2);
                data.Add(target.Alias, 2, 5, 3);
                data.Add(target.Alias, 5, 4, 1);
                data.Add(target.Alias, 6, 6, 0);
                data.Add(target.Alias, 1, 6, -1);
            }

            return data;
        }
    }

    internal static IReadOnlyList<(long From, long To)> LiteralEdges { get; } = Array.AsReadOnly(
        new (long From, long To)[]
        {
            (1, 2),
            (2, 4),
            (1, 3),
            (3, 5),
            (5, 4),
            (5, 3),
            (2, 1),
            (4, 4),
        });

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ContainsNodeAsync_ContainsNode_ReadsAnOwnedNativeGraph(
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

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 11,
                    Enabled = true,
                    Payload = "This unrelated host payload must not be materialized by ContainsNode.",
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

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
        var exists = await scope.ContainsNodeAsync(11, cancellationToken);
        var commands = database.Probe.Commands;
        var openReaders = database.Probe.OpenReaders;
        var constructions = database.Probe.HostConstructions;
        var materializations = database.Probe.HostMaterializations;
        _output.WriteLine(JsonSerializer.Serialize(database.Target));
        _output.WriteLine(JsonSerializer.Serialize(database.ServerFacts));

        // WHY: Report the captured native command snapshot in its recorded order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var commandIndex = 0; commandIndex < commands.Count; commandIndex++)
        {
            var command = commands[commandIndex];
            _output.WriteLine(command.Sql);
            _output.WriteLine(JsonSerializer.Serialize(command.Parameters));
        }

        // Assert
        Assert.True(exists);
        Assert.Contains(database.ServerFacts.ReadOnlyMode, s_expectedString0Off);
        Assert.Contains(commands, command => command.Sql.Contains("NativeNodes", StringComparison.Ordinal));
        var qualification = Assert.Single(
            commands,
            command =>
                command.Sql.Contains("information_schema.TABLES", StringComparison.Ordinal));

        Assert.Equal(
            s_expectedStringNativeEdgesNativeGraphsNativeNodes,
            qualification
                .Parameters
                .Where(parameter => parameter.Name.StartsWith("@t", StringComparison.Ordinal))
                .Select(parameter => Assert.IsType<string>(parameter.Value))
                .Order(StringComparer.Ordinal));

        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, openReaders);
        Assert.Equal(0, constructions);
        Assert.Equal(0, materializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);

        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ReachabilityCases))]
    public async Task ExecuteAsync_DirectReachability_MatchesLiteralCyclesDiamondsAndIsolatedNodes(
        string target,
        long source,
        long destination,
        bool expected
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

        await SeedLiteralAsync(database, cancellationToken);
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
        var reachable = await scope
            .ReachabilityBetween(source, destination)
            .ExecuteAsync(cancellationToken);

        var commands = database.Probe.Commands;

        // Assert
        Assert.Equal(expected, reachable);
        Assert.Contains(commands, command => command.Sql.Contains("NativeNodes", StringComparison.Ordinal));
        Assert.All(commands, command => Assert.Equal(0, command.OpenReadersAtStart));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ShortestPathCases))]
    public async Task ShortestAsync_DirectShortestPaths_MatchIndependentLiteralHopCounts(
        string target,
        long source,
        long destination,
        int expectedHops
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

        await SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .PathsBetween(source, destination);

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(
            expectedHops < 0
                ? GraphPathOutcome.NoRoute
                : GraphPathOutcome.Found,
            result.Outcome);

        if (expectedHops < 0)
        {
            Assert.Null(result.Path);
        }
        else
        {
            var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);
            Assert.Equal(expectedHops, path.Count);
            AssertLiteralWitness(path, source, destination);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task FindAsync_Direct_FindReturnsAnOwnedWitnessUsingOnlyLiteralOriginalEdges(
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

        await SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .PathsBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var result = await query.FindAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        AssertLiteralWitness(Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path), 1, 4);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task Observe_CorrespondingContainsQueries_KeepSqlShapeAndTypedParametersForDistinctAndEqualKeys(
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

        await using (var seed = database.CreateContext())
        {
            seed.AddRange(
                new NativeGraphInstance { Id = 7 },
                new NativeGraphInstance { Id = 8 },
                new NativeGraphInstance { Id = 33 });

            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 11,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 22,
                },
                new NativeNode
                {
                    GraphId = 8,
                    Id = 23,
                },
                new NativeNode
                {
                    GraphId = 33,
                    Id = 33,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var inputs = new (long Graph, long Node, bool Expected)[] { (7, 11, true), (8, 22, false), (33, 33, true) };
        var observed = new List<(long Graph, long Node, bool Expected, bool Actual,
            IReadOnlyList<NativeCommandObservation> Commands)>();

        // Act
        foreach (var input in inputs)
        {
            using var observation = database.Probe.Observe();
            var scope = context
                .Graph<NativeDirectedGraph>()
                .InGraph(input.Graph)
                .Structural();

            var actual = await scope.ContainsNodeAsync(input.Node, cancellationToken);
            observed.Add((input.Graph, input.Node, input.Expected, actual, database.Probe.Commands));
        }

        // Assert
        var firstGraph = Assert.Single(
            observed[0].Commands,
            command =>
                command.Sql.Contains("`NativeGraphs`", StringComparison.Ordinal));

        var firstNode = Assert.Single(
            observed[0].Commands,
            command =>
                command.Sql.Contains("`NativeNodes`", StringComparison.Ordinal));

        // WHY: Assert each captured graph and node observation against its paired commands.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var observationIndex = 0; observationIndex < observed.Count; observationIndex++)
        {
            var item = observed[observationIndex];
            var graph = Assert.Single(
                item.Commands,
                command =>
                    command.Sql.Contains("`NativeGraphs`", StringComparison.Ordinal));

            var node = Assert.Single(
                item.Commands,
                command =>
                    command.Sql.Contains("`NativeNodes`", StringComparison.Ordinal));

            var graphParameter = Assert.Single(graph.Parameters, parameter => parameter.DbType == DbType.Int64);
            var nodeParameters = node
                .Parameters
                .Where(parameter => parameter.DbType == DbType.Int64)
                .ToArray();

            Assert.Equal(item.Expected, item.Actual);
            Assert.Equal(firstGraph.Sql, graph.Sql);
            Assert.Equal(firstNode.Sql, node.Sql);
            Assert.Equal(item.Graph, Assert.IsType<long>(graphParameter.Value));
            Assert.Equal("Int64", graphParameter.NativeType);
            Assert.Collection(
                nodeParameters,
                parameter => Assert.Equal("Int64", parameter.NativeType),
                parameter => Assert.Equal("Int64", parameter.NativeType));

            Assert.Equal(
                new[] { item.Graph, item.Node }.Order(),
                nodeParameters
                    .Select(parameter => Assert.IsType<long>(parameter.Value))
                    .Order());

            Assert.Equal(
                nodeParameters.Length,
                nodeParameters
                    .Select(parameter => parameter.Name)
                    .Distinct(StringComparer.Ordinal)
                    .Count());

            _output.WriteLine(graph.Sql);
            _output.WriteLine(JsonSerializer.Serialize(graph.Parameters));
            _output.WriteLine(node.Sql);
            _output.WriteLine(JsonSerializer.Serialize(node.Parameters));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    internal static async Task SeedLiteralAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(new NativeGraphInstance { Id = 7 });

        foreach (var id in new long[]
            {
                1,
                2,
                3,
                4,
                5,
                6,
            })
        {
            seed.Add(
                new NativeNode
                {
                    GraphId = 7,
                    Id = id,
                    Enabled = id != 2,
                    Payload = "Unrelated node payload",
                });
        }

        var literalEdges = LiteralEdges;

        // WHY: Seed the read-only literal edge list in its declared fixture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var edgeIndex = 0; edgeIndex < literalEdges.Count; edgeIndex++)
        {
            var edge = literalEdges[edgeIndex];
            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = edge.From,
                    ToId = edge.To,
                    Enabled = edge != (1L, 2L),
                    Payload = "Unrelated edge payload",
                });
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    internal static void AssertLiteralWitness(
        GraphPath<long, long, SimpleEdgeKey<long>> path,
        long source,
        long destination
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

            Assert.Contains((step.From.Key, step.To.Key), LiteralEdges);
            Assert.Equal(7, step.Edge.Graph.Key);
            Assert.Equal(EdgeKind.Directed, step.Edge.Kind);
            Assert.False(step.IsReversed);
            Assert.Equal(new SimpleEdgeKey<long>(step.From.Key, step.To.Key, EdgeKind.Directed), step.Edge.Key);
        }
    }
}
