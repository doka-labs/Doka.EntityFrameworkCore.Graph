namespace Doka.Graph.Tests;

/// <summary>Checks the actual optional journey protocols, immutable outputs and shared ownership boundaries.</summary>
public sealed class GraphJourneyContractTests
{
    [Fact]
    public void Constructor_RequestInterpretation_PreservesRequestTicksAndUsesTheExistingPolicyOnce()
    {
        // Arrange
        var conversions = 0;
        var policy = new GraphTimePolicy(
            GraphTimePrecision.Microseconds,
            GraphTimePrecisionLoss.Reject,
            value =>
            {
                conversions++;

                return Utc(value.Ticks + 100);
            });

        // Act
        var request = new GraphJourneyRequest(
            new DateTime(5, DateTimeKind.Unspecified),
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Forbidden,
            GraphJourneyObjective.Fastest,
            maximumWaitPerVisit: TimeSpan.Zero,
            latestFirstDeparture: new DateTime(8, DateTimeKind.Local),
            latestArrival: new DateTime(10, DateTimeKind.Unspecified),
            timePolicy: policy);

        // Assert
        Assert.Equal(Utc(105), request.ReferenceTimeUtc);
        Assert.Equal(Utc(108), request.LatestFirstDepartureUtc);
        Assert.Equal(Utc(110), request.LatestArrivalUtc);
        Assert.Equal(TimeSpan.Zero, request.MaximumWaitPerVisit);
        Assert.Null(request.MaximumTotalWait);
        Assert.Equal(GraphJourneyWaitMode.Forbidden, request.WaitMode);
        Assert.Equal(GraphJourneyStartMode.AtOrAfter, request.StartMode);
        Assert.Equal(GraphJourneyObjective.Fastest, request.Objective);
        Assert.Equal(3, conversions);
    }

    [Fact]
    public void Utc_IndependentDeadlines_MayPrecedeReadinessWithoutAConfigurationErrorOrHiddenHorizon()
    {
        // Arrange
        var reference = Utc(10);

        // Act
        var bounded = new GraphJourneyRequest(
            reference,
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Any,
            latestFirstDeparture: Utc(0),
            latestArrival: Utc(9));

        var unbounded = new GraphJourneyRequest(
            reference,
            GraphJourneyStartMode.AtOrAfter,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival);

        // Assert
        Assert.Equal(Utc(0), bounded.LatestFirstDepartureUtc);
        Assert.Equal(Utc(9), bounded.LatestArrivalUtc);
        Assert.Null(unbounded.LatestFirstDepartureUtc);
        Assert.Null(unbounded.LatestArrivalUtc);
        Assert.Null(unbounded.MaximumWaitPerVisit);
        Assert.Null(unbounded.MaximumTotalWait);
    }

    [Theory]
    [InlineData("start")]
    [InlineData("wait")]
    [InlineData("objective")]
    [InlineData("edge")]
    public void Utc_UnknownRequestModes_AreRejectedBeforeExecution(
        string field
    )
    {
        // Arrange
        var start = field == "start"
            ? (GraphJourneyStartMode)91
            : GraphJourneyStartMode.Exact;

        var wait = field == "wait"
            ? (GraphJourneyWaitMode)91
            : GraphJourneyWaitMode.Allowed;

        var objective = field == "objective"
            ? (GraphJourneyObjective)91
            : GraphJourneyObjective.Any;

        var edge = field == "edge"
            ? (GraphEdgeAvailabilityRule)91
            : GraphEdgeAvailabilityRule.AtDeparture;

        // Act
        var error = Record.Exception(() => new GraphJourneyRequest(
            Utc(0),
            start,
            wait,
            objective,
            edgeAvailabilityRule: edge));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Utc_Optional_WaitLimitsRejectNegativeValuesButDoNotInventNumericDefaults(
        bool total
    )
    {
        // Arrange
        var negative = TimeSpan.FromTicks(-1);

        // Act
        var error = Record.Exception(() => new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.Any,
            maximumWaitPerVisit: total
                ? null
                : negative,
            maximumTotalWait: total
                ? negative
                : null));

        // Assert
        Assert.Equal(
            total
                ? "maximumTotalWait"
                : "maximumWaitPerVisit",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);
    }

    [Fact]
    public void Utc_ZeroEdgeWitness_HasReferenceArrivalAndNoActualDeparture()
    {
        // Arrange
        var start = new NodeReference<string, string>(new GraphReference<string>("g"), "S");

        // Act
        var journey = new GraphJourney<string, string, int>(start, Utc(10), []);

        // Assert
        Assert.Equal(start, journey.Start);
        Assert.Equal(start, journey.End);
        Assert.Equal(Utc(10), journey.ArrivalUtc);
        Assert.Null(journey.FirstDepartureUtc);
        Assert.Equal(TimeSpan.Zero, journey.Duration);
        Assert.Equal(TimeSpan.Zero, journey.InitialDelay);
        Assert.Equal(TimeSpan.Zero, journey.TotalWaiting);
        Assert.Empty(journey);
    }

    [Fact]
    public void Utc_TimedWitness_PreservesOriginalOrientationFirstDepartureAndCumulativeVisitWaiting()
    {
        // Arrange
        var graph = new GraphReference<string>("g");
        var start = new NodeReference<string, string>(graph, "S");
        var first = new GraphStep<string, string, int>(graph, "S", "B", 11, EdgeKind.Directed, false);
        var returned = new GraphStep<string, string, int>(graph, "B", "S", 12, EdgeKind.Undirected, true);
        var final = new GraphStep<string, string, int>(graph, "S", "T", 13, EdgeKind.Directed, false);

        // Act
        var journey = new GraphJourney<string, string, int>(
            start,
            Utc(0),
            [
                new GraphJourneyStep<string, string, int>(first, Utc(10), Utc(10), Utc(11)),
                new GraphJourneyStep<string, string, int>(returned, Utc(11), Utc(12), Utc(13)),
                new GraphJourneyStep<string, string, int>(final, Utc(13), Utc(15), Utc(16)),
            ]);

        // Assert
        Assert.Equal(Utc(10), journey.FirstDepartureUtc);
        Assert.Equal(Utc(16), journey.ArrivalUtc);
        Assert.Equal(TimeSpan.FromTicks(10), journey.InitialDelay);
        Assert.Equal(TimeSpan.FromTicks(6), journey.Duration);
        Assert.Equal(TimeSpan.FromTicks(3), journey.TotalWaiting);
        Assert.Equal(3, journey.Count);
        Assert.True(journey[1].IsReversed);
        Assert.Equal("B", journey[1].From.Key);
        Assert.Equal("S", journey[1].To.Key);
        Assert.Equal("S", journey[1].Edge.Source);
        Assert.Equal("B", journey[1].Edge.Target);
        Assert.Equal(12, journey[1].Edge.Key);
    }

