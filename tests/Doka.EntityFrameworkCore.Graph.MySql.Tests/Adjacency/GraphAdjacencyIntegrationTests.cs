namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks public traversal against the actual configured and maintained adjacency relation.</summary>
public sealed class GraphAdjacencyIntegrationTests
{
    private readonly ITestOutputHelper _output;
    private readonly GraphDatabaseFixture _servers;

    public GraphAdjacencyIntegrationTests(
        GraphDatabaseFixture servers,
        ITestOutputHelper output
    )
    {
        _servers = servers;
        _output = output;
    }

    /// <summary>Exercises every explicit compact layout and simple or independently named edges.</summary>
    public static TheoryData<string, string, bool> Layouts => MaintenanceFixture.Layouts();

    /// <summary>Exercises absent activation and a same-length document drift despite an unchanged digest.</summary>
    public static TheoryData<string, string> InvalidCoverage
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
                cases.Add(target.Alias, "inactive");
                cases.Add(target.Alias, "document");
            }

            return cases;
        }
    }

    /// <summary>A declared but uninitialized adjacency is not an authoritative empty or direct graph.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_UninitializedCoverage_RejectsEdgeReadsWithoutCreatingState(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "native",
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await graph.CanReachAsync("first", "second", cancellationToken));

        var headers = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `Maint_Scope`",
            cancellationToken);

        _output.WriteLine(failure?.ToString() ?? "No failure");

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0L, headers);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Population and reflexive results require no derived state or write-on-read activation.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_NodeOnlyQueries_DoNotRequireOrReadAdjacencyCoverage(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "native",
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var present = await graph.ContainsNodeAsync("isolate", cancellationToken);
        var reflexive = await graph.CanReachAsync("isolate", "isolate", cancellationToken);
        var commands = database.Probe.Commands;

        // Assert
        Assert.True(present);
        Assert.True(reflexive);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("Maint_Scope", StringComparison.Ordinal)
                || command.Sql.Contains("Maint_Generation", StringComparison.Ordinal)
                || command.Sql.Contains("Maint_SimpleArc", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>A stale activation or same-digest document mismatch is a prerequisite failure, never
    /// no-route.</summary>
    [Theory]
    [MemberData(nameof(InvalidCoverage))]
    public async Task CanReachAsync_ActualActivationAnd_CompleteDocumentAreRequired(
        string target,
        string corruption
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "native",
            false,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<MaintenanceFixture.SimpleGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            corruption is "inactive"
                ? """
                UPDATE `Maint_Scope`
                SET `ActiveGeneration` = NULL, `ActiveShape` = NULL, `ActiveProof` = NULL WHERE `S0` = 7
                """
                : """
                UPDATE `Maint_Generation` SET `ShapeDocument` = CONCAT(X'00', SUBSTRING(`ShapeDocument`, 2))
                WHERE `S0` = 7
                """,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
            await graph.CanReachAsync("first", "second", cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Rebuilt coverage serves actual public paths through arc SQL, preserving original admission.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ReadAsync_PublicPairAndPathReads_ConsumeActiveArcsAndPreserveAdmission(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (named)
        {
            await context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }
        else
        {
            await context
                .Graph<MaintenanceFixture.SimpleGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }

        using var observation = database.Probe.Observe();

        // Act
        var result = named
            ? await ReadAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L)
                    .Structural(),
                cancellationToken)
            : await ReadAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L)
                    .Structural(),
                cancellationToken);

        var commands = database.Probe.Commands;
        var coverageCommands = commands
            .Where(command => command.Sql.Contains(
                "Maint_Scope",
                StringComparison.Ordinal))
            .ToArray();

        // Assert
        Assert.True(result.Forward);
        Assert.True(result.Backward);
        Assert.False(result.Blocked);
        Assert.False(result.Disconnected);
        Assert.Equal(1, result.PathEdges);
        Assert.Contains(
            commands,
            command => command.Sql.Contains(
                named
                    ? "Maint_MultiArc"
                    : "Maint_SimpleArc",
                StringComparison.Ordinal));

        Assert.Equal(5, coverageCommands.Length);
        Assert.All(
            coverageCommands,
            command => Assert.Contains(
                "Maint_Generation",
                command.Sql,
                StringComparison.Ordinal));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("FOR UPDATE", StringComparison.Ordinal)
                || command.Sql.Contains("LOCK IN SHARE MODE", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    /// <summary>Consumes the incoming arc index through the existing native reverse request contract.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ReverseAsync_Native_ReverseRequestsConsumeTheIncomingAdjacencyEndpoint(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (named)
        {
            await context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }
        else
        {
            await context
                .Graph<MaintenanceFixture.SimpleGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }

        using var observation = database.Probe.Observe();

        // Act
        var answer = named
            ? await ReverseAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L)
                    .Structural(),
                cancellationToken)
            : await ReverseAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L)
                    .Structural(),
                cancellationToken);

        // Assert
        Assert.True(answer);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                named
                    ? "Maint_MultiArc"
                    : "Maint_SimpleArc",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static Task<bool> ReverseAsync<TEdgeKey>(
        GraphScope<long, string, TEdgeKey> graph,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        var directed = graph.WhereTraversalEdgeData<MaintenanceFixture.Original>(row => row.Kind == "D");
        var request = directed.CreateRequest(
            GraphStructuralOperation.Reachability,
            "second",
            "first",
            false,
            GraphTraversalDirection.Reverse);

        return request
            .Binding
            .ResolveExecutor()
            .ReachabilityAsync(request, cancellationToken);
    }

    /// <summary>Reused narrow Host addresses do not replace different canonical node values of the same type.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ShortestAsync_ReusedNarrowHostAnchors_PreserveDistinctCanonicalNodeKeys(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<NativeDirectedGraph>(graph => graph.Adjacency(storage => storage
                    .ToTables("NarrowRead_")
                    .CompactNodeReferences()
                    .CompactOriginalReferences()));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        await MaintenanceFixture.ExecuteAsync(
            context,
            """
            INSERT INTO `NativeGraphs` (`Id`)
            VALUES (7);INSERT INTO `NativeNodes` (`StorageId`,`GraphId`,`Id`,`TenantId`,`Enabled`)
            VALUES (11,7,21,0,1),(12,7,22,0,1);INSERT INTO `NativeEdges` (`StorageId`,`GraphId`,`FromId`,
            `ToId`,`TenantId`,`Enabled`) VALUES (31,7,21,22,0,1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Structural();

        await graph.RebuildAsync(cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var result = await graph
            .PathsBetween(21L, 22L)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        Assert.Equal(21L, result.Path!.Start.Key);
        Assert.Equal(22L, result.Path.End.Key);
        Assert.Single(result.Path);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "NarrowRead_SimpleArc",
                StringComparison.Ordinal));

        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "NarrowRead_CompactNode",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    private static async Task<(bool Forward, bool Backward, bool Blocked, bool Disconnected, int PathEdges)>
        ReadAsync<TEdgeKey>(
            GraphScope<long, string, TEdgeKey> graph,
            CancellationToken cancellationToken
        )
        where TEdgeKey : notnull
    {
        var forward = await graph.CanReachAsync("FIRST", "second", cancellationToken);
        var backward = await graph.CanReachAsync("second", "first", cancellationToken);
        var blocked = await graph
            .WhereTraversalEdgeData<MaintenanceFixture.Original>(row => row.Kind == "D")
            .CanReachAsync("second", "first", cancellationToken);

        var disconnected = await graph.CanReachAsync("first", "lonely", cancellationToken);
        var path = await graph
            .PathsBetween("first", "second")
            .ShortestAsync(cancellationToken);

        return (forward, backward, blocked, disconnected, path.Path?.Count ?? -1);
    }
}
