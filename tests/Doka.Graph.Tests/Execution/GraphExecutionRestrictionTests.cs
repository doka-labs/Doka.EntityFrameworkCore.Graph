namespace Doka.Graph.Tests;

/// <summary>Verifies optional query accounts using deterministic clocks and exact shared ownership.</summary>
public sealed class GraphExecutionRestrictionTests
{
    [Fact]
    public void Activate_Restricted_WorkIsCumulativeAcrossActivationsAndExcludesInterveningParentWork()
    {
        // Arrange
        var parent = new GraphExecutionScope(
            new GraphQueryOptions { MaxExaminedTransitions = 10 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var query = parent.Restrict(new GraphQueryOptions { MaxExaminedTransitions = 1 });

        // Act
        using (query.Activate())
        {
            parent.Current.AcquireTransition();
        }

        parent.AcquireTransition();
        Exception? failure;

        using (query.Activate())
        {
            failure = Record.Exception(query.AcquireTransition);
        }

        // Assert
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(failure)
                .Budget);

        Assert.Equal(1, query.ExaminedTransitions);
        Assert.Equal(2, parent.ExaminedTransitions);
        Assert.Same(parent, parent.Current);
    }

    [Fact]
    public void Activate_ABoundedQueryOfAnUnmeasuredParent_RetainsItsOwnAccount()
    {
        // Arrange
        var parent = new GraphExecutionScope(
            new GraphQueryOptions(),
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var query = parent.Restrict(new GraphQueryOptions { MaxRetainedSearchStates = 1 });

        // Act
        using (query.Activate())
        {
            parent.Current.Retain(1);
        }

        var exhausted = Record.Exception(() => query.Retain(1));
        query.Release(1);
        query.Retain(1);
        query.Release(1);

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(exhausted)
                .Budget);

        Assert.Equal(0, query.RetainedRecords);
        Assert.Null(parent.RetainedRecords);
        Assert.Same(parent, parent.Current);
    }

    [Fact]
    public void Release_LateQuery_ReleaseDoesNotReleaseInterveningParentOwnedRecords()
    {
        // Arrange
        var parent = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var query = parent.Restrict(new GraphQueryOptions { MaxRetainedSearchStates = 3 });

        using (query.Activate())
        {
            parent.Current.Retain(3);
        }

        parent.Retain(4);

        // Act
        query.Release(3);

        // Assert
        Assert.Equal(0, query.RetainedRecords);
        Assert.Equal(4, parent.RetainedRecords);
        Assert.Equal(7, parent.PeakRetainedRecords);
    }

    [Fact]
    public void Dispose_Canceled_AccountsReleaseGroupedOwnershipAfterLeavingActivation()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var parent = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            cancellation.Token);

        var query = parent.Restrict(new GraphQueryOptions { MaxRetainedSearchStates = 3 });
        var activation = query.Activate();
        query.Retain(1, GraphRetainedRole.ProjectionRow);
        query.Retain(2, GraphRetainedRole.LabelPayload);
        cancellation.Cancel();

        // Act
        activation.Dispose();
        query.ReleaseMany(
        [
            new GraphRetainedRelease(1, GraphRetainedRole.ProjectionRow),
            new GraphRetainedRelease(2, GraphRetainedRole.LabelPayload),
        ]);

        // Assert
        Assert.Equal(0, query.RetainedRecords);
        Assert.Equal(0, parent.RetainedRecords);
        Assert.Same(parent, parent.Current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Retain_ParentCeilings_RemainAuthoritativeWithoutConsumingFailedChildCredits(
        bool retained
    )
    {
        // Arrange
        var parent = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 1,
                MaxRetainedSearchStates = 1,
            },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        parent.AcquireTransition();
        parent.Retain(1);
        var query = parent.Restrict(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 5,
                MaxRetainedSearchStates = 5,
            });

        // Act
        var failure = Record.Exception(() =>
        {
            if (retained)
            {
                query.Retain(1);
            }
            else
            {
                query.AcquireTransition();
            }
        });

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(
            retained
                ? GraphBudgetKind.RetainedSearchStates
                : GraphBudgetKind.ExaminedTransitions,
            budget.Budget);

        Assert.Equal(0, query.ExaminedTransitions);
        Assert.Equal(0, query.RetainedRecords);
        Assert.Equal(1, parent.ExaminedTransitions);
        Assert.Equal(1, parent.RetainedRecords);
    }

    [Fact]
    public void Advance_QueryElapsedTimeBeginsAt_CaptureAndIncludesInterveningParentWork()
    {
        // Arrange
        var clock = new ManualClock();
        var parent = new GraphExecutionScope(
            new GraphQueryOptions(),
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        clock.Advance(100);
        var query = parent.Restrict(new GraphQueryOptions { MaxElapsedTime = TimeSpan.FromTicks(10) });

        using (query.Activate())
        {
            query.Checkpoint(TestContext.Current.CancellationToken);
        }

        // Act
        clock.Advance(10);
        var parentFailure = Record.Exception(parent.Checkpoint);
        var queryFailure = Record.Exception(query.Checkpoint);

        // Assert
        Assert.Null(parentFailure);
        Assert.Equal(
            GraphBudgetKind.ElapsedTime,
            Assert.IsType<GraphBudgetExceededException>(queryFailure)
                .Budget);

        Assert.Same(parent, parent.Current);
    }

    [Fact]
    public void Retain_ChildAccountingRecordsObservationsOnlyOnceAnd_DoesNotRebindTheCollector()
    {
        // Arrange
        var observations = new GraphExecutionObservations();
        var parent = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            observations: observations,
            timeProvider: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var query = parent.Restrict(new GraphQueryOptions { MaxRetainedSearchStates = 5 });

        // Act
        query.Retain(3, GraphRetainedRole.ProjectionRow);
        query.Release(3, GraphRetainedRole.ProjectionRow);
        var snapshot = observations.Capture();

        // Assert
        Assert.Equal(3, snapshot.Acquired);
        Assert.Equal(3, snapshot.Released);
        Assert.Equal(0, snapshot.ObservedRetained);
        Assert.Equal(GraphObservationInvalidity.None, snapshot.Invalidity);
        Assert.Same(observations, query.Observations);
    }

    [Fact]
    public void SharesExecution_RootAncestry_RejectsAnIndependentlyConstructedExecution()
    {
        // Arrange
        var parent = new GraphExecutionScope(
            new GraphQueryOptions(),
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var query = parent.Restrict(new GraphQueryOptions());
        var foreign = new GraphExecutionScope(
            new GraphQueryOptions(),
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        // Act
        var own = query.SharesExecution(parent);
        var other = query.SharesExecution(foreign);

        // Assert
        Assert.True(own);
        Assert.False(other);
        Assert.Same(parent, query.Current);
    }

    [Fact]
    public void Dispose_Activation_RequiresNestedOwnershipAndDisposalIsIdempotent()
    {
        // Arrange
        var parent = new GraphExecutionScope(
            new GraphQueryOptions(),
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var first = parent.Restrict(new GraphQueryOptions());
        var nested = first.Restrict(new GraphQueryOptions());
        var outer = first.Activate();
        var inner = nested.Activate();

        // Act
        var outOfOrder = Record.Exception(outer.Dispose);
        inner.Dispose();
        outer.Dispose();
        outer.Dispose();

        // Assert
        Assert.IsType<InvalidOperationException>(outOfOrder);
        Assert.Same(parent, parent.Current);
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _timestamp;

        internal void Advance(
            long ticks
        ) => _timestamp = checked(_timestamp + ticks);
    }
}