    [Theory]
    [InlineData(GraphJourneyObjective.Existence, false)]
    [InlineData(GraphJourneyObjective.Any, false)]
    [InlineData(GraphJourneyObjective.EarliestArrival, true)]
    [InlineData(GraphJourneyObjective.Fastest, true)]
    public void Constructor_ACompletedWitness_IsLabeledOnlyWithItsActuallyRequestedProof(
        GraphJourneyObjective objective,
        bool optimal
    )
    {
        // Arrange
        var journey = Witness();

        // Act
        var result = new GraphJourneyResult<string, string, int>(objective, true, journey);

        // Assert
        Assert.Equal(objective, result.Objective);
        Assert.Equal(GraphJourneyOutcome.Found, result.Outcome);
        Assert.Same(journey, result.Journey);
        Assert.True(result.Exists);
        Assert.Equal(optimal, result.IsOptimal);
    }

    [Fact]
    public void Constructor_Existence_CanCompleteWithoutMandatoryWitnessReconstruction()
    {
        // Arrange
        const GraphJourneyObjective objective = GraphJourneyObjective.Existence;

        // Act
        var result = new GraphJourneyResult<string, string, int>(objective, true);

        // Assert
        Assert.True(result.Exists);
        Assert.Null(result.Journey);
        Assert.False(result.IsOptimal);
    }

    [Fact]
    public void Constructor_IncompleteExploration_RetainsOnlyACompleteValidIncumbentWithoutClaimingOptimality()
    {
        // Arrange
        var incumbent = Witness();

        // Act
        var exploration = new GraphJourneyExploration<string, string, int>(
            null,
            GraphStopReason.TransitionLimit,
            incumbent);

        // Assert
        Assert.False(exploration.IsComplete);
        Assert.Null(exploration.Result);
        Assert.Same(incumbent, exploration.Incumbent);
        Assert.Equal(GraphStopReason.TransitionLimit, exploration.StopReason);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Constructor_CompleteAndIncompleteProofChannels_CannotBeInterchanged(
        bool completed
    )
    {
        // Arrange
        var result = new GraphJourneyResult<string, string, int>(GraphJourneyObjective.Any, false);

        // Act
        var error = Record.Exception(() => new GraphJourneyExploration<string, string, int>(
            completed
                ? null
                : result,
            completed
                ? GraphStopReason.Completed
                : GraphStopReason.RetainedStateLimit));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    [Theory]
    [InlineData(GraphJourneyFailureReason.ArrivalNotRepresentable)]
    [InlineData(GraphJourneyFailureReason.WitnessNotRepresentable)]
    public void Constructor_JourneyRangeErrors_PreserveTheirPreciseReasonAndDoNotReplaceDurationErrors(
        GraphJourneyFailureReason reason
    )
    {
        // Arrange
        var duration = new GraphDurationException(GraphDurationFailureReason.NotRepresentable);

        // Act
        var journey = new GraphJourneyException(reason);

        // Assert
        Assert.Equal(GraphErrorCode.ResultNotRepresentable, journey.Code);
        Assert.Equal(reason, journey.JourneyReason);
        Assert.Equal(GraphErrorCode.ResultNotRepresentable, duration.Code);
    }

    [Fact]
    public void Constructor_TrueFiniteKAndLargerFiniteBounds_AreNeverReconstructedAsInfinity()
    {
        // Arrange
        var k = (BigInteger)DateTime.MaxValue.Ticks + 1;
        var beyond = k * k;

        // Act
        var finite = new GraphJourneyTemporalRange(null, k);
        var extended = new GraphJourneyTemporalRange(-beyond, beyond);
        var infinite = new GraphJourneyTemporalRange(null, null);

        // Assert
        Assert.False(finite.IsUnbounded);
        Assert.Equal(k, finite.EndExclusive);
        Assert.True(finite.Contains(k - 1));
        Assert.False(finite.Contains(k));
        Assert.True(infinite.Contains(k));
        Assert.True(infinite.IsUnbounded);
        Assert.Equal(beyond, extended.EndExclusive);
        Assert.Equal(-beyond, extended.StartInclusive);
    }

    [Fact]
    public void Constructor_DemandCompletionAndGlobalSourceExhaustion_AreDistinctProofs()
    {
        // Arrange
        var demand = new GraphTickRange(3, 10);

        // Act
        var covered = new GraphJourneyTemporalCoverage(demand, 10, true);
        var incomplete = new GraphJourneyTemporalCoverage(demand, 5, false, true);
        var invalid = Record.Exception(() => new GraphJourneyTemporalCoverage(demand, 5, true));

        // Assert
        Assert.True(covered.IsComplete);
        Assert.False(covered.IsSourceExhausted);
        Assert.False(incomplete.IsComplete);
        Assert.True(incomplete.IsSourceExhausted);
        Assert.Equal(5, incomplete.ProvenUntilExclusive);
        Assert.IsType<ArgumentException>(invalid);
    }

    [Fact]
    public async Task OpenJourneyEdgesAsync_TemporalProjections_AreBoundedOwnedAndUnchargedUntilAnActualAttempt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("A"), Node("B"), Node("T")],
            [
                new JourneyTestEdge<string>(11, "S", "A", TimeSpan.FromTicks(1)),
                new JourneyTestEdge<string>(12, "S", "B", TimeSpan.Zero),
                new JourneyTestEdge<string>(13, "S", "T", TimeSpan.FromTicks(3)),
            ]);

        var execution = Scope();
        execution.Retain(1);

