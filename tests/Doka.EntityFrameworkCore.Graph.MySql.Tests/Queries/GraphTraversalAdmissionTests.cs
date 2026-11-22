namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphTraversalAdmissionTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphTraversalAdmissionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string> PathAdmissionCases
    {
        get
        {
            var data = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, "node-reference");
                data.Add(target.Alias, "node-data");
                data.Add(target.Alias, "edge-reference");
                data.Add(target.Alias, "edge-data");
            }

            return data;
        }
    }

    public static TheoryData<string, string, GraphReferenceRole> MissingOperandCases
    {
        get
        {
            var data = new TheoryData<string, string, GraphReferenceRole>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, "source", GraphReferenceRole.Node);
                data.Add(target.Alias, "target", GraphReferenceRole.Node);
                data.Add(target.Alias, "both", GraphReferenceRole.Node);
                data.Add(target.Alias, "graph", GraphReferenceRole.Graph);
            }

            return data;
        }
    }

    public static TheoryData<string, string> RejectedStartCases
    {
        get
        {
            var data = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, "contains");
                data.Add(target.Alias, "reachability");
                data.Add(target.Alias, "shortest");
            }

            return data;
        }
    }

    public static TheoryData<string, string> UntranslatedMethodCases
    {
        get
        {
            var data = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                data.Add(target.Alias, "node");
                data.Add(target.Alias, "edge");
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ToListAsync_SharedMaterializationObserver_KeepsPositiveCountsIsolatedBetweenDatabases(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var first = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var second = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(first, cancellationToken);
        await GraphDirectReadTests.SeedLiteralAsync(second, cancellationToken);
        await using var firstContext = first.CreateContext();
        await using var secondContext = second.CreateContext();
        using var firstObservation = first.Probe.Observe();

        // Act
        var firstRows = await firstContext
            .Set<NativeNode>()
            .AsNoTracking()
            .OrderBy(row => row.StorageId)
            .Take(1)
            .ToListAsync(cancellationToken);

        List<NativeNode> secondRows;

        using (second.Probe.Observe())
        {
            secondRows = await secondContext
                .Set<NativeNode>()
                .AsNoTracking()
                .OrderBy(row => row.StorageId)
                .Take(1)
                .ToListAsync(cancellationToken);
        }

        // Assert
        Assert.Single(firstRows);
        Assert.Single(secondRows);
        Assert.Equal(1, first.Probe.HostConstructions);
        Assert.Equal(1, second.Probe.HostConstructions);
        Assert.Equal(1, first.Probe.HostMaterializations);
        Assert.Equal(1, second.Probe.HostMaterializations);
        Assert.NotEqual(first.Name, second.Name);
        Assert.Equal(0, first.Probe.OpenReaders);
        Assert.Equal(0, second.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(PathAdmissionCases))]
    public async Task WhereTraversalNodes_Admission_IsAppliedDuringSearchSoTheLongerLiteralRouteRemainsAvailable(
        string target,
        string predicate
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

        var original = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var scope = predicate switch
        {
            "node-reference" => original.WhereTraversalNodes(node => node.Key != 2),
            "node-data" => original.WhereTraversalNodeData<NativeNode>(node => node.Enabled),
            "edge-reference" => original.WhereTraversalEdges(edge => edge.Source != 1 || edge.Target != 2),
            "edge-data" => original.WhereTraversalEdgeData<NativeEdge>(edge => edge.Enabled),
            _ => throw new InvalidOperationException("The admission case does not identify a predicate."),
        };

        var query = scope.PathsBetween(1, 4);
        var constructionCommands = database.Probe.Commands.Count;

        var result = await query.ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(0, constructionCommands);
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);
        Assert.Equal(new long[] { 1, 3, 5 }, path.Select(step => step.From.Key));
        Assert.Equal(new long[] { 3, 5, 4 }, path.Select(step => step.To.Key));
        GraphDirectReadTests.AssertLiteralWitness(path, 1, 4);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(MissingOperandCases))]
    public async Task WhereTraversalNodes_RequiredReferences_PrecedeARejectedStartAndAnOrdinaryNegativeAnswer(
        string target,
        string operand,
        GraphReferenceRole expectedRole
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

        var graph = operand == "graph"
            ? 999L
            : 7L;

        var source = operand is "source" or "both"
            ? 404L
            : 1L;

        var destination = operand is "target" or "both"
            ? 405L
            : 4L;

        using var observation = database.Probe.Observe();

        // Act
        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(graph)
            .Structural()
            .WhereTraversalNodes(node => false);

        var query = scope.ReachabilityBetween(source, destination);
        var constructionCommands = database.Probe.Commands.Count;

        var error = await Record.ExceptionAsync(() => query.ExecuteAsync(cancellationToken));
        var commands = database.Probe.Commands;

        // Assert
        Assert.Equal(0, constructionCommands);
        Assert.Equal(
            expectedRole,
            Assert.IsType<GraphReferenceException>(error)
                .Role);

        if (operand == "target")
        {
            Assert.Contains(
                commands,
                command => command.Sql.Contains("`NativeNodes`", StringComparison.Ordinal)
                    && command.Parameters.Any(parameter => parameter.Value is long value && value == destination));
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(RejectedStartCases))]
    public async Task ContainsNodeAsync_PopulationExistenceAndRejectedStart_HaveExplicitTerminalOutcomes(
        string target,
        string operation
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
            .Structural()
            .WhereTraversalNodes(node => node.Key != 1);

        using var observation = database.Probe.Observe();
        bool? answer = null;
        GraphPathResult<long, long, SimpleEdgeKey<long>>? path = null;

        // Act
        switch (operation)
        {
            case "contains":
                answer = await scope.ContainsNodeAsync(1, cancellationToken);
                break;
            case "reachability":
                answer = await scope.CanReachAsync(1, 4, cancellationToken);
                break;
            case "shortest":
                path = await scope
                    .PathsBetween(1, 4)
                    .ShortestAsync(cancellationToken);

                break;
        }

        // Assert
        if (operation == "shortest")
        {
            var result = Assert.IsType<GraphPathResult<long, long, SimpleEdgeKey<long>>>(path);
            Assert.Equal(GraphPathOutcome.NoRoute, result.Outcome);
            Assert.Null(result.Path);
        }
        else
        {
            Assert.Equal(operation == "contains", answer);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(UntranslatedMethodCases))]
    public async Task WhereTraversalNodes_RowDependentUntranslatablePredicates_FailWithoutRunningClientCallbacks(
        string target,
        string predicate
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

        var original = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var counter = new UntranslatedPredicateCounter();
        using var observation = database.Probe.Observe();

        // Act
        var scope = predicate == "node"
            ? original.WhereTraversalNodes(node => counter.Accept(node.Key))
            : original.WhereTraversalEdges(edge => counter.Accept(edge.Source));

        var query = scope.ReachabilityBetween(1, 4);
        var constructionCommands = database.Probe.Commands.Count;
        var constructionCallbacks = counter.Calls;

        var error = await Record.ExceptionAsync(() => query.ExecuteAsync(cancellationToken));
        var callbacks = counter.Calls;

        // Assert
        Assert.Equal(0, constructionCommands);
        Assert.Equal(0, constructionCallbacks);
        var translation = Assert.IsType<InvalidOperationException>(error);
        Assert.Contains("translat", translation.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(
            @"Translation of method '[^']*UntranslatedPredicateCounter\.Accept' failed",
            translation.Message);

        Assert.Equal(0, callbacks);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task Observe_ReusedQueryDescriptions_BindFreshCaptureValuesBetweenCompletedLogicalCalls(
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

        long maximumAllowed = 3;
        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()

            // WHY: The test changes this bound between completed calls to verify that each execution reads current
            // values.
            // ReSharper disable once AccessToModifiedClosure
            .WhereTraversalNodes(node => node.Key <= maximumAllowed)
            .ReachabilityBetween(1, 4);

        bool first;
        IReadOnlyList<NativeCommandObservation> firstCommands;

        // Act
        using (database.Probe.Observe())
        {
            first = await query.ExecuteAsync(cancellationToken);
            firstCommands = database.Probe.Commands;
        }

        maximumAllowed = 4;
        bool second;
        IReadOnlyList<NativeCommandObservation> secondCommands;

        using (database.Probe.Observe())
        {
            second = await query.ExecuteAsync(cancellationToken);
            secondCommands = database.Probe.Commands;
        }

        // Assert
        Assert.False(first);
        Assert.True(second);

        foreach (var call in new[] { (Maximum: 3L, Commands: firstCommands), (Maximum: 4L, Commands: secondCommands) })
        {
            var userParameters = call
                .Commands
                .Where(command => command.Sql.Contains("`NativeNodes`", StringComparison.Ordinal))
                .SelectMany(command => command
                    .Parameters
                    .Where(parameter => parameter.Name.Contains(nameof(maximumAllowed), StringComparison.Ordinal))
                    .Select(parameter => (command.Sql, Parameter: parameter)))
                .ToArray();

            Assert.NotEmpty(userParameters);
            Assert.All(
                userParameters,
                observed =>
                {
                    Assert.Contains(observed.Parameter.Name, observed.Sql, StringComparison.Ordinal);
                    Assert.Equal(DbType.Int64, observed.Parameter.DbType);
                    Assert.Equal("Int64", observed.Parameter.NativeType);
                    Assert.Equal(call.Maximum, Assert.IsType<long>(observed.Parameter.Value));
                });
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private sealed class UntranslatedPredicateCounter
    {
        private int _calls;

        internal int Calls => Volatile.Read(ref _calls);

        internal bool Accept(
            long value
        )
        {
            Interlocked.Increment(ref _calls);

            return value > 0;
        }
    }
}
