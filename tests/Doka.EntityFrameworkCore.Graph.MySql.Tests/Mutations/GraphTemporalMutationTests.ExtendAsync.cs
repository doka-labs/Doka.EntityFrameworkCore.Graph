namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalMutationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ExtendAsync_PrivateVersions_PreserveEffectiveNoopsAndRejectStaleAvailabilityUpdates(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken, versions: true);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var edge = graph
            .Mutations()
            .Edge(101);

        var before = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var unchanged = await edge
            .IfVersion(before)
            .Availability
            .ExtendAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddHours(1))]),
                cancellationToken);

        var noopVersion = await edge.ReadVersionAsync(cancellationToken);
        var changed = await edge
            .IfVersion(before)
            .Availability
            .WithdrawAsync(
                GraphWindowSet.Create([new GraphTimeWindow(s_start, s_start.AddMinutes(30))]),
                cancellationToken);

        var after = await edge.ReadVersionAsync(cancellationToken);
        var stale = await Record.ExceptionAsync(() => edge
            .IfVersion(before)
            .Availability
            .ReplaceAsync(GraphWindowSet.Empty, cancellationToken));

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(before.Export(), noopVersion.Export());
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(stale)
                .Reason);

        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ExtendAsync_UnboundedDailyRule_ProvesCoveredExtensionsFromOnlyTheFiniteInputDemand(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("DELETE FROM TemporalMutationWindows", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            "UPDATE TemporalMutationSections SET Start=NULL,End=NULL",
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationRules (GraphId,Id,EdgeId,Enabled,Start,End,Count)
            VALUES (7,1,101,1,'2026-11-02 10:00:00','2026-11-02 12:00:00',NULL)
            """,
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var availability = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 5000 })
            .Mutations()
            .Edge(101)
            .Availability;

        using var observation = database.Probe.Observe();

        // Act
        var first = await availability.ExtendAsync(
            GraphWindowSet.Create(
            [
                new GraphTimeWindow(
                    s_start.AddDays(1),
                    s_start
                        .AddDays(1)
                        .AddHours(1)),
            ]),
            cancellationToken);

        var firstCommands = database.Probe.Commands.Count(command => command.Sql.Contains(
            "TemporalMutationRules",
            StringComparison.Ordinal));

        using var repeated = database.Probe.Observe();
        var distant = await availability.ExtendAsync(
            GraphWindowSet.Create(
            [
                new GraphTimeWindow(
                    s_start.AddYears(100),
                    s_start
                        .AddYears(100)
                        .AddHours(1)),
            ]),
            cancellationToken);

        var distantCommands = database.Probe.Commands.Count(command => command.Sql.Contains(
            "TemporalMutationRules",
            StringComparison.Ordinal));

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, first.Outcome);
        Assert.Equal(GraphChangeOutcome.Unchanged, distant.Outcome);
        Assert.True(firstCommands > 0);
        Assert.Equal(firstCommands, distantCommands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
