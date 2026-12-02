namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalMutationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceAsync_EmptyReplacement_RetainsEdgeAndIndependentData(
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
        var receipt = await context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        var windows = await context
            .Set<Window>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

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
        Assert.Equal(0, windows);
        Assert.Equal("retained", edge.Payload);
        Assert.Equal(1, sections);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceAsync_EmptySingleInterval_UsesPresenceWithoutDeletingNode(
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
        var receipt = await context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Node(1)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        var node = await context
            .Set<Node>()
            .AsNoTracking()
            .SingleAsync(row => row.Id == 1, cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, receipt.Outcome);
        Assert.False(node.Present);
        Assert.Null(node.Start);
        Assert.Null(node.End);
        Assert.Equal(
            2,
            await context
                .Set<Node>()
                .AsNoTracking()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceAsync_ExplicitRecurrence_ClearAssignsDisabledStateAndKeepsHostRow(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationRules (GraphId,Id,EdgeId,Enabled,Start,End,Count)
            VALUES (7,1,101,1,'2026-11-02 10:00:00','2026-11-02 12:00:00',1)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var changed = await context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken);

        var rule = await context
            .Set<Rule>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var count = await context
            .Set<Edge>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.False(rule.Enabled);
        Assert.Equal(1, count);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ReplaceAsync_ReplacingIndependentHostWindow_IsRejectedWithoutRewritingIt(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationIndependentWindows (GraphId,EdgeId,Start,End)
            VALUES (7,101,'2026-11-02 10:30:00','2026-11-02 11:00:00')
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Mutations()
            .Edge(101)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken));

        var independent = await context
            .Set<IndependentWindow>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var owned = await context
            .Set<Window>()
            .AsNoTracking()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(s_start.AddMinutes(30), GraphRelationalFeatureDecoding.StoredUtc(independent.Start));
        Assert.Equal(1, owned);
    }
}
