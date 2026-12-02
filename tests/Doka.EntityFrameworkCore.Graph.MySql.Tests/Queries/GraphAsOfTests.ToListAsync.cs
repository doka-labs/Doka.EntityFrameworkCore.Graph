namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAsOfTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_ExplicitView_PreservesTicksAndDistinguishesPopulationFromTraversal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var ordinary = context
            .Graph<TemporalGraph>()
            .InGraph(7);

        var input = DateTime.SpecifyKind(
            s_start
                .AddHours(-2)
                .AddTicks(7),
            DateTimeKind.Unspecified);

        s_conversions.Value = 0;
        var scope = ordinary
            .AsOf(input)
            .WithQueryOptions(new GraphQueryOptions());

        var captured = scope.CaptureReadRequest();
        var blocked = scope
            .WhereTraversalNodes(_ => false)
            .WhereTraversalEdges(_ => false);

        using var observation = database.Probe.Observe();

        // Act
        var nodes = await blocked
            .Nodes
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var edges = await blocked
            .Edges
            .Select(edge => edge.Key)
            .ToListAsync(cancellationToken);

        var contains = await blocked.ContainsNodeAsync(1, cancellationToken);
        var absentAvailability = await scope.ContainsNodeAsync(3, cancellationToken);
        var route = await scope.CanReachAsync(1, 2, cancellationToken);
        var blockedRoute = await blocked.CanReachAsync(1, 2, cancellationToken);
        var unavailableTarget = await scope.CanReachAsync(1, 3, cancellationToken);
        var selfUnavailable = await scope.CanReachAsync(3, 3, cancellationToken);
        var before = await ordinary
            .AsOf(
                s_start
                    .AddHours(1)
                    .AddTicks(-1))
            .CanReachAsync(1, 2, cancellationToken);

        var atEnd = await ordinary
            .AsOf(s_start.AddHours(1))
            .CanReachAsync(1, 2, cancellationToken);

        var reset = scope
            .Structural()
            .CaptureReadRequest();

        // Assert
        Assert.Equal(s_start.AddTicks(7), captured.AsOfUtc);
        Assert.Equal(1, s_conversions.Value);
        Assert.Null(reset.AsOfUtc);
        Assert.True(reset.ExplicitStructural);
        Assert.Equal(new long[] { 1, 2, 4 }, nodes.Order());
        Assert.Equal(new long[] { 101 }, edges);
        Assert.True(contains);
        Assert.False(absentAvailability);
        Assert.True(route);
        Assert.False(blockedRoute);
        Assert.False(unavailableTarget);
        Assert.False(selfUnavailable);
        Assert.True(before);
        Assert.False(atEnd);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ToListAsync_SetPathAndPageResults_ConsumeTheExactViewAndBindPositionsToIt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7);

        var view = graph.AsOf(new DateTimeOffset(s_start));

        // Act
        var reached = await view
            .ReachableFrom(1)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        var adjacent = await view
            .OutgoingEdgesOf(1)
            .Select(edge => edge.Key)
            .ToListAsync(cancellationToken);

        var path = await view
            .PathsBetween(1, 2)
            .ShortestAsync(cancellationToken);

        var missingPath = await view
            .PathsBetween(1, 3)
            .ShortestAsync(cancellationToken);

        var page = await view
            .Nodes
            .Select(node => node.Key)
            .ToPageAsync(new GraphPageRequest.Offset(0, 1, true), cancellationToken);

        var exported = page.After!.Export();
        var nextView = graph
            .AsOf(s_start.AddTicks(1))
            .Nodes
            .Select(node => node.Key);

        var mismatch = Record.Exception(() => nextView.ImportPosition(exported));

        // Assert
        Assert.Equal(new long[] { 2 }, reached);
        Assert.Equal(new long[] { 101 }, adjacent);
        Assert.Equal(GraphPathOutcome.Found, path.Outcome);
        Assert.Equal(GraphPathOutcome.NoRoute, missingPath.Outcome);
        Assert.Equal(3, page.TotalCount);
        Assert.NotNull(mismatch);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
