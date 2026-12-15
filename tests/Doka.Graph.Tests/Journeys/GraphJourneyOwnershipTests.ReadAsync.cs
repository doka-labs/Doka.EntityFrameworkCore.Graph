namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public async Task ReadAsync_WideFamilyHandoff_OwnsItsDescriptionAndTicketBeforeTheSourceCanRetire(
        long capacity,
        bool published
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var request = new GraphJourneyRequest(
            Utc(maximum),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Any);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = capacity,
                MaxExaminedTransitions = 1,
            },
            TestContext.Current.CancellationToken);

        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            request,
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        var root = state.Initial(Node("S"));
        var target = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, (BigInteger)maximum + 11)]);
        var edge = WideTargetEdge(target);

        var boundaries = new GraphJourneyRangeObligations(execution);
        var producer = new GraphJourneyDepartureCursor<string, int>(
            execution,
            state,
            root,
            new GraphJourneyPriority(maximum, 1),
            in edge,
            request,
            new GraphRules(GraphKind.Directed),
            StringComparer.Ordinal,
            GraphTraversalDirection.Forward,
            "T",
            boundaries,
            new GraphJourneyDiagnostics(),
            false);

        var agenda = new GraphJourneyAgenda<string, int>(execution, optimize: false);
        agenda.Add(producer);
        agenda.Pop();

        // Act
        var prepared = await producer.ReadAsync(TestContext.Current.CancellationToken);
        var before = execution.RetainedRecords;
        GraphJourneyDepartureProgress? detached = null;
        GraphJourneyWideWork<string, int>? outgoing = null;
        var handoff = await Record.ExceptionAsync(async () =>
        {
            detached = await producer.ReadAsync(TestContext.Current.CancellationToken);
            outgoing = producer.TakeWide();
        });

        var described = execution.RetainedRecords;

        if (handoff is null)
        {
            var actual = outgoing ?? throw new InvalidOperationException("The actual handoff owner is missing.");
            handoff = Record.Exception(() => agenda.Add(actual));
        }

        var queued = execution.RetainedRecords;
        var cleanup = handoff;

        if (handoff is not null
            && outgoing is not null)
        {
            cleanup = await GraphReadCleanup.CaptureAsync(outgoing, cleanup);
        }

        var compensated = execution.RetainedRecords;
        cleanup = await GraphReadCleanup.CaptureAsync(agenda, cleanup);
        cleanup = state.CaptureRelease(root, cleanup);
        cleanup = GraphReadCleanup.Capture(state, cleanup);
        boundaries.Dispose();

        // Assert
        // WHY: Payload1 + source description/ticket2 + constant row1 form baseline4.
        // The detached description makes5; publishing its independent ticket requires6.
        Assert.Equal(GraphJourneyDepartureProgress.Pending, prepared);
        Assert.Equal(
            capacity == 4
                ? null
                : GraphJourneyDepartureProgress.Wide,
            detached);

        Assert.Equal(4, before);
        Assert.Equal(
            capacity == 4
                ? 4
                : 5,
            described);

        Assert.Equal(capacity, queued);
        Assert.Equal(
            published
                ? 6
                : 4,
            compensated);

        Assert.Equal(capacity, execution.PeakRetainedRecords);
        Assert.Equal(0, target.OpenCalls);
        Assert.Null(boundaries.Minimum);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(state.CleanupFailed);
        AssertHandoffOutcome(published, handoff, cleanup, execution);
    }

    private static GraphJourneyEdgeFacts<string, int> WideTargetEdge(
        JourneyLiteralAvailability target
    ) => new(DirectedTargetArc(), GraphJourneyReadSourceFixture<string>.Node("T", target), TimeSpan.FromTicks(1));

    private static void AssertHandoffOutcome(
        bool published,
        Exception? handoff,
        Exception? cleanup,
        GraphExecutionScope execution
    )
    {
        if (published)
        {
            Assert.Null(handoff);
            Assert.Null(cleanup);
        }
        else
        {
            var failure = Assert.IsType<GraphBudgetExceededException>(handoff);
            Assert.Same(failure, cleanup);
            Assert.Equal(GraphBudgetKind.RetainedSearchStates, failure.Budget);
            Assert.True(execution.IsEligibleBudgetStop(failure));
        }
    }

    [Fact]
    public async Task ReadAsync_AProducerTurn_ReadsOneBatchOrExaminesOneCachedDomainIncludingARejectedFrame()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 128,
                MaxExaminedTransitions = 2,
            },
            TestContext.Current.CancellationToken);

        var request = Request();
        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            request,
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        var root = state.Initial(Node("S"));
        var target = new JourneyRejectedTargetSource(2);
        var edge = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                "T",
                11,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            GraphJourneyReadSourceFixture<string>.Node("T", target),
            TimeSpan.FromTicks(1));

        var bounds = new GraphJourneyRangeObligations(execution);
        var producer = new GraphJourneyDepartureCursor<string, int>(
            execution,
            state,
            root,
            new GraphJourneyPriority(0, 1),
            in edge,
            request,
            new GraphRules(GraphKind.Directed),
            StringComparer.Ordinal,
            GraphTraversalDirection.Forward,
            "T",
            bounds,
            new GraphJourneyDiagnostics(),
            false);

        var progress = new GraphJourneyDepartureProgress[5];
        var examined = new long?[5];
        var reads = new int[5];

        // Act
        for (var index = 0; index < progress.Length; index++)
        {
            progress[index] = await producer.ReadAsync(TestContext.Current.CancellationToken);
            examined[index] = execution.ExaminedTransitions;
            reads[index] = target.ReadCalls;
        }

        await producer.DisposeAsync();
        GraphReadCleanup.Throw(state.CaptureRelease(root, null));
        state.Dispose();
        bounds.Dispose();

        // Assert
        Assert.Equal(
            [
                GraphJourneyDepartureProgress.Pending, GraphJourneyDepartureProgress.Pending,
                GraphJourneyDepartureProgress.Pending, GraphJourneyDepartureProgress.Pending,
                GraphJourneyDepartureProgress.Completed,
            ],
            progress);

        Assert.Equal([1, 1, 1, 2, 2], examined);

        Assert.Equal(s_expectedReadCounts, reads);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