        // Act
        var cursor = await source.OpenJourneyEdgesAsync(
            "S",
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        var first = await cursor.ReadAsync(cancellationToken)
            ?? throw new InvalidOperationException("The literal first adjacency batch is absent.");

        var firstCount = first.Count;
        var copied = first[0];
        var firstRetained = execution.RetainedRecords;
        var readerAtYield = source.ReaderOpen;
        first.Dispose();
        var second = await cursor.ReadAsync(cancellationToken);
        var secondCount = second?.Count;
        second?.Dispose();
        var end = await cursor.ReadAsync(cancellationToken);
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(2, firstCount);
        Assert.Equal(1, secondCount);
        Assert.Null(end);
        Assert.Equal(4, firstRetained);
        Assert.False(readerAtYield);
        Assert.Equal("A", copied.Arc.Neighbor);
        Assert.Equal("A", copied.Target.Inspection.CanonicalKey);
        Assert.Equal(11, copied.Arc.EdgeKey);
        Assert.False(copied.Arc.ExaminationAlreadyCharged);
        Assert.Equal(TimeSpan.FromTicks(1), copied.ConstantDuration);
        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.Same(execution, source.LastExecution);
    }

    [Fact]
    public async Task Node_BothSourceProtocols_ShareCanonicalIdentityAndIndependentlyOwnedLiteralInputs()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        GraphJourneyNodeFacts<string>[] nodes = [Node("S"), Node("T")];
        JourneyTestEdge<string>[] edges = [new(11, "S", "T", TimeSpan.Zero)];
        var source = new GraphJourneyReadSourceFixture<string>(
            nodes,
            edges,
            comparer: StringComparer.OrdinalIgnoreCase);

        var execution = Scope();

        // Act
        nodes[0] = Node("changed");
        edges[0] = new JourneyTestEdge<string>(99, "changed", "T", TimeSpan.FromTicks(50));
        var structural = await source.InspectNodeAsync("s", execution, cancellationToken);
        var temporal = await source.InspectJourneyNodeAsync("s", execution, cancellationToken);
        var missing = await source.InspectJourneyNodeAsync("missing", execution, cancellationToken);
        execution.Retain(1);
        var cursor = await source.OpenJourneyEdgesAsync(
            temporal.Inspection.CanonicalKey,
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        var batch = await cursor.ReadAsync(cancellationToken)
            ?? throw new InvalidOperationException("The literal original batch is absent.");

        var original = batch[0].Arc.EdgeKey;
        batch.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal("S", structural.CanonicalKey);
        Assert.Equal(structural.CanonicalKey, temporal.Inspection.CanonicalKey);
        Assert.Same(StringComparer.OrdinalIgnoreCase, source.NodeComparer);
        Assert.False(missing.Inspection.Exists);
        Assert.Equal(11, original);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task CanReachAsync_StructuralSearch_DoesNotConsumeOptionalEmptyAvailabilityOrInvalidDurationData()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var availability = new JourneyLiteralAvailability([]);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", availability)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(-1), Availability: availability)]);

        var traversal = new GraphTraversal<string, string, int>(source);

        // Act
        var reachable = await traversal.CanReachAsync(
            "S",
            "T",
            direction: GraphTraversalDirection.Forward,
            options: null,
            cancellationToken: cancellationToken);

        // Assert
        Assert.True(reachable);
        Assert.Equal(0, source.JourneyInspectCalls);
        Assert.Equal(0, source.JourneyOpenCalls);
        Assert.Equal(0, source.JourneyReadCalls);
        Assert.Equal(0, availability.OpenCalls);
    }

