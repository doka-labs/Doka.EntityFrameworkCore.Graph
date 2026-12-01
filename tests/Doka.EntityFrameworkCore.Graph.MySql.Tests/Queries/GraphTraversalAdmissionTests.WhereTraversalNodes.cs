namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTraversalAdmissionTests
{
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
}
