namespace Doka.Graph.Tests;

/// <summary>Checks exact immediate-continuation pruning independently of tick-domain size.</summary>
public sealed class GraphJourneyContinuationTests
{
    private const long Second = TimeSpan.TicksPerSecond;

    private static readonly GraphQueryOptions s_bounded = new()
    {
        MaxExaminedTransitions = 96,
        MaxRetainedSearchStates = long.MaxValue,
    };

    /// <summary>Reaches a seconds-scale interior inverse or proves the immediately preceding tick excluded.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_SecondsScaleAffineConnection_UsesExactInverseWithoutTickExpansion(
        bool excluded
    )
    {
        // Arrange
        var source = Source(
        [
            Profile(1, "S", "V", 30 * Second, 10 * Second, 1),
            new JourneyTestEdge<string>(2, "V", "T", TimeSpan.Zero, Availability: Windows(30 * Second, 40 * Second)),
        ]);

        var request = Request(
            GraphJourneyObjective.EarliestArrival,
            10 * Second
            - (excluded
                ? 1
                : 0),
            30 * Second);

        // Act
        var result = await Engine(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(!excluded, result.Exists);

        if (!excluded)
        {
            Assert.Equal(Utc(10 * Second), result.Journey!.FirstDepartureUtc);
            Assert.Equal(Utc(30 * Second), result.Journey.ArrivalUtc);
            Assert.Equal(2, result.Journey.Count);
            Assert.Equal(1, result.Journey[0].Edge.Key);
            Assert.Equal(2, result.Journey[1].Edge.Key);
        }

        Assert.InRange(source.JourneyOpenCalls, 1, 8);
        Closed(source);
    }

    /// <summary>Discards an entire minutes-scale family only after complete outgoing adjacency EOF.</summary>
    [Fact]
    public async Task ExecuteAsync_MinutesScaleDead_EndFamilyHasABoundedNegativeProof()
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(1, "S", "V", TimeSpan.Zero, Availability: Windows(0, 600 * Second)),
        ]);

        // Act
        var result = await Engine(source)
            .ExecuteAsync(
                "S",
                "T",
                Request(GraphJourneyObjective.Existence, 600 * Second, 600 * Second),
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.Exists);
        Assert.InRange(source.JourneyOpenCalls, 1, 4);
        Closed(source);
    }

    /// <summary>Uses the existing admission proof for positive transfer without rejecting an arrived target.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_Positive_TransferUnderNoWaitEmptiesOnlyNonTargetDepartureFamilies(
        bool target
    )
    {
        // Arrange
        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"), GraphJourneyReadSourceFixture<string>.Node("V", minimumTransfer: TimeSpan.FromTicks(1)),
                Node("T"),
            ],
            [
                new JourneyTestEdge<string>(1, "S", "V", TimeSpan.Zero, Availability: Windows(0, 600 * Second)),
                new JourneyTestEdge<string>(2, "V", "T"),
            ]);

        // Act
        var result = await Engine(source)
            .ExecuteAsync(
                "S",
                target
                    ? "V"
                    : "T",
                Request(GraphJourneyObjective.EarliestArrival, 600 * Second, 600 * Second),
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(target, result.Exists);

        if (target)
        {
            Assert.Single(result.Journey!);
            Assert.Equal(Utc(0), result.Journey!.ArrivalUtc);
        }

        Assert.InRange(source.JourneyOpenCalls, 1, 4);
        Closed(source);
    }

    /// <summary>Retains later disjoint inverse pieces for both affine signs and traversal directions.</summary>
    [Theory]
    [InlineData(GraphJourneyObjective.Existence, false, false)]
    [InlineData(GraphJourneyObjective.Any, false, false)]
    [InlineData(GraphJourneyObjective.EarliestArrival, false, false)]
    [InlineData(GraphJourneyObjective.Fastest, false, false)]
    [InlineData(GraphJourneyObjective.Existence, true, false)]
    [InlineData(GraphJourneyObjective.Any, true, false)]
    [InlineData(GraphJourneyObjective.EarliestArrival, true, false)]
    [InlineData(GraphJourneyObjective.Fastest, true, false)]
    [InlineData(GraphJourneyObjective.Existence, false, true)]
    [InlineData(GraphJourneyObjective.Any, false, true)]
    [InlineData(GraphJourneyObjective.EarliestArrival, false, true)]
    [InlineData(GraphJourneyObjective.Fastest, false, true)]
    [InlineData(GraphJourneyObjective.Existence, true, true)]
    [InlineData(GraphJourneyObjective.Any, true, true)]
    [InlineData(GraphJourneyObjective.EarliestArrival, true, true)]
    [InlineData(GraphJourneyObjective.Fastest, true, true)]
    public async Task ExecuteAsync_SmallDisjointSignedCases_MatchTheReferenceAndLiteralAnswer(
        GraphJourneyObjective objective,
        bool negative,
        bool reverse
    )
    {
        // Arrange
        var direction = reverse
            ? GraphTraversalDirection.Reverse
            : GraphTraversalDirection.Forward;

        var edges = new[]
        {
            Profile(
                1,
                reverse
                    ? "V"
                    : "S",
                reverse
                    ? "S"
                    : "V",
                9,
                negative
                    ? 20
                    : 0,
                negative
                    ? -2
                    : 1),
            new(
                2,
                reverse
                    ? "T"
                    : "V",
                reverse
                    ? "V"
                    : "T",
                TimeSpan.Zero,
                Availability: new JourneyLiteralAvailability(
                [
                    new GraphJourneyTemporalRange(6, 7), new GraphJourneyTemporalRange(12, 13),
                    new GraphJourneyTemporalRange(16, 17),
                ])),
        };

        var nodes = new[] { Node("S"), Node("V"), Node("T", Windows(12, 13)) };
        var reference = new GraphJourneyReadSourceFixture<string>(nodes, edges);
        var reduced = new GraphJourneyReadSourceFixture<string>(nodes, edges);
        var request = Request(objective, 8, 20);

        // Act
        var expected = await Engine(reference, GraphJourneyReduction.None)
            .ExecuteAsync(
                "S",
                "T",
                request,
                direction,
                s_bounded,
                TestContext.Current.CancellationToken);

        var actual = await Engine(reduced)
            .ExecuteAsync(
                "S",
                "T",
                request,
                direction,
                s_bounded,
                TestContext.Current.CancellationToken);

        // Assert
        Assert.True(expected.Exists);
        Assert.True(actual.Exists);

        if (objective is not GraphJourneyObjective.Existence)
        {
            Assert.Equal(Utc(12), expected.Journey!.ArrivalUtc);
            Assert.Equal(Utc(12), actual.Journey!.ArrivalUtc);
            Assert.Equal(
                Utc(
                    negative
                        ? 8
                        : 6),
                actual.Journey.FirstDepartureUtc);

            Assert.Equal(2, actual.Journey.Count);
            Assert.Equal(1, actual.Journey[0].Edge.Key);
            Assert.Equal(2, actual.Journey[1].Edge.Key);
            Assert.All(actual.Journey, step => Assert.Equal(reverse, step.IsReversed));
        }

        Closed(reference);
        Closed(reduced);
    }

    /// <summary>Keeps every available outgoing duration authority for ordinary charged validation.</summary>
    [Theory]
    [InlineData("missing", GraphDurationFailureReason.MissingDuration, false)]
    [InlineData("conflict", GraphDurationFailureReason.ConflictingSources, false)]
    [InlineData("negative", GraphDurationFailureReason.NegativeDuration, false)]
    [InlineData("missing", GraphDurationFailureReason.MissingDuration, true)]
    [InlineData("conflict", GraphDurationFailureReason.ConflictingSources, true)]
    [InlineData("negative", GraphDurationFailureReason.NegativeDuration, true)]
    public async Task ExecuteAsync_NecessaryAvailability_DoesNotValidateOrSuppressOutgoingDurationErrors(
        string mode,
        GraphDurationFailureReason reason,
        bool targetBound
    )
    {
        // Arrange
        var durations = new JourneyLiteralDurations([]);
        var source = Source(
        [
            new JourneyTestEdge<string>(1, "S", "V", TimeSpan.Zero),
            new JourneyTestEdge<string>(
                2,
                "V",
                "T",
                mode switch
                {
                    "missing" => null,
                    _ => mode switch
                    {
                        "negative" => TimeSpan.FromTicks(-1),
                        _ => TimeSpan.Zero,
                    },
                },
                DurationSource: mode is "conflict"
                    ? durations
                    : null,
                Availability: Windows(4, 5)),
        ]);

        // Act
        var error = await Assert.ThrowsAsync<GraphDurationException>(async () =>
            await Engine(
                    source,
                    targetBound
                        ? GraphJourneyReduction.R6
                        : GraphJourneyReduction.R5)
                .ExecuteAsync(
                    "S",
                    "T",
                    Request(GraphJourneyObjective.EarliestArrival, 5, 10),
                    options: s_bounded,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(reason, error.DurationReason);
        Assert.Equal(0, durations.OpenCalls);
        Closed(source);
    }

    /// <summary>Preserves a direct target and ordinary revisits instead of requiring a further hop.</summary>
    [Fact]
    public async Task ExecuteAsync_RequestedTargetAndZeroEdgeWitnesses_DoNotRequireContinuation()
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(1, "S", "T", TimeSpan.Zero, Availability: Windows(0, 600 * Second)),
        ]);

        var request = Request(GraphJourneyObjective.EarliestArrival, 600 * Second, 600 * Second);

        // Act
        var direct = await Engine(source)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        var zero = await Engine(source)
            .ExecuteAsync(
                "S",
                "S",
                request,
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Single(direct.Journey!);
        Assert.Empty(zero.Journey!);
        Assert.Null(zero.Journey!.FirstDepartureUtc);
        Assert.Equal(1, source.JourneyOpenCalls);
        Closed(source);
    }

    /// <summary>Keeps budget ownership and cleanup when the continuation scan exhausts transition credit.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExploreAsync_ContinuationBudget_StopIsOwnedAndReleasesAllProbeResources(
        bool targetBound
    )
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(1, "S", "V", TimeSpan.Zero),
            new JourneyTestEdge<string>(2, "V", "T", TimeSpan.Zero, Availability: Windows(4, 5)),
        ]);

        // Act
        var result = await Engine(
                source,
                targetBound
                    ? GraphJourneyReduction.R6
                    : GraphJourneyReduction.R5)
            .ExploreAsync(
                "S",
                "T",
                Request(GraphJourneyObjective.EarliestArrival, 5, 10),
                options: new GraphQueryOptions
                {
                    MaxExaminedTransitions = 1,
                    MaxRetainedSearchStates = long.MaxValue,
                },
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(GraphStopReason.TransitionLimit, result.StopReason);
        Assert.Null(result.Result);
        Closed(source);
    }

    /// <summary>Propagates actual probe failures and cancellation with balanced cursor ownership.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ExecuteAsync_ContinuationFailure_PreservesPrimaryIdentityAndCleanup(
        bool cancel,
        bool targetBound
    )
    {
        // Arrange
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var sentinel = new InvalidOperationException("continuation-probe");
        GraphJourneyReadSourceFixture<string>? source = null;
        source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            [
                new JourneyTestEdge<string>(1, "S", "V", TimeSpan.Zero),
                new JourneyTestEdge<string>(2, "V", "T", TimeSpan.Zero, Availability: Windows(4, 5)),
            ])
        {
            BeforeJourneyRead = () =>
            {
                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                if (source!.JourneyOpenCalls < 2)
                {
                    return;
                }

                if (cancel)
                {
                    // WHY: The awaited journey invokes this read hook before the operation cancellation source is
                    // disposed.
                    // ReSharper disable once AccessToDisposedClosure
                    operation.Cancel();
                }
                else
                {
                    throw sentinel;
                }
            },
        };

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await Engine(
                    source,
                    targetBound
                        ? GraphJourneyReduction.R6
                        : GraphJourneyReduction.R5)
                .ExecuteAsync(
                    "S",
                    "T",
                    Request(GraphJourneyObjective.EarliestArrival, 5, 10),
                    options: s_bounded,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: operation.Token));

        // Assert
        if (cancel)
        {
            Assert.Equal(
                operation.Token,
                Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            Assert.Same(sentinel, error);
        }

        Closed(source);
    }

    /// <summary>Finds a delayed direct optimum without enumerating an always-available cycle.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExecuteAsync_TargetArrival_FloorBoundsSecondsScaleCycleWithOrWithoutDeadline(
        bool deadline
    )
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(11, "S", "V", TimeSpan.FromSeconds(10)),
            new JourneyTestEdge<string>(12, "V", "S", TimeSpan.FromSeconds(10)),
            new JourneyTestEdge<string>(13, "S", "T", TimeSpan.Zero, Availability: Windows(20 * Second, 30 * Second)),
            new JourneyTestEdge<string>(14, "V", "V", TimeSpan.Zero),
        ]);

        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival,
            latestArrival: deadline
                ? Utc(20 * Second)
                : null);

        // Act
        var result = await Engine(source, GraphJourneyReduction.All)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.True(result.IsOptimal);
        Assert.Equal(
            13,
            Assert.Single(result.Journey!)
                .Edge.Key);

        Assert.Equal(Utc(20 * Second), result.Journey!.FirstDepartureUtc);
        Assert.Equal(Utc(20 * Second), result.Journey.ArrivalUtc);
        Assert.InRange(source.JourneyOpenCalls, 1, 12);
        Closed(source);
    }

    /// <summary>Preserves time-then-hop ordering after each queued key receives the target floor.</summary>
    [Theory]
    [InlineData(GraphJourneyObjective.Existence, 0)]
    [InlineData(GraphJourneyObjective.Any, 0)]
    [InlineData(GraphJourneyObjective.EarliestArrival, 0)]
    [InlineData(GraphJourneyObjective.Fastest, 0)]
    [InlineData(GraphJourneyObjective.Existence, 1)]
    [InlineData(GraphJourneyObjective.Any, 1)]
    [InlineData(GraphJourneyObjective.EarliestArrival, 1)]
    [InlineData(GraphJourneyObjective.Fastest, 1)]
    [InlineData(GraphJourneyObjective.Existence, 2)]
    [InlineData(GraphJourneyObjective.Any, 2)]
    [InlineData(GraphJourneyObjective.EarliestArrival, 2)]
    [InlineData(GraphJourneyObjective.Fastest, 2)]
    public async Task ExecuteAsync_Target_FloorSmallModesMatchReferenceInBothDirectionsAndUndirectedGraphs(
        GraphJourneyObjective objective,
        int mode
    )
    {
        // Arrange
        var reverse = mode == 1;
        var kind = mode == 2
            ? EdgeKind.Undirected
            : EdgeKind.Directed;

        var rules = new GraphRules(
            mode == 2
                ? GraphKind.Undirected
                : GraphKind.Directed,
            true,
            true);

        var edges = new JourneyTestEdge<string>[]
        {
            new(
                1,
                reverse
                    ? "V"
                    : "S",
                reverse
                    ? "S"
                    : "V",
                TimeSpan.FromTicks(1),
                Kind: kind),
            new(
                2,
                reverse
                    ? "T"
                    : "V",
                reverse
                    ? "V"
                    : "T",
                TimeSpan.FromTicks(1),
                Availability: Windows(5, 6),
                Kind: kind),
            new(
                3,
                reverse
                    ? "T"
                    : "S",
                reverse
                    ? "S"
                    : "T",
                TimeSpan.FromTicks(2),
                Availability: Windows(4, 5),
                Kind: kind),
        };

        var nodes = new[] { Node("S"), Node("V"), Node("T") };
        var reference = new GraphJourneyReadSourceFixture<string>(nodes, edges, rules);
        var reduced = new GraphJourneyReadSourceFixture<string>(nodes, edges, rules);
        var direction = reverse
            ? GraphTraversalDirection.Reverse
            : GraphTraversalDirection.Forward;

        var request = Request(objective, 5, 8);

        // Act
        var expected = await Engine(reference, GraphJourneyReduction.None)
            .ExecuteAsync(
                "S",
                "T",
                request,
                direction,
                s_bounded,
                TestContext.Current.CancellationToken);

        var actual = await Engine(reduced, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "T",
                request,
                direction,
                s_bounded,
                TestContext.Current.CancellationToken);

        // Assert
        Assert.True(expected.Exists);
        Assert.True(actual.Exists);

        if (objective is GraphJourneyObjective.EarliestArrival or GraphJourneyObjective.Fastest)
        {
            Assert.Equal(Utc(6), actual.Journey!.ArrivalUtc);
            Assert.Equal(
                3,
                Assert.Single(actual.Journey)
                    .Edge.Key);

            Assert.Equal(TimeSpan.FromTicks(2), actual.Journey.Duration);
        }

        if (objective is not GraphJourneyObjective.EarliestArrival)
        {
            Assert.Equal(reference.JourneyOpenCalls, reduced.JourneyOpenCalls);
        }

        Closed(reference);
        Closed(reduced);
    }

    /// <summary>Stops a real infinite recurrence once the earliest incoming prefix is certified.</summary>
    [Fact]
    public async Task EarliestTargetArrivalAsync_Target_FloorUsesEarliestPrefixWithoutDrainingInfinitePeriodicFuture()
    {
        // Arrange
        var periodic = GraphRecurrencePreparation.Prepare(
            new GraphRecurrence.UtcPeriodic(
                new GraphTimeWindow(Utc(20 * Second), Utc(21 * Second)),
                TimeSpan.FromSeconds(10),
                new GraphRecurrenceBounds(null, null, null)),
            GraphTimePolicy.Ticks);

        var availability = new FirstReadOnlyAvailability(new GraphRecurrenceAvailabilitySource(periodic));
        var source = Source([new JourneyTestEdge<string>(1, "S", "T", TimeSpan.Zero, Availability: availability)]);
        var execution = new GraphExecutionScope(s_bounded, TestContext.Current.CancellationToken);

        // Act
        var floor = await GraphJourneyContinuation.EarliestTargetArrivalAsync(
            source,
            "T",
            0,
            DateTime.MaxValue.Ticks,
            GraphTraversalDirection.Forward,
            execution,
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(20 * Second, floor);
        Assert.Equal(1, availability.ReadCalls);
        Assert.True(availability.IncompleteObserved);
        Assert.Equal(GraphTickRange.MaximumExclusive, availability.LastDemand!.Value.EndExclusive);
        Assert.Equal(0, availability.LiveCursors);
        Closed(source);
    }

    /// <summary>Uses readiness when a prefix has not yet certified its returned positive window.</summary>
    [Fact]
    public async Task EarliestTargetArrivalAsync_Target_FloorUnknownPrefixFallsBackWithoutFalseAbsence()
    {
        // Arrange
        var availability = new UnprovedPrefixAvailability();
        var source = Source([new JourneyTestEdge<string>(1, "S", "T", TimeSpan.Zero, Availability: availability)]);
        var execution = new GraphExecutionScope(s_bounded, TestContext.Current.CancellationToken);

        // Act
        var floor = await GraphJourneyContinuation.EarliestTargetArrivalAsync(
            source,
            "T",
            0,
            DateTime.MaxValue.Ticks,
            GraphTraversalDirection.Forward,
            execution,
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(0, floor);
        Assert.Equal(1, availability.ReadCalls);
        Assert.Equal(0, availability.LiveCursors);
        Closed(source);
    }

    /// <summary>Includes an unbounded incoming edge when other target edges start later.</summary>
    [Fact]
    public async Task ExecuteAsync_Target_FloorUnboundedIncomingPreservesAnEarlierTwoHopRoute()
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(1, "S", "V", TimeSpan.FromTicks(1)),
            new JourneyTestEdge<string>(2, "V", "T", TimeSpan.Zero),
            new JourneyTestEdge<string>(3, "S", "T", TimeSpan.Zero, Availability: Windows(4, 5)),
        ]);

        // Act
        var result = await Engine(source, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "T",
                Request(GraphJourneyObjective.EarliestArrival, 5, 8),
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Utc(1), result.Journey!.ArrivalUtc);
        Assert.Equal(2, result.Journey.Count);
        Closed(source);
    }

    /// <summary>A complete negative incoming proof closes the query without unrelated forward expansion.</summary>
    [Fact]
    public async Task ExecuteAsync_Target_FloorEmptyIncomingProvesAbsenceWithoutUnrelatedForwardReads()
    {
        // Arrange
        var sentinel = new InvalidOperationException("ordinary-forward-read");
        GraphJourneyReadSourceFixture<string>? source = null;
        source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            [new JourneyTestEdge<string>(1, "S", "V", TimeSpan.Zero, Availability: Windows(0, 5))])
        {
            BeforeJourneyRead = () =>
            {
                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                if (source!.JourneyOpenCalls >= 3)
                {
                    throw sentinel;
                }
            },
        };

        // Act
        var result = await Engine(source, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "T",
                new GraphJourneyRequest(
                    Utc(0),
                    GraphJourneyStartMode.AtOrAfter,
                    GraphJourneyWaitMode.Allowed,
                    GraphJourneyObjective.EarliestArrival,
                    latestFirstDeparture: Utc(600 * Second),
                    latestArrival: Utc(600 * Second)),
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(result.Exists);
        Assert.Null(result.Journey);
        Assert.Equal(2, source.JourneyOpenCalls);
        Closed(source);
    }

    /// <summary>Closed target availability distinguishes a negative proof from a supported positive bound.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EarliestTargetArrivalAsync_Target_FloorCompleteCoveragePreservesPositiveAndNegativeCertificates(
        bool available
    )
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(
                1,
                "S",
                "T",
                TimeSpan.Zero,
                Availability: available
                    ? Windows(20, 21)
                    : Windows(0, 1)),
        ]);

        var execution = new GraphExecutionScope(s_bounded, TestContext.Current.CancellationToken);

        // Act
        var floor = await GraphJourneyContinuation.EarliestTargetArrivalAsync(
            source,
            "T",
            10,
            DateTime.MaxValue.Ticks,
            GraphTraversalDirection.Forward,
            execution,
            null,
            TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            available
                ? 20
                : DateTime.MaxValue.Ticks + 1,
            floor);

        Closed(source);
    }

    /// <summary>An incoming proof failure propagates instead of becoming a completed negative result.</summary>
    [Fact]
    public async Task ExecuteAsync_Target_FloorIncomingFailureCannotCertifyAbsence()
    {
        // Arrange
        var failure = new InvalidOperationException("incoming-proof-failed");
        GraphJourneyReadSourceFixture<string>? source = null;
        source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("V"), Node("T")],
            [new JourneyTestEdge<string>(1, "S", "V", TimeSpan.Zero, Availability: Windows(0, 5))])
        {
            BeforeJourneyRead = () =>
            {
                // WHY: This deterministic probe intentionally observes live state changes during execution.
                // ReSharper disable once AccessToModifiedClosure
                if (source!.JourneyOpenCalls == 2)
                {
                    throw failure;
                }
            },
        };

        // Act
        var observed = await Record.ExceptionAsync(async () =>
            await Engine(source, GraphJourneyReduction.R6)
                .ExecuteAsync(
                    "S",
                    "T",
                    Request(GraphJourneyObjective.EarliestArrival, 5, 8),
                    options: s_bounded,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken));

        // Assert
        Assert.Same(failure, observed);
        Closed(source);
    }

    /// <summary>Skips optional target IO when the whole source already proves time-translation invariance.</summary>
    [Fact]
    public async Task ExecuteAsync_Target_FloorDoesNotActivateOnACertifiedTimeInvariantDefinition()
    {
        // Arrange
        var source = Source(
        [
            new JourneyTestEdge<string>(1, "S", "V", TimeSpan.FromTicks(1)),
            new JourneyTestEdge<string>(2, "S", "T", TimeSpan.FromTicks(1)),
        ]);

        // Act
        var result = await Engine(source, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "T",
                Request(GraphJourneyObjective.EarliestArrival, 5, 8),
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(Utc(1), result.Journey!.ArrivalUtc);
        Assert.Equal(1, source.JourneyOpenCalls);
        Closed(source);
    }

    /// <summary>Leaves contradictory deadlines and required membership checks at their ordinary authority.</summary>
    [Fact]
    public async Task ExecuteAsync_Target_FloorPreservesDeadlineReferenceAndZeroTargetControls()
    {
        // Arrange
        var source = Source([new JourneyTestEdge<string>(1, "S", "T", TimeSpan.Zero, Availability: Windows(4, 5))]);
        var request = new GraphJourneyRequest(
            Utc(5),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.EarliestArrival,
            latestArrival: Utc(4));

        // Act
        var absent = await Engine(source, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "T",
                request,
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        var missing = await Record.ExceptionAsync(async () =>
            await Engine(source, GraphJourneyReduction.R6)
                .ExecuteAsync(
                    "missing",
                    "T",
                    request,
                    options: s_bounded,
                    direction: GraphTraversalDirection.Forward,
                    cancellationToken: TestContext.Current.CancellationToken));

        var zero = await Engine(source, GraphJourneyReduction.R6)
            .ExecuteAsync(
                "S",
                "S",
                Request(GraphJourneyObjective.EarliestArrival, 8, 8),
                options: s_bounded,
                direction: GraphTraversalDirection.Forward,
                cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.False(absent.Exists);
        Assert.IsType<GraphReferenceException>(missing);
        Assert.Empty(zero.Journey!);
        Assert.Equal(0, source.JourneyOpenCalls);
        Closed(source);
    }

    /// <summary>Publishes both rebuilt heaps together and retains original ownership on bounded failures.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RaiseArrivalFloor_LazyArrival_FloorRebuildsNormalBoundaryAndActiveKeysWithoutLosingOwners(
        int mode
    )
    {
        // Arrange
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var clock = new RebuildClock(operation);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = 128,
                MaxElapsedTime = mode == 2
                    ? TimeSpan.FromDays(1)
                    : null,
            },
            clock,
            observations: null,
            cancellationToken: operation.Token);

        using var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            Request(GraphJourneyObjective.EarliestArrival, 5, 8),
            GraphJourneyReduction.None,
            false,
            null);

        await using var agenda = new GraphJourneyAgenda<string, int>(execution);
        var root = state.Initial(Node("S"));
        var active = new AgendaProbeWork(execution, state, root, new GraphJourneyPriority(0, 0), false);
        var slow = new AgendaProbeWork(execution, state, root, new GraphJourneyPriority(0, 4), false);
        var fast = new AgendaProbeWork(execution, state, root, new GraphJourneyPriority(1, 3), false);
        var boundarySlow = new AgendaProbeWork(execution, state, root, new GraphJourneyPriority(0, 5), true);
        var boundaryFast = new AgendaProbeWork(execution, state, root, new GraphJourneyPriority(1, 2), true);
        agenda.Add(active);
        Assert.Same(active, agenda.Pop());
        agenda.Add(slow);
        agenda.Add(fast);
        agenda.Add(boundarySlow);
        agenda.Add(boundaryFast);
        GraphReadCleanup.Throw(state.CaptureRelease(root, null));
        var before = execution.RetainedRecords;
        var filler = mode == 1
            ? execution.RemainingRetainedRecords!.Value
            : 0;

        execution.Retain(filler);
        clock.Armed = mode == 2;

        // Act
        // WHY: Record.Exception completes this callback before agenda is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => agenda.RaiseArrivalFloor(10));
        execution.Release(filler);
        var failedMinimum = agenda.Minimum;
        var failedActivePriority = active.Priority;
        var failedRetained = execution.RetainedRecords;

        if (mode == 1)
        {
            agenda.RaiseArrivalFloor(10);
        }

        var rebuiltActivePriority = active.Priority;
        (GraphJourneyWork<string, int>? Work, BigInteger Primary)[] observedOrder = [];

        if (mode != 2)
        {
            await agenda.CompleteAsync();
            observedOrder = new (GraphJourneyWork<string, int>?, BigInteger)[4];

            // WHY: Capture each owned pop before completion so all observations remain in the single Assert phase.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < observedOrder.Length; index++)
            {
                var work = agenda.Pop();
                observedOrder[index] = (work, work?.Priority.Primary ?? long.MinValue);
                await agenda.CompleteAsync();
            }
        }

        // WHY: Release the temporal agenda/state before checking the final ownership ledger.
        // ReSharper disable once DisposeOnUsingVariable
        await agenda.DisposeAsync();

        // ReSharper disable once DisposeOnUsingVariable
        state.Dispose();

        // Assert
        if (mode == 0)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.Equal(new GraphJourneyPriority(0, 4), failedMinimum);
            Assert.Equal(new GraphJourneyPriority(0, 0), failedActivePriority);
            Assert.Equal(before, failedRetained);

            if (mode == 1)
            {
                Assert.IsType<GraphBudgetExceededException>(error);
            }
            else
            {
                Assert.Equal(
                    operation.Token,
                    Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                        .CancellationToken);
            }
        }

        if (mode != 2)
        {
            Assert.Equal(new GraphJourneyPriority(10, 0), rebuiltActivePriority);
            AgendaProbeWork[] expectedOrder = [boundaryFast, fast, slow, boundarySlow];

            // WHY: Pair the captured pops and priorities with their independently declared expected ordinal.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < expectedOrder.Length; index++)
            {
                Assert.Same(expectedOrder[index], observedOrder[index].Work);
                Assert.Equal(10, observedOrder[index].Primary);
            }
        }

        Assert.Equal(0, execution.RetainedRecords);

        foreach (var work in new[]
            {
                active,
                slow,
                fast,
                boundarySlow,
                boundaryFast,
            })
        {
            Assert.Equal(1, work.DisposalCount);
        }
    }

    private static GraphJourneyTraversal<string, string, int> Engine(
        GraphJourneyReadSourceFixture<string> source,
        GraphJourneyReduction reductions = GraphJourneyReduction.R5
    ) => new(source, reductions: reductions);

    private static GraphJourneyReadSourceFixture<string> Source(
        JourneyTestEdge<string>[] edges
    ) => new([Node("S"), Node("V"), Node("T")], edges);

    private static GraphJourneyNodeFacts<string> Node(
        string key,
        IGraphJourneyAvailabilitySource? availability = null
    ) => GraphJourneyReadSourceFixture<string>.Node(key, availability);

    private static JourneyTestEdge<string> Profile(
        int key,
        string source,
        string target,
        long end,
        long duration,
        long change
    ) => new(
        key,
        source,
        target,
        DurationSource: new GraphDurationProfileSource(
            GraphDurationProfile.Create(
            [
                new GraphDurationSection.Affine(
                    new GraphTimeWindow(Utc(0), Utc(end)),
                    TimeSpan.FromTicks(duration),
                    Utc(0),
                    change,
                    1),
            ])));

    private static JourneyLiteralAvailability Windows(
        long first,
        long end
    ) => new([new GraphJourneyTemporalRange(first, end)]);

    private static GraphJourneyRequest Request(
        GraphJourneyObjective objective,
        long latestDeparture,
        long latestArrival
    ) => new(
        Utc(0),
        GraphJourneyStartMode.AtOrAfter,
        GraphJourneyWaitMode.Forbidden,
        objective,
        latestFirstDeparture: Utc(latestDeparture),
        latestArrival: Utc(latestArrival));

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private static void Closed(
        GraphJourneyReadSourceFixture<string> source
    )
    {
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.Equal(source.JourneyOpenCalls, source.JourneyDisposeCalls);
        Assert.Equal(0, source.LastExecution!.RetainedRecords);
    }

    private sealed class AgendaProbeWork : GraphJourneyWork<string, int>
    {
        internal AgendaProbeWork(
            GraphExecutionScope execution,
            GraphJourneyStateStore<string, int> state,
            int parent,
            GraphJourneyPriority priority,
            bool boundary
        ) : base(execution, state, parent, priority)
        {
            IsBoundaryWork = boundary;
        }

        internal int DisposalCount { get; private set; }
        internal override bool IsBoundaryWork { get; }

        protected override ValueTask<Exception?> CloseAsync(
            Exception? primary
        )
        {
            DisposalCount++;

            return ValueTask.FromResult(primary);
        }
    }

    private sealed class RebuildClock : TimeProvider
    {
        private readonly CancellationTokenSource _operation;

        private int _armedReads;
        private long _ticks;

        public RebuildClock(
            CancellationTokenSource operation
        )
        {
            _operation = operation;
        }

        internal bool Armed { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp()
        {
            if (Armed && ++_armedReads == 2)
            {
                _operation.Cancel();
            }

            return ++_ticks;
        }
    }

    private sealed class FirstReadOnlyAvailability
        : IGraphJourneyAvailabilitySource
    {
        private readonly IGraphJourneyAvailabilitySource _inner;

        public FirstReadOnlyAvailability(
            IGraphJourneyAvailabilitySource inner
        )
        {
            _inner = inner;
        }

        internal int ReadCalls { get; private set; }
        internal int LiveCursors { get; private set; }
        internal bool IncompleteObserved { get; private set; }
        internal GraphTickRange? LastDemand { get; private set; }
        public bool IsUnbounded => _inner.IsUnbounded;

        public async ValueTask<IGraphJourneyAvailabilityCursor> OpenAsync(
            GraphTickRange demand,
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            var cursor = await _inner.OpenAsync(demand, execution, cancellationToken);
            LastDemand = demand;
            LiveCursors++;

            return new Cursor(this, cursor);
        }

        private sealed class Cursor
            : IGraphJourneyAvailabilityCursor
        {
            private readonly IGraphJourneyAvailabilityCursor _innerCursor;
            private readonly FirstReadOnlyAvailability _owner;

            private bool _disposed;
            private bool _read;

            public Cursor(
                FirstReadOnlyAvailability owner,
                IGraphJourneyAvailabilityCursor innerCursor
            )
            {
                _owner = owner;
                _innerCursor = innerCursor;
            }

            public GraphJourneyTemporalCoverage Coverage => _innerCursor.Coverage;

            public async ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                if (_read)
                {
                    throw new InvalidOperationException("The earliest certified prefix needs no future refill.");
                }

                _read = true;
                _owner.ReadCalls++;
                var batch = await _innerCursor.ReadAsync(maximumWindows, cancellationToken);
                _owner.IncompleteObserved |= !Coverage.IsComplete;

                return batch;
            }

            public async ValueTask DisposeAsync()
            {
                if (!_disposed)
                {
                    _disposed = true;
                    _owner.LiveCursors--;
                    await _innerCursor.DisposeAsync();
                }
            }
        }
    }

    private sealed class UnprovedPrefixAvailability : IGraphJourneyAvailabilitySource
    {
        internal int ReadCalls { get; private set; }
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

        private sealed class Cursor : IGraphJourneyAvailabilityCursor
        {
            private readonly GraphTickRange _demand;
            private readonly GraphExecutionScope _execution;
            private readonly UnprovedPrefixAvailability _owner;

            private bool _disposed;

            public Cursor(
                UnprovedPrefixAvailability owner,
                GraphTickRange demand,
                GraphExecutionScope execution
            )
            {
                _owner = owner;
                _demand = demand;
                _execution = execution;
            }

            public GraphJourneyTemporalCoverage Coverage => new(_demand, _demand.StartInclusive, false);

            public ValueTask<GraphJourneyWindowBatch?> ReadAsync(
                int maximumWindows,
                CancellationToken cancellationToken
            )
            {
                _execution.Checkpoint(cancellationToken);

                if (_owner.ReadCalls++ != 0)
                {
                    throw new InvalidOperationException("An unproved optional bound must fall back.");
                }

                var batch = new GraphJourneyWindowBatch(_execution, 1);
                batch.Append(20 * Second, 21 * Second);

                return ValueTask.FromResult<GraphJourneyWindowBatch?>(batch);
            }

            public ValueTask DisposeAsync()
            {
                if (!_disposed)
                {
                    _disposed = true;
                    _owner.LiveCursors--;
                }

                return ValueTask.CompletedTask;
            }
        }
    }
}
