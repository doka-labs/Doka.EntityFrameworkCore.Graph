namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAsOfTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CanReachAsync_NativePeriodicCalendarAndRuleLocalExceptions_KeepCountsWithoutRefill(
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

        // Act
        var excludedFirst = await graph
            .AsOf(s_start.AddHours(2.5))
            .CanReachAsync(1, 2, cancellationToken);

        var second = await graph
            .AsOf(
                s_start
                    .AddDays(1)
                    .AddHours(2.5))
            .CanReachAsync(1, 2, cancellationToken);

        var noRefill = await graph
            .AsOf(
                s_start
                    .AddDays(2)
                    .AddHours(2.5))
            .CanReachAsync(1, 2, cancellationToken);

        var calendar = await graph
            .AsOf(s_start.AddHours(4))
            .CanReachAsync(2, 4, cancellationToken);

        var calendarCut = await graph
            .AsOf(
                s_start
                    .AddHours(4)
                    .AddMinutes(20))
            .CanReachAsync(2, 4, cancellationToken);

        var calendarAfterCut = await graph
            .AsOf(
                s_start
                    .AddHours(4)
                    .AddMinutes(30))
            .CanReachAsync(2, 4, cancellationToken);

        var calendarSecond = await graph
            .AsOf(
                s_start
                    .AddDays(1)
                    .AddHours(4))
            .CanReachAsync(2, 4, cancellationToken);

        var calendarNoRefill = await graph
            .AsOf(
                s_start
                    .AddDays(2)
                    .AddHours(4))
            .CanReachAsync(2, 4, cancellationToken);

        var foreignOwner = await graph
            .AsOf(s_start)
            .CanReachAsync(4, 1, cancellationToken);

        // Assert
        Assert.False(excludedFirst);
        Assert.True(second);
        Assert.False(noRefill);
        Assert.True(calendar);
        Assert.False(calendarCut);
        Assert.True(calendarAfterCut);
        Assert.True(calendarSecond);
        Assert.False(calendarNoRefill);
        Assert.False(foreignOwner);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CanReachAsync_InvalidStoredInterval_FailsTemporalReadAndReleasesItsActualNativeOwner(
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
        await using (var changed = database.CreateContext())
        {
            await changed
                .Set<Node>()
                .Where(row => row.GraphId == 7 && row.Id == 4)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(row => row.Start, s_start.AddHours(1))
                        .SetProperty(row => row.End, s_start),
                    cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<TemporalGraph>()
            .InGraph(7);

        // Act
        var failure = await Record.ExceptionAsync(() => graph
            .AsOf(s_start)
            .CanReachAsync(1, 2, cancellationToken));

        var structural = await graph
            .Structural()
            .CanReachAsync(1, 2, cancellationToken);

        // Assert
        Assert.Equal(
            GraphTimeFailureReason.ReversedWindow,
            Assert.IsType<GraphTimeException>(failure)
                .Reason);

        Assert.True(structural);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task CanReachAsync_Declared_ClearAssignmentDisablesItsRuleButMalformedActiveRuleNeverMeansAbsence(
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

        var instant = s_start
            .AddDays(1)
            .AddHours(2.5);

        // Act
        var before = await graph
            .AsOf(instant)
            .CanReachAsync(1, 2, cancellationToken);

        await context
            .Set<Periodic>()
            .Where(row => row.GraphId == 7)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(row => row.Enabled, false)
                    .SetProperty(row => row.Count, 0L),
                cancellationToken);

        var cleared = await graph
            .AsOf(instant)
            .CanReachAsync(1, 2, cancellationToken);

        await context
            .Set<Periodic>()
            .Where(row => row.GraphId == 7)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(row => row.Enabled, true),
                cancellationToken);

        var malformed = await Record.ExceptionAsync(() => graph
            .AsOf(instant)
            .CanReachAsync(1, 2, cancellationToken));

        // Assert
        Assert.True(before);
        Assert.False(cleared);
        Assert.IsType<GraphRecurrenceException>(malformed);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
