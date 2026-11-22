namespace Doka.EntityFrameworkCore.Graph.Tests;

/// <summary>Checks the shared temporal semantic rules independently of native row transport.</summary>
public sealed class GraphTemporalCoverageTests
{
    private static readonly DateTime s_epoch = new(
        2026,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    /// <summary>Deactivation preserves Host exceptions; graph-owned exceptions follow their cleared rule.</summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public void ShouldDeleteExceptionOnClear_Recurrence_ClearUsesTheExactExceptionOwnership(
        bool graphOwned,
        bool deletingRule,
        bool remove
    )
    {
        // Arrange
        var ownership = graphOwned;

        // Act
        var actual = GraphTemporalWriteValues.ShouldDeleteExceptionOnClear(ownership, deletingRule);

        // Assert
        Assert.Equal(remove, actual);
    }

    /// <summary>A rule cannot be deleted while independently owned Host exceptions still reference it.</summary>
    [Fact]
    public void ShouldDeleteExceptionOnClear_RecurrenceRowDeletion_RejectsAnIndependentlyOwnedHostException()
    {
        // Arrange
        const bool graphOwned = false;

        // Act
        var failure = Record.Exception(() => GraphTemporalWriteValues.ShouldDeleteExceptionOnClear(graphOwned, true));

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);
    }

    [Fact]
    public void RequireIndependent_Replacement_PreservesIndependentFunctionWhileChangingOtherDomains()
    {
        // Arrange
        var execution = Execution();
        var host = Constant(new GraphTimeWindow(s_epoch, s_epoch.AddHours(1)), 5);
        var replacement = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(null, s_epoch), TimeSpan.FromSeconds(9)),
            new GraphDurationSection.Constant(
                new GraphTimeWindow(s_epoch, s_epoch.AddHours(1)),
                TimeSpan.FromSeconds(5)),
            new GraphDurationSection.Constant(new GraphTimeWindow(s_epoch.AddHours(1), null), TimeSpan.FromSeconds(12)),
        ]);

        // Act
        var failure = Record.Exception(() => GraphTemporalWriteValues.RequireIndependent(replacement, host, execution));

        // Assert
        Assert.Null(failure);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RequireIndependent_Replacement_CannotChangeOrRemoveIndependentDurationCoverage(
        bool changed
    )
    {
        // Arrange
        var execution = Execution();
        var host = Constant(new GraphTimeWindow(s_epoch, s_epoch.AddHours(1)), 5);
        var replacement = changed
            ? Constant(new GraphTimeWindow(null, null), 6)
            : Constant(new GraphTimeWindow(null, s_epoch), 5);

        // Act
        var failure = Record.Exception(() => GraphTemporalWriteValues.RequireIndependent(replacement, host, execution));

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    [Fact]
    public void RequireIndependent_Replacement_AcceptsAnIndependentIntervalInsideOneLargerEqualSection()
    {
        // Arrange
        var execution = Execution();
        var host = Constant(new GraphTimeWindow(s_epoch, s_epoch.AddHours(1)), 5);
        var replacement = Constant(new GraphTimeWindow(null, null), 5);

        // Act
        var failure = Record.Exception(() => GraphTemporalWriteValues.RequireIndependent(replacement, host, execution));

        // Assert
        Assert.Null(failure);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    [Fact]
    public async Task RelatesAsync_RecurringRelation_ProvesFarFutureCoverageWithoutAFixedHorizon()
    {
        // Arrange
        var execution = Execution();
        var recurrence = Daily();
        var requested = GraphWindowSet.Create(
        [
            new GraphTimeWindow(
                s_epoch.AddYears(100),
                s_epoch
                    .AddYears(100)
                    .AddMinutes(30)),
        ]);

        // Act
        var covered = await GraphTemporalCoverage.RelatesAsync(
            GraphWindowSet.Empty,
            [recurrence],
            requested,
            true,
            execution,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(covered);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    [Fact]
    public async Task RelatesAsync_RuleLocalException_RemovesTheRequestedRecurringCoverage()
    {
        // Arrange
        var execution = Execution();
        var input = GraphWindowSet.Create([new GraphTimeWindow(s_epoch, s_epoch.AddMinutes(30))]);
        var recurrence = Daily(input);

        // Act
        var overlaps = await GraphTemporalCoverage.RelatesAsync(
            GraphWindowSet.Empty,
            [recurrence],
            input,
            false,
            execution,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.False(overlaps);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    [Fact]
    public async Task RelatesAsync_RecurringCoverage_JoinsWithAFiniteContributionBeforeReportingFullCoverage()
    {
        // Arrange
        var execution = Execution();
        var requested = GraphWindowSet.Create([new GraphTimeWindow(s_epoch, s_epoch.AddHours(2))]);
        var finite = GraphWindowSet.Create([new GraphTimeWindow(s_epoch.AddHours(1), s_epoch.AddHours(2))]);

        // Act
        var covered = await GraphTemporalCoverage.RelatesAsync(
            finite,
            [Daily()],
            requested,
            true,
            execution,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.True(covered);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HasRecurringCoverageAsync_ProfileGap_IsRejectedOnlyWhenAnActualRecurrenceUsesIt(
        bool available
    )
    {
        // Arrange
        var execution = Execution();
        var start = available
            ? s_epoch
            : s_epoch.AddHours(2);

        var end = start.AddMinutes(30);
        var profile = GraphDurationProfile.Create(
        [
            new GraphDurationSection.Constant(new GraphTimeWindow(null, start), TimeSpan.Zero),
            new GraphDurationSection.Constant(new GraphTimeWindow(end, null), TimeSpan.Zero),
        ]);

        // Act
        var covered = await GraphTemporalCoverage.HasRecurringCoverageAsync(
            profile,
            [Daily()],
            execution,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(!available, covered);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    [Fact]
    public async Task RelatesAsync_Cancellation_PreservesItsTokenAndReleasesTemporalCursorReservations()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 512 },
            cancellation.Token);

        var input = GraphWindowSet.Create([new GraphTimeWindow(s_epoch, s_epoch.AddHours(1))]);
        await cancellation.CancelAsync();

        // Act
        var failure = await Record.ExceptionAsync(async () => await GraphTemporalCoverage.RelatesAsync(
            GraphWindowSet.Empty,
            [Daily()],
            input,
            true,
            execution,
            cancellation.Token));

        // Assert
        var canceled = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal(0L, execution.RetainedRecords);
    }

    private static GraphRelationalFeatureDecoding.PreparedRecurrence Daily(
        GraphWindowSet? exceptions = null
    ) => new(
        GraphRecurrencePreparation.Prepare(
            new GraphRecurrence.UtcPeriodic(
                new GraphTimeWindow(s_epoch, s_epoch.AddHours(1)),
                TimeSpan.FromDays(1),
                new GraphRecurrenceBounds(null, null, null)),
            GraphTimePolicy.Ticks),
        null,
        exceptions ?? GraphWindowSet.Empty);

    private static GraphDurationProfile Constant(
        GraphTimeWindow window,
        int seconds
    ) => GraphDurationProfile.Create([new GraphDurationSection.Constant(window, TimeSpan.FromSeconds(seconds))]);

    private static GraphExecutionScope Execution() => new(
        new GraphQueryOptions
        {
            MaxRetainedSearchStates = 512,
            MaxExaminedTransitions = 10000,
        },
        TestContext.Current.CancellationToken);
}
