namespace Doka.Graph.Tests;

public sealed class GraphJourneyOwnershipTests
{
    // WHY: These literal inputs are only read or copied; sharing avoids per-case array allocations.
    private static readonly int[] s_expectedReadCounts = [0, 1, 1, 1, 1];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ExecuteAsync_Actual_WorkAcquisitionPrecedesDeferredDurationSelection(
        long work
    )
    {
        // Arrange
        var durations = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(default, new GraphDurationFunction(1, 0, 1), 0),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1), durations)]);

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                Request(),
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = work,
                    MaxRetainedSearchStates = 128,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(work, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, durations.OpenCalls);

        if (work == 0)
        {
            var budget = Assert.IsType<GraphBudgetExceededException>(error);
            Assert.True(source.LastExecution.IsOwnedBudgetFailure(budget));
        }
        else
        {
            Assert.Equal(
                GraphDurationFailureReason.ConflictingSources,
                Assert.IsType<GraphDurationException>(error)
                    .DurationReason);
        }
    }

    [Fact]
    public async Task ExecuteAsync_ARejectedActualArc_CostsOneAndItsFinalEofCostsZero()
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("X", isAdmitted: false), Node("T"),
            ],
            [new JourneyTestEdge<string>(11, "S", "X", TimeSpan.Zero)]);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "T",
                Request(),
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1,
                    MaxRetainedSearchStates = 128,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.Exists);
        Assert.Equal(1, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ExploreAsync_ASecondDeparture_NeedsAnotherAttemptAndExactEofDoesNotInventAThird(
        long work,
        bool complete
    )
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "V",
                    TimeSpan.FromTicks(1),
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 2)])),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival);

        var diagnostics = new GraphJourneyDiagnostics();

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(
            source,
            reductions: GraphJourneyReduction.None,
            diagnostics: diagnostics).ExploreAsync(
            "S",
            "T",
            request,
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = work,
                MaxRetainedSearchStates = 256,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(complete, result.IsComplete);
        Assert.Equal(work, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(work, diagnostics.Generated);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
        Assert.Null(result.Incumbent);

        if (complete)
        {
            Assert.Equal(GraphJourneyOutcome.NoRoute, result.Result?.Outcome);
        }
        else
        {
            Assert.Null(result.Result);
            Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        }
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ExploreAsync_TwoPendingTargetIntervals_CannotCloneTheFirstAnalyticalCredit(
        long work,
        bool complete
    )
    {
        // Arrange
        var availability =
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(1, 2), new GraphJourneyTemporalRange(3, 4)]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"),
                GraphJourneyReadSourceFixture<string>.Node("V", availability), Node("T"),
            ],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "V",
                    TimeSpan.Zero,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 4)])),
            ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival);

        var diagnostics = new GraphJourneyDiagnostics();

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(
            source,
            reductions: GraphJourneyReduction.None,
            diagnostics: diagnostics).ExploreAsync(
            "S",
            "T",
            request,
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = work,
                MaxRetainedSearchStates = 256,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(complete, result.IsComplete);
        Assert.Equal(work, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(work, diagnostics.Generated);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Fact]
    public async Task ExecuteAsync_TheSamePhysicalEdgeFromAnotherTimeState_DoesNotReuseAnOldExaminationCredit()
    {
        // Arrange
        var availability = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(2, 3)]);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "V",
                    TimeSpan.Zero,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1)])),
                new JourneyTestEdge<string>(
                    12,
                    "S",
                    "V",
                    TimeSpan.FromTicks(1),
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1)])),
                new JourneyTestEdge<string>(13, "V", "T", TimeSpan.Zero, Availability: availability),
            ],
            new GraphRules(GraphKind.Directed, isMultigraph: true));

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival);

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(
            source,
            reductions: GraphJourneyReduction.None).ExecuteAsync(
            "S",
            "T",
            request,
            options: new GraphQueryOptions
            {
                MaxExaminedTransitions = 4,
                MaxRetainedSearchStates = 256,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.Exists);
        Assert.Equal(2, availability.OpenCalls);
        Assert.Equal(4, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public async Task Add_RealAgendaDescriptionAndTicket_HaveIndependentlyReservedOwnership(
        long cap,
        bool queued
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = cap },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            Request(),
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        var root = state.Initial(Node("S"));
        var work = new OwnedWork(execution, state, root);
        state.CaptureRelease(root, null);
        var agenda = new GraphJourneyAgenda<string, int>(execution);

        // Act
        var error = Record.Exception(() => agenda.Add(work));
        var retained = execution.RetainedRecords;

        if (!queued)
        {
            await work.DisposeAsync();
        }

        await agenda.DisposeAsync();
        state.Dispose();

        // Assert
        Assert.Equal(queued, error is null);
        Assert.Equal(cap, retained);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void TryAdd_RealLabelAndFullKeyPublication_RespectTheIndependentTightCap(
        long cap
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = cap },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            Request(),
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        var root = state.Initial(Node("S"));
        var edge = Facts("V", 11);
        var later = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                "V",
                12,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node("V"),
            TimeSpan.FromTicks(1));

        var first = state.TryAdd(
            root,
            in edge,
            0,
            0,
            0,
            0,
            1,
            default);

        var next = -1;

        // Act
        // WHY: Record.Exception completes this callback before state is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => next = state.TryAdd(
            root,
            in later,
            0,
            1,
            0,
            0,
            1,
            default));

        var retained = execution.RetainedRecords;
        var firstCurrent = state.IsCurrent(first);
        var original = state.Borrow(first)
            .Edge;

        state.CaptureRelease(root, null);
        state.CaptureRelease(first, null);

        if (next >= 0)
        {
            state.CaptureRelease(next, null);
        }

        state.Dispose();

        // Assert
        Assert.Equal(cap < 5, error is GraphBudgetExceededException);
        Assert.Equal(
            cap < 5
                ? 3
                : 5,
            retained);

        Assert.True(firstCurrent);
        Assert.Equal(11, original);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ExploreAsync_NativeReadAndCleanupFailures_KeepBothExactObjectsAndReleaseAllOwners()
    {
        // Arrange
        var read = new IOException("controlled journey read");
        var cleanup = new InvalidOperationException("controlled journey cleanup");
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)])
        {
            JourneyReadFailure = read,
            JourneyDisposeFailure = cleanup,
        };

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExploreAsync(
                "S",
                "T",
                Request(),
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var errors = Assert
            .IsType<AggregateException>(error)
            .Flatten()
            .InnerExceptions;

        Assert.Contains(read, errors);
        Assert.Contains(cleanup, errors);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    [Theory]
    [InlineData(GraphBudgetKind.ExaminedTransitions)]
    [InlineData(GraphBudgetKind.RetainedSearchStates)]
    [InlineData(GraphBudgetKind.ElapsedTime)]
    public async Task ExploreAsync_ARealEarlierExecutionBudgetFailure_RemainsTheSameSourceError(
        GraphBudgetKind kind
    )
    {
        // Arrange
        var clock = new ManualClock();
        var earlier = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 0,
                MaxRetainedSearchStates = 0,
                MaxElapsedTime = TimeSpan.FromTicks(1),
            },
            timeProvider: clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var marker = Assert.IsType<GraphBudgetExceededException>(
            Record.Exception(() =>
            {
                if (kind is GraphBudgetKind.ExaminedTransitions)
                {
                    earlier.AcquireTransition();
                }
                else if (kind is GraphBudgetKind.RetainedSearchStates)
                {
                    earlier.Retain(1);
                }
                else
                {
                    clock.Ticks = 1;
                    earlier.Checkpoint(TestContext.Current.CancellationToken);
                }
            }));

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]) { JourneyReadFailure = marker };

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExploreAsync(
                "S",
                "T",
                Request(),
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(marker, error);
        Assert.False(source.LastExecution!.IsOwnedBudgetFailure(marker));
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Fact]
    public async Task ExploreAsync_AnOwnedElapsed_StopAfterIncumbentPreparationTransfersOnlyThatCompleteWitness()
    {
        // Arrange
        var diagnostics = new GraphJourneyDiagnostics();
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]);

        long previous = 0;
        var expired = false;
        var clock = new ManualClock
        {
            Observe = () =>
            {
                if (expired)
                {
                    return 10;
                }

                if (diagnostics.Admitted == 0
                    || source.LastExecution?.RetainedRecords is not { } retained)
                {
                    return 0;
                }

                // WHY: After admission, publication and output reservation only increase owned records.
                // The first retirement follows the fully prepared incumbent; no counter is manufactured.
                var retired = retained < previous;
                previous = retained;
                expired |= retired;

                return expired
                    ? 10
                    : 0;
            },
        };

        // Act
        var result = await new GraphJourneyTraversal<string, string, int>(
            source,
            timeProvider: clock,
            reductions: GraphJourneyReduction.None,
            diagnostics: diagnostics).ExploreAsync(
            "S",
            "T",
            Request(),
            options: new GraphQueryOptions
            {
                MaxElapsedTime = TimeSpan.FromTicks(10),
                MaxRetainedSearchStates = 128,
            },
            direction: GraphTraversalDirection.Forward,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.IsComplete);
        Assert.Equal(GraphStopReason.ElapsedTimeLimit, result.StopReason);
        Assert.Null(result.Result);
        Assert.NotNull(result.Incumbent);
        var journeyStep = Assert.Single(result.Incumbent);
        Assert.Equal(11, journeyStep.Edge.Key);
        Assert.Equal(0, result.Incumbent.Duration.Ticks);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    [Fact]
    public async Task ExploreAsync_CancellationInsideRawProjection_StillReleasesEveryActualOwner()
    {
        // Arrange
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]) { BeforeJourneyRead = cancellation.Cancel };

        // Act
        var error = await Record.ExceptionAsync(async () => await Traversal(source)
            .ExploreAsync(
                "S",
                "T",
                Request(),
                options: Measured(),
                direction: GraphTraversalDirection.Forward,
                cancellationToken: cancellation.Token));

        // Assert
        Assert.Equal(
            cancellation.Token,
            Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                .CancellationToken);

        Assert.Equal(0, source.LastExecution!.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task
        ExploreAsync_AnInternallyClosedRealCutSource_CannotTurnItsOwnedCleanupFailureIntoAnExploratoryStop(
            bool asynchronous
        )
    {
        // Arrange
        var clock = new ManualClock();
        var cuts = new CleanupBudgetCuts(clock, asynchronous);
        var rule = GraphDurationContributionTests.Rule(0, 1, 2, 1);
        var duration = new GraphRecurringDurationSource(
            GraphDurationContributionTests.Template(
                new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(1)), TimeSpan.FromTicks(1))),
            rule,
            cuts);

        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [
                new JourneyTestEdge<string>(
                    11,
                    "S",
                    "T",
                    DurationSource: duration,
                    Availability: new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1)])),
            ]);

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await new GraphJourneyTraversal<string, string, int>(source, timeProvider: clock).ExploreAsync(
                "S",
                "T",
                Request(),
                options: new GraphQueryOptions
                {
                    MaxElapsedTime = TimeSpan.FromTicks(10),
                    MaxRetainedSearchStates = 256,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        var marker = Assert.IsType<GraphBudgetExceededException>(cuts.Failure);
        Assert.Same(marker, error);
        Assert.True(source.LastExecution!.IsOwnedBudgetFailure(marker));
        Assert.True(marker.HasCleanupOrigin);
        Assert.False(source.LastExecution.IsEligibleBudgetStop(marker));
        Assert.Equal(1, cuts.DisposeCalls);
        Assert.Equal(0, cuts.LiveCursors);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Fact]
    public async Task Prune_Dominance_RetiresMapAndIndexOwnersWithoutErasingALiveChildOrBanningAnImprovedPrefix()
    {
        // Arrange
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival,
            maximumTotalWait: TimeSpan.FromTicks(5));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            request,
            GraphJourneyReduction.R1,
            false,
            new GraphJourneyDiagnostics());

        var agenda = new GraphJourneyAgenda<string, int>(execution);
        var root = state.Initial(Node("S"));
        var first = Add(state, root, "X", 11, 0, 1);
        var middle = Add(state, first, "Z", 12, 1, 1);
        var old = Add(state, middle, "V", 13, 4, 10);
        var child = Add(state, old, "T", 14, 10, 11);
        var other = Add(state, root, "Y", 15, 0, 5);
        var otherMiddle = Add(state, other, "U", 16, 5, 5);
        var winner = Add(state, otherMiddle, "V", 17, 5, 10);
        var work = new OwnedWork(execution, state, winner, new GraphJourneyPriority(10, 3));
        agenda.Add(work);
        state.CaptureRelease(root, null);
        state.CaptureRelease(first, null);
        state.CaptureRelease(middle, null);
        state.CaptureRelease(old, null);
        state.CaptureRelease(other, null);
        state.CaptureRelease(otherMiddle, null);
        state.CaptureRelease(winner, null);
        var before = execution.RetainedRecords;
        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode("X"), new JourneyOracleNode("Z"),
                new JourneyOracleNode("V"), new JourneyOracleNode("T"),
                new JourneyOracleNode("Y"), new JourneyOracleNode("U"),
            ],
            [
                Original(11, "S", "X", 0, 1), Original(12, "X", "Z", 1, 1),
                Original(13, "Z", "V", 4, 10), Original(14, "V", "T", 10, 11),
                Original(15, "S", "Y", 0, 5), Original(16, "Y", "U", 5, 5),
                Original(17, "U", "V", 5, 10), Original(22, "X", "V", 4, 10),
            ]);

        // Act
        state.Prune(winner);
        var after = execution.RetainedRecords;
        var childParent = state.Parent(child);
        var oldOriginal = state.Borrow(childParent)
            .Edge;

        var improved = Add(state, first, "V", 22, 4, 10);
        var improvedWork = new OwnedWork(execution, state, improved, new GraphJourneyPriority(10, 2));
        agenda.Add(improvedWork);
        state.Prune(improved);
        var oldCurrent = state.IsCurrent(old);
        var improvedCurrent = state.IsCurrent(improved);
        var winnerCurrent = state.IsCurrent(winner);
        var path = GraphJourneyReconstruction.Create(
            new GraphReference<string>("fixture"),
            state,
            child,
            Utc(0),
            execution);

        state.CaptureRelease(improved, null);
        state.CaptureRelease(child, null);
        await agenda.DisposeAsync();
        state.Dispose();
        execution.Release(path.Count);

        // Assert
        Assert.Equal(before - 2, after);
        Assert.Equal(old, childParent);
        Assert.Equal(13, oldOriginal);
        Assert.False(oldCurrent);
        Assert.True(improvedCurrent);
        Assert.True(winnerCurrent);
        Assert.Equal(4, path.Count);
        Assert.Equal(13, path[2].Edge.Key);
        GraphJourneyWitnessOracle.AssertValid(graph, "S", "T", request, path);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task Pop_FairContinuationRotation_TransfersTheExistingTicketWithoutAnotherReservation()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 5 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            Request(),
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        var root = state.Initial(Node("S"));
        var agenda = new GraphJourneyAgenda<string, int>(execution, optimize: false);
        var first = new OwnedWork(execution, state, root, new GraphJourneyPriority(0, 1));
        var later = new OwnedWork(execution, state, root, new GraphJourneyPriority(TimeSpan.TicksPerDay, 2));
        agenda.Add(first);
        agenda.Add(later);

        // Act
        var initial = agenda.Pop();
        agenda.Requeue();
        var rotatingCount = execution.RetainedRecords;
        var second = agenda.Pop();
        await agenda.CompleteAsync();
        var third = agenda.Pop();
        await agenda.CompleteAsync();
        await agenda.DisposeAsync();
        GraphReadCleanup.Throw(state.CaptureRelease(root, null));
        state.Dispose();

        // Assert
        Assert.Same(first, initial);
        Assert.Same(later, second);
        Assert.Same(first, third);
        Assert.Equal(5, rotatingCount);
        Assert.Equal(5, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ExecuteAsync_ZeroEdgeMembership_WaitsForTheSecondBatchThatActuallyProvesItsInstant()
    {
        // Arrange
        var rows = new GraphJourneyTemporalRange[129];

        for (var index = 0; index < rows.Length; index++)
        {
            rows[index] = new GraphJourneyTemporalRange(0, 1);
        }

        var literal = new JourneyLiteralAvailability(rows);
        var observed = new AvailabilityReads(literal);
        var source = new GraphJourneyReadSourceFixture<string>(
            [GraphJourneyReadSourceFixture<string>.Node("S", observed)],
            []);

        // Act
        var result = await Traversal(source)
            .ExecuteAsync(
                "S",
                "S",
                Request(),
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 0,
                    MaxRetainedSearchStates = 130,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.NotNull(result.Journey);
        Assert.Empty(result.Journey);
        Assert.Equal(TimeSpan.Zero, result.Journey.Duration);
        Assert.Equal(2, observed.ReadCalls);
        Assert.Equal(0, literal.LiveCursors);
        Assert.Equal(0, source.LastExecution!.ExaminedTransitions);
        Assert.Equal(130, source.LastExecution.PeakRetainedRecords);
        Assert.Equal(0, source.LastExecution.RetainedRecords);
    }

    [Fact]
    public void Create_PartialTimedOutputInterruption_RestoresLiveHistoryBeforeCleanup()
    {
        // Arrange
        GraphExecutionScope? observedExecution = null;
        long? observedBaseline = null;
        long? retainedAtInterruption = null;
        var armed = false;
        var expired = false;
        var sawPreReservationBaseline = false;
        var fillCheckpoints = 0;
        var clock = new ManualClock
        {
            Observe = () =>
            {
                if (expired)
                {
                    return 10;
                }

                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                if (!armed

                    // WHY: This deterministic probe intentionally observes live state changes during execution.
                    // ReSharper disable once AccessToModifiedClosure
                    || observedBaseline is not { } baseline

                    // WHY: This deterministic probe intentionally observes live state changes during execution.
                    // ReSharper disable once AccessToModifiedClosure
                    || observedExecution?.RetainedRecords is not { } retained)
                {
                    return 0;
                }

                sawPreReservationBaseline |= retained == baseline;

                if (retained == baseline + 3
                    && ++fillCheckpoints == 2)
                {
                    // WHY: Length counting and Retain's checkpoint still see baseline. The first
                    // reserved fill checkpoint returned0, so one actual step filled before this stop.
                    expired = true;
                    retainedAtInterruption = retained;

                    return 10;
                }

                return 0;
            },
        };

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 11,
                MaxElapsedTime = TimeSpan.FromTicks(10),
            },
            clock,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        observedExecution = execution;
        using var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            Request(),
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        GraphJourney<string, string, int>? unpublished = null;

        // Act
        var history = RetainedReconstructionHistory(state);
        var baseline = execution.RetainedRecords;
        observedBaseline = baseline;
        armed = true;
        var error = Record.Exception(() => unpublished = GraphJourneyReconstruction.Create(
            new GraphReference<string>("fixture"),

            // WHY: Record.Exception completes this callback before state is disposed.
            // ReSharper disable once AccessToDisposedClosure
            state,
            history.Child,
            Utc(0),
            execution));

        var restored = execution.RetainedRecords;
        var oldOriginal = state.Borrow(state.Parent(history.Child))
            .Edge;

        var peak = execution.PeakRetainedRecords;
        var cleanup = state.CaptureRelease(history.Replacement, null);
        cleanup = state.CaptureRelease(history.Child, cleanup);
        cleanup = state.CaptureRelease(history.Initial, cleanup);
        cleanup = GraphReadCleanup.Capture(state, cleanup);

        if (unpublished is { } unexpected)
        {
            unexpected.Discard();
            cleanup = GraphReadCleanup.Release(execution, unexpected.Count, cleanup);
        }

        var final = execution.RetainedRecords;

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(GraphBudgetKind.ElapsedTime, budget.Budget);
        Assert.True(execution.IsOwnedBudgetFailure(budget));
        Assert.False(budget.HasCleanupOrigin);
        Assert.True(sawPreReservationBaseline);
        Assert.True(expired);
        Assert.Equal(2, fillCheckpoints);
        Assert.Equal(8, baseline);
        Assert.Equal(11, retainedAtInterruption);
        Assert.Equal(11, peak);
        Assert.Null(unpublished);
        Assert.Equal(baseline, restored);
        Assert.Equal(11, oldOriginal);
        Assert.Null(cleanup);
        Assert.False(state.CleanupFailed);
        Assert.Equal(0, final);
    }

    [Fact]
    public void Create_TimedOutputReservationDenial_PreservesHistoryBelowRequiredOverlap()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 10 },
            TestContext.Current.CancellationToken);

        using var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            Request(),
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        GraphJourney<string, string, int>? unpublished = null;

        // Act
        var history = RetainedReconstructionHistory(state);
        var baseline = execution.RetainedRecords;
        var error = Record.Exception(() => unpublished = GraphJourneyReconstruction.Create(
            new GraphReference<string>("fixture"),

            // WHY: Record.Exception completes this callback before state is disposed.
            // ReSharper disable once AccessToDisposedClosure
            state,
            history.Child,
            Utc(0),
            execution));

        var unchanged = execution.RetainedRecords;
        var peak = execution.PeakRetainedRecords;
        var oldOriginal = state.Borrow(state.Parent(history.Child))
            .Edge;

        var cleanup = state.CaptureRelease(history.Replacement, null);
        cleanup = state.CaptureRelease(history.Child, cleanup);
        cleanup = state.CaptureRelease(history.Initial, cleanup);
        cleanup = GraphReadCleanup.Capture(state, cleanup);

        if (unpublished is { } unexpected)
        {
            unexpected.Discard();
            cleanup = GraphReadCleanup.Release(execution, unexpected.Count, cleanup);
        }

        var final = execution.RetainedRecords;

        // Assert
        var budget = Assert.IsType<GraphBudgetExceededException>(error);
        Assert.Equal(GraphBudgetKind.RetainedSearchStates, budget.Budget);
        Assert.True(execution.IsOwnedBudgetFailure(budget));
        Assert.False(budget.HasCleanupOrigin);
        Assert.Equal(8, baseline);
        Assert.Equal(baseline, unchanged);
        Assert.Equal(8, peak);
        Assert.Null(unpublished);
        Assert.Equal(11, oldOriginal);
        Assert.Null(cleanup);
        Assert.False(state.CleanupFailed);
        Assert.Equal(0, final);
    }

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pop_OrdinaryAgenda_WorkWinsAnEqualFullPairOrAnUnoptimizedBoundaryQueue(
        bool optimize
    )
    {
        // Arrange
        var k = (BigInteger)DateTime.MaxValue.Ticks + 1;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 5 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            Request(),
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        var root = state.Initial(Node("S"));
        var bounds = new GraphJourneyRangeObligations(execution);
        var family = new GraphJourneyBoundaryFamily(
            new GraphJourneyTickInterval(0, 0),
            new GraphDurationContribution(
                default,
                new GraphDurationFunction((Int128)DateTime.MaxValue.Ticks + 1, 0, 1),
                0),
            null,
            false);

        var widePair = new GraphJourneyPriority(
            optimize
                ? k
                : 0,
            1);

        var ordinaryPair = new GraphJourneyPriority(k, 1);
        var source = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, k + 1)]);
        var wide = new GraphJourneyWideWork<string, int>(
            execution,
            state,
            root,
            widePair,
            in family,
            Request(),
            source,
            bounds,
            new GraphJourneyDiagnostics(),
            false);

        var ordinary = new OwnedWork(execution, state, root, ordinaryPair);
        var agenda = new GraphJourneyAgenda<string, int>(execution, optimize);
        agenda.Add(wide);
        agenda.Add(ordinary);

        // Act
        var minimum = agenda.Minimum;
        var first = agenda.Pop();
        await agenda.CompleteAsync();
        var second = agenda.Pop();
        await agenda.CompleteAsync();
        await agenda.DisposeAsync();
        GraphReadCleanup.Throw(state.CaptureRelease(root, null));
        state.Dispose();
        bounds.Dispose();

        // Assert
        Assert.Same(ordinary, first);
        Assert.Same(wide, second);
        Assert.Equal(
            optimize
                ? ordinaryPair
                : null,
            minimum);

        Assert.Equal(5, execution.PeakRetainedRecords);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, source.OpenCalls);
    }

    [Fact]
    public async Task Admit_DetachedWide_WorkKeepsItsOriginalFunctionPhaseAndLiveParentAcrossLaterPieceValues()
    {
        // Arrange
        var k = (BigInteger)DateTime.MaxValue.Ticks + 1;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 1,
                MaxRetainedSearchStates = 128,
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
        var bounds = new GraphJourneyRangeObligations(execution);
        var source = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, k + 1)]);
        var family = new GraphJourneyBoundaryFamily(
            new GraphJourneyTickInterval(0, 0),
            new GraphDurationContribution(default, new GraphDurationFunction(1, 1, 1), 1 - k),
            null,
            false);

        var arc = new GraphArc<string, int>(
            "T",
            11,
            EdgeKind.Directed,
            false,
            true,
            true,
            false);

        var agenda = new GraphJourneyAgenda<string, int>(execution);
        string? actualParent = null;

        // Act
        var admitted = GraphArcRules.Admit(
            new GraphRules(GraphKind.Directed),
            StringComparer.Ordinal,
            "S",
            GraphTraversalDirection.Forward,
            in arc,
            execution);

        var work = new GraphJourneyWideWork<string, int>(
            execution,
            state,
            root,
            new GraphJourneyPriority(k, 1),
            in family,
            request,
            source,
            bounds,
            new GraphJourneyDiagnostics(),
            true);

        agenda.Add(work);
        GraphReadCleanup.Throw(state.CaptureRelease(root, null));
        family = new GraphJourneyBoundaryFamily(
            new GraphJourneyTickInterval(1, 1),
            new GraphDurationContribution(default, new GraphDurationFunction(0, 0, 1), 999),
            null,
            false);

        while (agenda.Pop() is { } active)
        {
            var more = await work.ReadAsync(TestContext.Current.CancellationToken);
            actualParent = state.Borrow(active.Parent)
                .Node.Inspection.CanonicalKey;

            if (more)
            {
                agenda.Requeue();
            }
            else
            {
                await agenda.CompleteAsync();
            }
        }

        var minimum = bounds.Minimum;
        await agenda.DisposeAsync();
        bounds.Dispose();
        state.Dispose();

        // Assert
        Assert.True(admitted);
        Assert.Equal("S", actualParent);
        Assert.Equal(999, family.Duration.OriginShift);
        Assert.Equal(new GraphJourneyPriority(k, 1), minimum);
        Assert.Equal(1, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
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

        Assert.Equal(
            [1, 1, 1, 2, 2],
            examined);

        Assert.Equal(s_expectedReadCounts, reads);
        Assert.Equal(0, target.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    private static (int Initial, int Child, int Replacement) RetainedReconstructionHistory(
        GraphJourneyStateStore<string, int> state
    )
    {
        var initial = state.Initial(Node("A"));
        var x = Add(state, initial, "X", 10, 0, 0);
        var old = Add(state, x, "B", 11, 0, 1);
        var child = Add(state, old, "D", 12, 1, 2);
        var cleanup = state.CaptureRelease(x, null);
        cleanup = state.CaptureRelease(old, cleanup);
        GraphReadCleanup.Throw(cleanup);
        var replacement = Add(state, initial, "B", 13, 0, 1);

        return (initial, child, replacement);
    }

    private static int Add(
        GraphJourneyStateStore<string, int> state,
        int parent,
        string node,
        int original,
        long departure,
        long arrival
    )
    {
        var edge = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                node,
                original,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node(node),
            TimeSpan.FromTicks(arrival - departure));

        long waiting;
        long first;
        long hops;

        {
            ref readonly var prefix = ref state.Borrow(parent);
            waiting = prefix.IsInitial
                ? 0
                : prefix.TotalWait + departure - prefix.Arrival;

            first = prefix.IsInitial
                ? departure
                : prefix.FirstDeparture;

            hops = prefix.Hops + 1;
        }

        return state.TryAdd(
            parent,
            in edge,
            departure,
            arrival,
            first,
            waiting,
            hops,
            default);
    }

    private static JourneyOracleEdge Original(
        int key,
        string from,
        string to,
        long departure,
        long arrival
    ) => new(
        key,
        from,
        to,
        [new JourneyOracleWindow(departure, departure + 1)],
        [new JourneyOracleSection(new JourneyOracleWindow(departure, departure + 1), arrival - departure, 0, 1)]);

    private static GraphJourneyEdgeFacts<string, int> Facts(
        string neighbor,
        int key
    ) => new(
        new GraphArc<string, int>(
            neighbor,
            key,
            EdgeKind.Directed,
            false,
            true,
            true,
            false),
        Node(neighbor),
        TimeSpan.Zero);

    private static GraphJourneyNodeFacts<string> Node(
        string key
    ) => GraphJourneyReadSourceFixture<string>.Node(key);

    private static GraphJourneyTraversal<string, string, int> Traversal(
        GraphJourneyReadSourceFixture<string> source
    ) => new(source, reductions: GraphJourneyReduction.None);

    private static GraphJourneyRequest Request() => new(
        Utc(0),
        GraphJourneyStartMode.Exact,
        GraphJourneyWaitMode.Allowed,
        GraphJourneyObjective.EarliestArrival);

    private static GraphQueryOptions Measured() => new() { MaxRetainedSearchStates = 1000 };

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private sealed class OwnedWork
        : GraphJourneyWork<string, int>
    {
        public OwnedWork(
            GraphExecutionScope execution,
            GraphJourneyStateStore<string, int> state,
            int parent,
            GraphJourneyPriority? priority = null
        )
            : base(execution, state, parent, priority ?? new GraphJourneyPriority(0, 1)) { }
    }

    private sealed class ManualClock : TimeProvider
    {
        internal long Ticks { get; set; }

        internal Func<long>? Observe { get; init; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Observe?.Invoke() ?? Ticks;
    }

    private sealed class AvailabilityReads : IGraphJourneyAvailabilitySource
    {
        private readonly IGraphJourneyAvailabilitySource _inner;

        public AvailabilityReads(
            IGraphJourneyAvailabilitySource inner
        )
        {
            _inner = inner;
        }

        internal int ReadCalls { get; private set; }

        public bool IsUnbounded => _inner.IsUnbounded;

        public async ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        ) => new Cursor(this, await _inner.OpenAsync(demand, execution, cancellationToken));

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly IGraphJourneyAvailabilityCursor _inner;
            private readonly AvailabilityReads _owner;

            public Cursor(
                AvailabilityReads owner,
                IGraphJourneyAvailabilityCursor inner
            )
            {
                _owner = owner;
                _inner = inner;
            }

            public GraphJourneyTemporalCoverage Coverage => _inner.Coverage;

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _owner.ReadCalls++;

                return _inner.ReadAsync(maximumWindows, cancellationToken);
            }

            public ValueTask DisposeAsync() => _inner.DisposeAsync();
        }
    }

    private sealed class CleanupBudgetCuts : IGraphJourneyAvailabilitySource
    {
        private readonly bool _asynchronous;
        private readonly ManualClock _clock;

        public CleanupBudgetCuts(
            ManualClock clock,
            bool asynchronous
        )
        {
            _asynchronous = asynchronous;
            _clock = clock;
        }

        internal GraphBudgetExceededException? Failure { get; private set; }

        internal int DisposeCalls { get; private set; }

        internal int LiveCursors { get; private set; }

        public bool IsUnbounded => false;

        public ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            execution.Checkpoint(cancellationToken);
            LiveCursors++;

            return ValueTask.FromResult<IGraphJourneyAvailabilityCursor>(new Cursor(this, demand, execution));
        }

        private sealed class Cursor
            : IGraphJourneyAvailabilityCursor
        {
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;
            private readonly CleanupBudgetCuts _owner;

            private bool _disposed;

            public Cursor(
                CleanupBudgetCuts owner,
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _owner = owner;
                _demand = demand;
                _execution = execution;
            }

            public GraphJourneyTemporalCoverage Coverage => new(_demand, _demand.EndExclusive, true);

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(null);
            }

            public ValueTask DisposeAsync()
            {
                if (_disposed)
                {
                    return ValueTask.CompletedTask;
                }

                _disposed = true;
                _owner.DisposeCalls++;
                _owner.LiveCursors--;

                return _owner._asynchronous
                    ? AfterYieldAsync()
                    : ThrowActualStop();
            }

            private async ValueTask AfterYieldAsync()
            {
                await Task.Yield();
                await ThrowActualStop();
            }

            private ValueTask ThrowActualStop()
            {
                _owner._clock.Ticks = 10;

                try
                {
                    _execution.Checkpoint();
                }
                catch (GraphBudgetExceededException failure)
                {
                    _owner.Failure = failure;

                    throw;
                }

                throw new InvalidOperationException("The actual cleanup elapsed boundary was not reached.");
            }
        }
    }
}