    [Fact]
    public void FromTicks_TranslationCertificate_CoversTheCompleteDefinitionAndPermitsRelativeVisitConstraints()
    {
        // Arrange
        var nodes = new[]
        {
            Node("S", minimumTransfer: TimeSpan.FromTicks(3)), Node("T", maximumStay: TimeSpan.FromTicks(3)),
        };

        // Act
        var source = new GraphJourneyReadSourceFixture<string>(
            nodes,
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.FromTicks(1))]);

        // Assert
        Assert.True(source.IsTimeTranslationInvariant);
        Assert.Equal(0, source.JourneyReadCalls);
    }

    [Theory]
    [InlineData("later-edge")]
    [InlineData("node")]
    [InlineData("duration")]
    [InlineData("empty")]
    public async Task OpenJourneyEdgesAsync_ATemporalRoleHiddenBeyondTheFirstBatch_DefeatsWholeSourceTranslation(
        string role
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var availability = new JourneyLiteralAvailability(
            role == "empty"
                ? []
                : [new GraphJourneyTemporalRange(100, 101)]);

        var duration = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(100, 101),
                new GraphDurationFunction(1, 0, 1),
                0),
        ]);

        var source = new GraphJourneyReadSourceFixture<string>(
            [
                Node("S"), Node("A"),
                Node(
                    "T",
                    role == "node"
                        ? availability
                        : null),
            ],
            [
                new JourneyTestEdge<string>(11, "S", "A", TimeSpan.FromTicks(1)),
                new JourneyTestEdge<string>(
                    12,
                    "A",
                    "T",
                    role == "duration"
                        ? null
                        : TimeSpan.FromTicks(1),
                    DurationSource: role == "duration"
                        ? duration
                        : null,
                    Availability: role is "later-edge" or "empty"
                        ? availability
                        : null),
            ]) { BatchSize = 1 };

        var execution = Scope();
        execution.Retain(1);

        // Act
        var cursor = await source.OpenJourneyEdgesAsync(
            "S",
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        var first = await cursor.ReadAsync(cancellationToken)
            ?? throw new InvalidOperationException("The literal first edge is absent.");

        var firstDuration = first[0].ConstantDuration;
        first.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(TimeSpan.FromTicks(1), firstDuration);
        Assert.False(source.IsTimeTranslationInvariant);
        Assert.Equal(0, availability.OpenCalls);
        Assert.Equal(0, duration.OpenCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task OpenAsync_DurationProjection_RetainsTrueDomainAndPhaseInsteadOfUsingTheDemandStart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(100, 110),
                new GraphDurationFunction(0, 1, 1),
                100),
        ]);

        var execution = Scope();
        execution.Retain(1);

        // Act
        var cursor = await source.OpenAsync(new GraphTickRange(102, 104), execution, cancellationToken);

        var batch = await cursor.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The literal duration contribution is absent.");

        var contribution = batch[0];
        var coverage = cursor.Coverage;
        batch.Dispose();
        var end = await cursor.ReadAsync(1, cancellationToken);
        await cursor.DisposeAsync();
        execution.Release(1);
        var raw = contribution.Function.Intercept
            + contribution.Function.ChangeTicks * (102 - contribution.OriginShift);

        // Assert
        Assert.Equal((BigInteger)100, contribution.Domain.StartInclusive);
        Assert.Equal((BigInteger)110, contribution.Domain.EndExclusive);
        Assert.Equal(100, contribution.OriginShift);
        Assert.Equal(2, raw);
        Assert.True(coverage.IsComplete);
        Assert.Equal(104, coverage.ProvenUntilExclusive);
        Assert.Null(end);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retain_TemporalDemands_ReopenInReverseAbsoluteOrderWithoutLosingEarlierFacts(
        bool duration
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var execution = Scope();
        var availability = new JourneyLiteralAvailability(
        [
            new GraphJourneyTemporalRange(0, 1), new GraphJourneyTemporalRange(100, 101),
        ]);

        var durations = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(new GraphJourneyTemporalRange(0, 1), new GraphDurationFunction(2, 0, 1), 0),
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(100, 101),
                new GraphDurationFunction(1, 0, 1),
                100),
        ]);

        var starts = new List<BigInteger?>();
        var complete = new List<bool>();

        // Act
        foreach (var demand in new[] { new GraphTickRange(100, 101), new GraphTickRange(0, 1) })
        {
            execution.Retain(1);

            if (duration)
            {
                var cursor = await durations.OpenAsync(demand, execution, cancellationToken);
                var batch = await cursor.ReadAsync(1, cancellationToken)
                    ?? throw new InvalidOperationException("The requested duration contribution is absent.");

                starts.Add(batch[0].Domain.StartInclusive);
                batch.Dispose();
                await cursor.ReadAsync(1, cancellationToken);
                complete.Add(cursor.Coverage.IsComplete);
                await cursor.DisposeAsync();
            }
            else
            {
                var cursor = await availability.OpenAsync(demand, execution, cancellationToken);
                var batch = await cursor.ReadAsync(1, cancellationToken)
                    ?? throw new InvalidOperationException("The requested availability window is absent.");

                starts.Add(batch[0].StartInclusive);
                batch.Dispose();
                await cursor.ReadAsync(1, cancellationToken);
                complete.Add(cursor.Coverage.IsComplete);
                await cursor.DisposeAsync();
            }

            execution.Release(1);
        }

        // Assert
        Assert.Equal(new BigInteger?[] { 100, 0 }, starts);
        Assert.All(complete, Assert.True);
        Assert.Equal(
            2,
            duration
                ? durations.OpenCalls
                : availability.OpenCalls);

        Assert.Equal(0, durations.LiveCursors);
        Assert.Equal(0, availability.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, execution.ExaminedTransitions);
    }

    [Fact]
    public void Append_FailedProjectionValidation_CompensatesThePendingRecordBeforeDisposal()
    {
        // Arrange
        var execution = Scope();
        var batch = new GraphDurationContributionBatch(execution, 1);

        // Act
        // WHY: Record.Exception completes this callback before batch is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => batch.Append(0, 1, new GraphDurationFunction(0, 0, 0), 0));
        var retainedAfterFailure = execution.RetainedRecords;
        var committed = batch.Count;
        batch.Dispose();

        // Assert
        Assert.Equal(
            GraphDurationFailureReason.InvalidRate,
            Assert.IsType<GraphDurationException>(error)
                .DurationReason);

        Assert.Equal(1, retainedAfterFailure);
        Assert.Equal(0, committed);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_CancellationDuringProjection_DoesNotCancelRequiredCursorRelease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]) { BeforeJourneyRead = canceled.Cancel };

        var execution = new GraphExecutionScope(new GraphQueryOptions { MaxRetainedSearchStates = 10 }, canceled.Token);
        execution.Retain(1);
        var cursor = await source.OpenJourneyEdgesAsync(
            "S",
            GraphTraversalDirection.Forward,
            execution,
            canceled.Token);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.ReadAsync(canceled.Token));
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_ProjectionAndCleanupFailures_RetainBothOriginalObjectsAndReleaseTheCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var primary = new InvalidOperationException("literal read failure");
        var cleanup = new InvalidOperationException("literal cleanup failure");
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)])
        {
            JourneyReadFailure = primary,
            JourneyDisposeFailure = cleanup,
        };

        var execution = Scope();
        execution.Retain(1);
        var cursor = await source.OpenJourneyEdgesAsync(
            "S",
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(async () => await cursor.ReadAsync(cancellationToken));
        var combined = await GraphReadCleanup.CaptureAsync(cursor, error);
        execution.Release(1);

        // Assert
        var failures = Assert.IsType<AggregateException>(combined);
        Assert.Collection(
            failures.InnerExceptions,
            first => Assert.Same(primary, first),
            second => Assert.Same(cleanup, second));

        Assert.Equal(0, source.LiveJourneyCursors);
        Assert.False(source.ReaderOpen);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_APartialAvailabilityBatch_DoesNotClaimDemandOrSourceEof()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source =
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, 1), new GraphJourneyTemporalRange(2, 3)]);

        var execution = Scope();
        execution.Retain(1);
        var cursor = await source.OpenAsync(new GraphTickRange(0, 4), execution, cancellationToken);

        // Act
        var first = await cursor.ReadAsync(1, cancellationToken);
        var firstCount = first?.Count;
        var firstWindow = first is { Count: > 0 }
            ? first[0]
            : (GraphJourneyTemporalRange?)null;

        var firstRetained = execution.RetainedRecords;
        var partial = cursor.Coverage;
        first?.Dispose();
        var afterFirstDispose = execution.RetainedRecords;
        var second = await cursor.ReadAsync(1, cancellationToken);
        var secondCount = second?.Count;
        var secondWindow = second is { Count: > 0 }
            ? second[0]
            : (GraphJourneyTemporalRange?)null;

        var secondRetained = execution.RetainedRecords;
        var complete = cursor.Coverage;
        second?.Dispose();
        var end = await cursor.ReadAsync(1, cancellationToken);
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.NotNull(first);
        Assert.Equal(1, firstCount);
        Assert.Equal((BigInteger)0, firstWindow?.StartInclusive);
        Assert.Equal((BigInteger)1, firstWindow?.EndExclusive);
        Assert.Equal(3, firstRetained);
        Assert.False(partial.IsComplete);
        Assert.False(partial.IsSourceExhausted);
        Assert.Equal(0, partial.ProvenUntilExclusive);
        Assert.Equal(1, afterFirstDispose);
        Assert.NotNull(second);
        Assert.Equal(1, secondCount);
        Assert.Equal((BigInteger)2, secondWindow?.StartInclusive);
        Assert.Equal((BigInteger)3, secondWindow?.EndExclusive);
        Assert.Equal(3, secondRetained);
        Assert.True(complete.IsComplete);
        Assert.True(complete.IsSourceExhausted);
        Assert.Equal(4, complete.ProvenUntilExclusive);
        Assert.Null(end);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task OpenAsync_AnOperationallyFullFiniteKWindow_CannotSupplyTheUnboundedTranslationFact()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source =
            new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, GraphTickRange.MaximumExclusive)]);

        var graph = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T", source)],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]);

        var execution = Scope();
        execution.Retain(1);
        var demand = new GraphTickRange(DateTime.MaxValue.Ticks, GraphTickRange.MaximumExclusive);

        // Act
        var cursor = await source.OpenAsync(demand, execution, cancellationToken);

        var batch = await cursor.ReadAsync(1, cancellationToken)
            ?? throw new InvalidOperationException("The finite endpoint window is absent.");

        var window = batch[0];
        batch.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal((BigInteger)GraphTickRange.MaximumExclusive, window.EndExclusive);
        Assert.False(window.IsUnbounded);
        Assert.False(source.IsUnbounded);
        Assert.False(graph.IsTimeTranslationInvariant);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public async Task ReadAsync_Zero_WorkAllowsRawProjectionButBlocksTheActualArcAttemptBeforeAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = new GraphJourneyReadSourceFixture<string>(
            [Node("S"), Node("T")],
            [new JourneyTestEdge<string>(11, "S", "T", TimeSpan.Zero)]);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 0,
                MaxRetainedSearchStates = 10,
            },
            cancellationToken);

        execution.Retain(1);
        var cursor = await source.OpenJourneyEdgesAsync(
            "S",
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        // Act
        var batch = await cursor.ReadAsync(cancellationToken)
            ?? throw new InvalidOperationException("The unexamined projection is absent.");

        var arc = batch[0].Arc;
        var projectedWork = execution.ExaminedTransitions;
        var error = Record.Exception(() => GraphArcRules.Admit(
            source.Rules,
            source.NodeComparer,
            "S",
            GraphTraversalDirection.Forward,
            in arc,
            execution));

        batch.Dispose();
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(0, projectedWork);
        Assert.Equal(
            GraphBudgetKind.ExaminedTransitions,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(0, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(arc.ExaminationAlreadyCharged);
    }

    [Fact]
    public async Task ReadAsync_APartialDurationBatch_RetainsEachActualContributionBeforeDemandEof()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(new GraphJourneyTemporalRange(0, 1), new GraphDurationFunction(2, 0, 1), 0),
            new GraphDurationContribution(new GraphJourneyTemporalRange(2, 3), new GraphDurationFunction(5, 0, 1), 2),
        ]);

        var execution = Scope();
        execution.Retain(1);
        var cursor = await source.OpenAsync(new GraphTickRange(0, 4), execution, cancellationToken);

        // Act
        var first = await cursor.ReadAsync(1, cancellationToken);
        var firstCount = first?.Count;
        var firstRow = first is { Count: > 0 }
            ? first[0]
            : (GraphDurationContribution?)null;

        var firstRetained = execution.RetainedRecords;
        var partial = cursor.Coverage;
        first?.Dispose();
        var afterFirstDispose = execution.RetainedRecords;
        var second = await cursor.ReadAsync(1, cancellationToken);
        var secondCount = second?.Count;
        var secondRow = second is { Count: > 0 }
            ? second[0]
            : (GraphDurationContribution?)null;

        var secondRetained = execution.RetainedRecords;
        var complete = cursor.Coverage;
        second?.Dispose();
        var end = await cursor.ReadAsync(1, cancellationToken);
        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.NotNull(first);
        Assert.Equal(1, firstCount);
        Assert.Equal((BigInteger)0, firstRow?.Domain.StartInclusive);
        Assert.Equal((BigInteger)1, firstRow?.Domain.EndExclusive);
        Assert.Equal((Int128)2, firstRow?.Function.Intercept);
        Assert.Equal((BigInteger)0, firstRow?.OriginShift);
        Assert.Equal(3, firstRetained);
        Assert.Equal(1, afterFirstDispose);
        Assert.False(partial.IsComplete);
        Assert.False(partial.IsSourceExhausted);
        Assert.Equal(0, partial.ProvenUntilExclusive);
        Assert.NotNull(second);
        Assert.Equal(1, secondCount);
        Assert.Equal((BigInteger)2, secondRow?.Domain.StartInclusive);
        Assert.Equal((BigInteger)3, secondRow?.Domain.EndExclusive);
        Assert.Equal((Int128)5, secondRow?.Function.Intercept);
        Assert.Equal((BigInteger)2, secondRow?.OriginShift);
        Assert.Equal(3, secondRetained);
        Assert.True(complete.IsComplete);
        Assert.True(complete.IsSourceExhausted);
        Assert.Equal(4, complete.ProvenUntilExclusive);
        Assert.Null(end);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AcquireTransition_OneExplicitDurationAuthority_IsValidWithoutOpeningTheAlternativeSource(
        bool contributions
    )
    {
        // Arrange
        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(null, null),
                new GraphDurationFunction(7, 0, 1),
                0),
        ]);

        var facts = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                "T",
                11,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node("T"),
            contributions
                ? null
                : TimeSpan.FromTicks(7),
            contributions
                ? source
                : null);

        var execution = Scope();

        // Act
        execution.AcquireTransition();
        var error = Record.Exception(facts.ValidateDurationSelection);

        // Assert
        Assert.Null(error);
        Assert.Equal(
            contributions
                ? null
                : TimeSpan.FromTicks(7),
            facts.ConstantDuration);

        Assert.Same(
            contributions
                ? source
                : null,
            facts.DurationSource);

        Assert.Equal(0, source.OpenCalls);
        Assert.Equal(1, execution.ExaminedTransitions);
    }

    [Theory]
    [InlineData(7)]
    [InlineData(8)]
    public void AcquireTransition_SelectingTwoDurationAuthorities_ConflictsEvenWhenTheirRawValuesAgree(
        long contributionTicks
    )
    {
        // Arrange
        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(null, null),
                new GraphDurationFunction(contributionTicks, 0, 1),
                0),
        ]);

        var facts = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                "T",
                11,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node("T"),
            TimeSpan.FromTicks(7),
            source);

        var execution = Scope();

        // Act
        execution.AcquireTransition();
        var error = Record.Exception(facts.ValidateDurationSelection);

        // Assert
        var conflict = Assert.IsType<GraphDurationException>(error);
        Assert.Equal(GraphDurationFailureReason.ConflictingSources, conflict.DurationReason);
        Assert.Equal(GraphErrorCode.InvalidData, conflict.Code);
        Assert.Equal(7, (int)GraphDurationFailureReason.ConflictingSources);
        Assert.Equal(3, (int)GraphDurationFailureReason.ConflictingSections);
        Assert.Equal(6, (int)GraphDurationFailureReason.NotRepresentable);
        Assert.Equal(0, source.OpenCalls);
        Assert.Equal(1, execution.ExaminedTransitions);
    }

    [Fact]
    public void AcquireTransition_MissingDuration_StaysRawValidUntilADepartureActuallyRequiresAValue()
    {
        // Arrange
        var facts = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                "T",
                11,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node("T"),
            null);

        var execution = Scope();

        // Act
        execution.AcquireTransition();
        var error = Record.Exception(facts.ValidateDurationSelection);

        // Assert
        Assert.Null(error);
        Assert.Null(facts.ConstantDuration);
        Assert.Null(facts.DurationSource);
        Assert.Equal(1, execution.ExaminedTransitions);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Append_Raw_ConflictProjectionIsUnchargedAndSelectionValidationFollowsTheActualAttempt(
        long workLimit
    )
    {
        // Arrange
        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(null, null),
                new GraphDurationFunction(7, 0, 1),
                0),
        ]);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = workLimit,
                MaxRetainedSearchStates = 10,
            },
            TestContext.Current.CancellationToken);

        var batch = new GraphJourneyEdgeBatch<string, int>(execution, 1);
        var selectionCalls = 0;
        var rules = new GraphRules(GraphKind.Directed, true, true);

        // Act
        batch.Append(
            "T",
            11,
            EdgeKind.Directed,
            false,
            true,
            true,
            Node("T"),
            TimeSpan.FromTicks(7),
            source);

        var facts = batch[0];
        var projectedWork = execution.ExaminedTransitions;
        var arc = facts.Arc;
        var error = Record.Exception(() =>
        {
            if (GraphArcRules.Admit(
                rules,
                StringComparer.Ordinal,
                "S",
                GraphTraversalDirection.Forward,
                in arc,
                execution))
            {
                // WHY: Absent availability is unbounded; only this charged actual attempt reaches source selection.
                selectionCalls++;
                facts.ValidateDurationSelection();
            }
        });

        batch.Dispose();

        // Assert
        Assert.Equal(0, projectedWork);
        Assert.Equal(workLimit, execution.ExaminedTransitions);
        Assert.Equal(workLimit, selectionCalls);
        Assert.Equal(0, source.OpenCalls);
        Assert.Equal(0, execution.RetainedRecords);

        if (workLimit == 0)
        {
            Assert.Equal(
                GraphBudgetKind.ExaminedTransitions,
                Assert.IsType<GraphBudgetExceededException>(error)
                    .Budget);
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
    public void AcquireTransition_ASingleNegativeConstant_RetainsTheExistingValueFailureAfterSourceSelection()
    {
        // Arrange
        var negative = TimeSpan.FromTicks(-1);
        var facts = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                "T",
                11,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            Node("T"),
            negative);

        var execution = Scope();

        // Act
        execution.AcquireTransition();
        var selectionError = Record.Exception(facts.ValidateDurationSelection);
        var valueError = Record.Exception(() => GraphDurationArithmetic.Constant(negative));

        // Assert
        Assert.Null(selectionError);
        Assert.Equal(negative, facts.ConstantDuration);
        Assert.Equal(
            GraphDurationFailureReason.NegativeDuration,
            Assert.IsType<GraphDurationException>(valueError)
                .DurationReason);

        Assert.Equal(1, execution.ExaminedTransitions);
    }

    [Theory]
    [InlineData("current-request")]
    [InlineData("previous-request")]
    [InlineData("prefix")]
    [InlineData("completion")]
    [InlineData("global-tail")]
    [InlineData("premature-null")]
    public void ValidateProgress_CoverageProgress_RejectsChangedIdentityRegressionAndPrematureNull(
        string failure
    )
    {
        // Arrange
        var demand = new GraphTickRange(3, 10);
        var previous = new GraphJourneyTemporalCoverage(demand, 5, false);
        var current = new GraphJourneyTemporalCoverage(demand, 7, false);
        var endOfDemand = false;

        switch (failure)
        {
            case "current-request":
                current = new GraphJourneyTemporalCoverage(new GraphTickRange(4, 10), 7, false);

                break;

            case "previous-request":
                previous = new GraphJourneyTemporalCoverage(new GraphTickRange(2, 10), 5, false);

                break;

            case "prefix":
                current = new GraphJourneyTemporalCoverage(demand, 4, false);

                break;

            case "completion":
                previous = new GraphJourneyTemporalCoverage(demand, 10, true);
                current = new GraphJourneyTemporalCoverage(demand, 10, false);

                break;

            case "global-tail":
                previous = new GraphJourneyTemporalCoverage(demand, 5, false, true);

                break;

            case "premature-null":
                endOfDemand = true;

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(failure));
        }

        // Act
        var error = Record.Exception(() => current.ValidateProgress(demand, previous, endOfDemand));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Theory]
    [InlineData("initial", false)]
    [InlineData("unchanged", false)]
    [InlineData("partial-source", false)]
    [InlineData("demand-only", false)]
    [InlineData("complete-source", true)]
    [InlineData("repeated-complete", true)]
    public void ValidateProgress_CoverageProgress_PreservesPartialMetadataAndSeparatesTheCompleteGlobalProof(
        string profile,
        bool expectedGlobalProof
    )
    {
        // Arrange
        var demand = new GraphTickRange(3, 10);
        GraphJourneyTemporalCoverage? previous = new GraphJourneyTemporalCoverage(demand, 5, false);
        _ = new GraphJourneyTemporalCoverage(demand, 7, false);
        GraphJourneyTemporalCoverage current;
        var endOfDemand = false;

        switch (profile)
        {
            case "initial":
                previous = null;
                current = new GraphJourneyTemporalCoverage(demand, 3, false);

                break;

            case "unchanged":
                current = new GraphJourneyTemporalCoverage(demand, 5, false);

                break;

            case "partial-source":
                current = new GraphJourneyTemporalCoverage(demand, 7, false, true);

                break;

            case "demand-only":
                current = new GraphJourneyTemporalCoverage(demand, 10, true);
                endOfDemand = true;

                break;

            case "complete-source":
                previous = new GraphJourneyTemporalCoverage(demand, 5, false, true);
                current = new GraphJourneyTemporalCoverage(demand, 10, true, true);
                endOfDemand = true;

                break;

            case "repeated-complete":
                previous = new GraphJourneyTemporalCoverage(demand, 10, true, true);
                current = new GraphJourneyTemporalCoverage(demand, 10, true, true);
                endOfDemand = true;

                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(profile));
        }

        // Act
        var error = Record.Exception(() => current.ValidateProgress(demand, previous, endOfDemand));
        var completeGlobalProof = current.HasCompleteGlobalTailProof;

        // Assert
        Assert.Null(error);
        Assert.Equal(expectedGlobalProof, completeGlobalProof);

        if (profile == "partial-source")
        {
            Assert.True(current.IsSourceExhausted);
            Assert.False(current.IsComplete);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadAsync_LiteralAvailability_WithholdsGlobalProofForAnOmittedWindowStartingAtK(
        bool emptyDemand
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var k = GraphTickRange.MaximumExclusive;
        var demand = new GraphTickRange(
            emptyDemand
                ? k
                : DateTime.MaxValue.Ticks,
            k);

        var source = new JourneyLiteralAvailability(
        [
            new GraphJourneyTemporalRange(0, k), new GraphJourneyTemporalRange(k, (BigInteger)k + 10),
        ]);

        var execution = Scope();
        execution.Retain(1);
        var cursor = await source.OpenAsync(demand, execution, cancellationToken);
        var initial = cursor.Coverage;

        // Act
        var first = await cursor.ReadAsync(1, cancellationToken);
        var firstCount = first?.Count ?? 0;
        var firstWindow = first is { Count: > 0 }
            ? first[0]
            : (GraphJourneyTemporalRange?)null;

        var firstCoverage = cursor.Coverage;
        var retainedDuringFirst = execution.RetainedRecords;
        first?.Dispose();
        var end = await cursor.ReadAsync(1, cancellationToken);
        var complete = cursor.Coverage;
        var progressError = Record.Exception(() =>
        {
            firstCoverage.ValidateProgress(demand, initial, first is null);
            complete.ValidateProgress(demand, firstCoverage, end is null);
        });

        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(
            emptyDemand
                ? 0
                : 1,
            firstCount);

        Assert.Equal(
            emptyDemand
                ? 1
                : 3,
            retainedDuringFirst);

        Assert.Equal(emptyDemand, firstCoverage.IsComplete);
        Assert.Null(progressError);
        Assert.Null(end);
        Assert.Equal(demand, complete.Requested);
        Assert.Equal(k, complete.ProvenUntilExclusive);
        Assert.True(complete.IsComplete);
        Assert.False(complete.IsSourceExhausted);
        Assert.False(complete.HasCompleteGlobalTailProof);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);

        if (emptyDemand)
        {
            Assert.Null(first);
            Assert.Null(firstWindow);
        }
        else
        {
            Assert.NotNull(first);
            Assert.Equal((BigInteger)0, firstWindow?.StartInclusive);
            Assert.Equal((BigInteger)k, firstWindow?.EndExclusive);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReadAsync_LiteralDuration_WithholdsGlobalProofForAnOmittedContributionStartingAtK(
        bool emptyDemand
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var k = GraphTickRange.MaximumExclusive;
        var demand = new GraphTickRange(
            emptyDemand
                ? k
                : DateTime.MaxValue.Ticks,
            k);

        var source = new JourneyLiteralDurations(
        [
            new GraphDurationContribution(new GraphJourneyTemporalRange(0, k), new GraphDurationFunction(2, 0, 1), 0),
            new GraphDurationContribution(
                new GraphJourneyTemporalRange(k, (BigInteger)k + 10),
                new GraphDurationFunction(3, 0, 1),
                k),
        ]);

        var execution = Scope();
        execution.Retain(1);
        var cursor = await source.OpenAsync(demand, execution, cancellationToken);
        var initial = cursor.Coverage;

        // Act
        var first = await cursor.ReadAsync(1, cancellationToken);
        var firstCount = first?.Count ?? 0;
        var firstRow = first is { Count: > 0 }
            ? first[0]
            : (GraphDurationContribution?)null;

        var firstCoverage = cursor.Coverage;
        var retainedDuringFirst = execution.RetainedRecords;
        first?.Dispose();
        var end = await cursor.ReadAsync(1, cancellationToken);
        var complete = cursor.Coverage;
        var progressError = Record.Exception(() =>
        {
            firstCoverage.ValidateProgress(demand, initial, first is null);
            complete.ValidateProgress(demand, firstCoverage, end is null);
        });

        await cursor.DisposeAsync();
        execution.Release(1);

        // Assert
        Assert.Equal(
            emptyDemand
                ? 0
                : 1,
            firstCount);

        Assert.Equal(
            emptyDemand
                ? 1
                : 3,
            retainedDuringFirst);

        Assert.Equal(emptyDemand, firstCoverage.IsComplete);
        Assert.Null(progressError);
        Assert.Null(end);
        Assert.Equal(demand, complete.Requested);
        Assert.Equal(k, complete.ProvenUntilExclusive);
        Assert.True(complete.IsComplete);
        Assert.False(complete.IsSourceExhausted);
        Assert.False(complete.HasCompleteGlobalTailProof);
        Assert.Equal(0, source.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);

        if (emptyDemand)
        {
            Assert.Null(first);
            Assert.Null(firstRow);
        }
        else
        {
            Assert.NotNull(first);
            Assert.Equal((BigInteger)0, firstRow?.Domain.StartInclusive);
            Assert.Equal((BigInteger)k, firstRow?.Domain.EndExclusive);
            Assert.Equal((Int128)2, firstRow?.Function.Intercept);
            Assert.Equal((BigInteger)0, firstRow?.OriginShift);
        }
    }

    [Theory]
    [InlineData(false, "finite")]
    [InlineData(true, "finite")]
    [InlineData(false, "empty-source")]
    [InlineData(true, "empty-source")]
    [InlineData(false, "empty-demand-past")]
    [InlineData(true, "empty-demand-past")]
    [InlineData(false, "handed-tail")]
    [InlineData(true, "handed-tail")]
    public async Task OpenAsync_Literal_CompleteFiniteOrEmptySourcesKeepTheirQualifiedGlobalProof(
        bool duration,
        string profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var k = GraphTickRange.MaximumExclusive;
        GraphJourneyTemporalRange[] windows = profile switch
        {
            "finite" => [new GraphJourneyTemporalRange(0, 1)],
            "empty-source" => [],
            "empty-demand-past" => [new GraphJourneyTemporalRange(0, k)],
            "handed-tail" => [new GraphJourneyTemporalRange(0, (BigInteger)k + 10)],
            _ => throw new ArgumentOutOfRangeException(nameof(profile)),
        };

        var demand = profile switch
        {
            "empty-demand-past" => new GraphTickRange(k, k),
            "handed-tail" => new GraphTickRange(DateTime.MaxValue.Ticks, k),
            _ => new GraphTickRange(0, 4),
        };

        var contributions = new GraphDurationContribution[windows.Length];

        for (var index = 0; index < windows.Length; index++)
        {
            contributions[index] = new GraphDurationContribution(windows[index], new GraphDurationFunction(2, 0, 1), 0);
        }

        var availability = new JourneyLiteralAvailability(windows);
        var durations = new JourneyLiteralDurations(contributions);
        var execution = Scope();
        execution.Retain(1);
        int count;
        long? retainedDuringBatch;
        GraphJourneyTemporalCoverage complete;
        Exception? progressError;
        bool hasEof;

        // Act
        if (duration)
        {
            var cursor = await durations.OpenAsync(demand, execution, cancellationToken);
            var initial = cursor.Coverage;
            var batch = await cursor.ReadAsync(1, cancellationToken);
            count = batch?.Count ?? 0;
            retainedDuringBatch = execution.RetainedRecords;
            var firstCoverage = cursor.Coverage;
            batch?.Dispose();
            var end = await cursor.ReadAsync(1, cancellationToken);
            complete = cursor.Coverage;
            hasEof = end is null;
            progressError = Record.Exception(() =>
            {
                firstCoverage.ValidateProgress(demand, initial, batch is null);
                complete.ValidateProgress(demand, firstCoverage, hasEof);
            });

            await cursor.DisposeAsync();
        }
        else
        {
            var cursor = await availability.OpenAsync(demand, execution, cancellationToken);
            var initial = cursor.Coverage;
            var batch = await cursor.ReadAsync(1, cancellationToken);
            count = batch?.Count ?? 0;
            retainedDuringBatch = execution.RetainedRecords;
            var firstCoverage = cursor.Coverage;
            batch?.Dispose();
            var end = await cursor.ReadAsync(1, cancellationToken);
            complete = cursor.Coverage;
            hasEof = end is null;
            progressError = Record.Exception(() =>
            {
                firstCoverage.ValidateProgress(demand, initial, batch is null);
                complete.ValidateProgress(demand, firstCoverage, hasEof);
            });

            await cursor.DisposeAsync();
        }

        execution.Release(1);

        // Assert
        var expectedCount = profile is "finite" or "handed-tail"
            ? 1
            : 0;

        Assert.Equal(expectedCount, count);
        Assert.Equal(
            expectedCount == 1
                ? 3
                : 1,
            retainedDuringBatch);

        Assert.Null(progressError);
        Assert.True(hasEof);
        Assert.Equal(demand, complete.Requested);
        Assert.Equal(demand.EndExclusive, complete.ProvenUntilExclusive);
        Assert.True(complete.IsComplete);
        Assert.True(complete.IsSourceExhausted);
        Assert.True(complete.HasCompleteGlobalTailProof);
        Assert.Equal(0, availability.LiveCursors);
        Assert.Equal(0, durations.LiveCursors);
        Assert.Equal(0, execution.RetainedRecords);
    }

    private static GraphJourneyNodeFacts<string> Node(
        string key,
        IGraphJourneyAvailabilitySource? availability = null,
        TimeSpan? minimumTransfer = null,
        TimeSpan? maximumStay = null
    ) => GraphJourneyReadSourceFixture<string>.Node(key, availability, minimumTransfer, maximumStay);

    private static GraphExecutionScope Scope() => new(
        new GraphQueryOptions
        {
            MaxExaminedTransitions = 100,
            MaxRetainedSearchStates = 100,
        },
        TestContext.Current.CancellationToken);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private static GraphJourney<string, string, int> Witness()
    {
        var graph = new GraphReference<string>("g");

        return new GraphJourney<string, string, int>(
            new NodeReference<string, string>(graph, "S"),
            Utc(0),
            [
                new GraphJourneyStep<string, string, int>(
                    new GraphStep<string, string, int>(graph, "S", "T", 11, EdgeKind.Directed, false),
                    Utc(10),
                    Utc(10),
                    Utc(11)),
            ]);
    }
}
