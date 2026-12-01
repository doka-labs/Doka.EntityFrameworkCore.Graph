namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalMutationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task WithdrawAsync_Withdraw_SplitsOwnedWindowsAndKeepsIdentityPayloadAndProfile(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var writer = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations();

        // Act
        var receipt = await writer
            .Edge(101)
            .Availability
            .WithdrawAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start.AddMinutes(30), s_start.AddHours(1))]),
                cancellationToken);

        var windows = await context
            .Set<Window>()
            .AsNoTracking()
            .OrderBy(row => row.Start)
            .ToListAsync(cancellationToken);

        var edge = await context
            .Set<Edge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var sections = await context
            .Set<Section>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.Equal(2, windows.Count);
        Assert.Equal(s_start, GraphRelationalFeatureDecoding.StoredUtc(windows[0].Start));
        Assert.Equal(s_start.AddMinutes(30), GraphRelationalFeatureDecoding.StoredUtc(windows[0].End));
        Assert.Equal(s_start.AddHours(1), GraphRelationalFeatureDecoding.StoredUtc(windows[1].Start));
        Assert.Equal(s_start.AddHours(2), GraphRelationalFeatureDecoding.StoredUtc(windows[1].End));
        Assert.Equal("retained", edge.Payload);
        Assert.Equal(101, edge.Id);
        Assert.Equal(1, sections);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task WithdrawAsync_SingleInterval_SplitIsDistinctAndPreservesActualOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Node(1)
            .Availability
            .WithdrawAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]),
                cancellationToken));

        var node = await context
            .Set<Node>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == 1, cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.UnrepresentableTemporalResult,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.True(node.Present);
        Assert.Null(node.Start);
        Assert.Null(node.End);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task WithdrawAsync_RecurrenceWithdrawal_AddsRuleLocalCutsAndRepeatIsUnchanged(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("DELETE FROM TemporalMutationWindows", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationRules (GraphId,Id,EdgeId,Enabled,Start,End,Count)
            VALUES (7,1,101,1,'2026-11-02 10:00:00','2026-11-02 12:00:00',1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var availability = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .Availability;

        var cut = GraphWindowSet.Create([new GraphTimeWindow(s_start.AddMinutes(30), s_start.AddHours(1))]);

        // Act
        var changed = await availability.WithdrawAsync(cut, cancellationToken);
        var unchanged = await availability.WithdrawAsync(cut, cancellationToken);
        var cuts = await context
            .Set<Cut>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var rules = await context
            .Set<Rule>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        var singleCut = Assert.Single(cuts);
        Assert.Equal(1, singleCut.RuleId);
        Assert.Equal(s_start.AddMinutes(30), GraphRelationalFeatureDecoding.StoredUtc(singleCut.Start));
        var rule = Assert.Single(rules);
        Assert.True(rule.Enabled);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task WithdrawAsync_Feature_ChangesReplaceExistingDerivedRowsAndRepeatedStateKeepsOneTopology(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, adjacency: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural();

        await graph.RebuildAsync(cancellationToken);
        var windows = GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]);
        var replacement = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(
                new GraphTimeWindow(s_start, s_start.AddHours(2)),
                TimeSpan.FromMinutes(2)),
        ]);

        var edge = graph
            .Mutations()
            .Edge(101);

        // Act
        var availability = await edge.Availability.WithdrawAsync(windows, cancellationToken);
        var duration = await edge
            .WithDurations(s_profile)
            .ReplaceProfileAsync(replacement, cancellationToken);

        var unchanged = await edge
            .WithDurations(s_profile)
            .ReplaceProfileAsync(replacement, cancellationToken);

        var reachable = await graph.CanReachAsync(1, 2, cancellationToken);
        var owners = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `TemporalMutationAdj_MultiOwner`",
            cancellationToken);

        var arcs = await MaintenanceFixture.ScalarAsync(
            context,
            "SELECT COUNT(*) FROM `TemporalMutationAdj_MultiArc`",
            cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, availability.Outcome);
        Assert.Equal(GraphChangeOutcome.Changed, duration.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.True(reachable);
        Assert.Equal(1, owners);
        Assert.Equal(1, arcs);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
