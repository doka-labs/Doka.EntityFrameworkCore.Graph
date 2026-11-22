namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphQualificationTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphQualificationTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InspectSupport_Inspect_SupportKeepsTheConnectionClosedAndReportsExecutionPrerequisites(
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

        await using var context = database.CreateContext();
        var query = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachabilityBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var support = query.InspectSupport();
        var exploratory = query.InspectSupport(exploratory: true);
        var path = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .PathsBetween(1, 4)
            .InspectSupport(PathQueryOperation.Shortest);

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Contains(support.Requirements, requirement => requirement.Code == "CompatibleHostReadViewRequired");
        Assert.Contains(support.Requirements, requirement => requirement.Code == "NativeQueryTranslationRequired");
        Assert.Equal(support.Status, exploratory.Status);
        Assert.Equal(support.Status, path.Status);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);

        Assert.Empty(database.Probe.Commands);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InspectSupport_HostNodesDataPredicate_UsesTheMappedHostPopulationInActualNativePathAdmission(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureHostNodes,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = context
            .Graph<NativeHostGraph>()
            .InGraph(7)
            .Structural()
            .WhereTraversalNodeData<NativeNode>(row => row.Enabled)
            .PathsBetween(1, 4);

        // Act
        var support = query.InspectSupport(PathQueryOperation.Shortest);
        using var observation = database.Probe.Observe();

        var result = await query.ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);
        Assert.Equal(new long[] { 1, 3, 5 }, path.Select(step => step.From.Key));
        Assert.Equal(new long[] { 3, 5, 4 }, path.Select(step => step.To.Key));
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "`Enabled`",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InspectSupport_UnmappedDataPredicate_IsRejectedByTheSameInspectedAndExecutedRequestBeforeIo(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureHostNodes,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        var query = context
            .Graph<NativeHostGraph>()
            .InGraph(7)
            .Structural()
            .WhereTraversalNodeData<NativeAccessRule>(rule => rule.TenantId == 7)
            .ReachabilityBetween(1, 4);

        using var observation = database.Probe.Observe();

        // Act
        var support = query.InspectSupport();
        var error = await Record.ExceptionAsync(() => query.ExecuteAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphSupportStatus.Unsupported, support.Status);
        Assert.Contains(support.Requirements, requirement => requirement.Code == "MappedNodeDataRequired");
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
        Assert.Equal(
            ConnectionState.Closed,
            context.Database.GetDbConnection()
                .State);
    }
}
