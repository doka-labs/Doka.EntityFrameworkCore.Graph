namespace Doka.Graph.Tests;

internal static partial class GraphJourneyFootprintFixtures
{
    private static int AddLiteral(
        GraphJourneyStateStore<string, int> state,
        int parent,
        Original original,
        long departure,
        long duration
    )
    {
        ref readonly var prefix = ref state.Borrow(parent);
        if (!StringComparer.Ordinal.Equals(original.From, prefix.Node.Inspection.CanonicalKey)
            || prefix.Arrival != departure)
        {
            throw new InvalidOperationException("The literal edge must continue its genuine no-wait parent.");
        }

        var arrival = checked(departure + duration);
        var first = prefix.IsInitial
            ? departure
            : prefix.FirstDeparture;

        var waiting = checked(prefix.TotalWait
            + (prefix.IsInitial
                ? 0
                : departure - prefix.Arrival));

        var hops = checked(prefix.Hops + 1);
        var edge = new GraphJourneyEdgeFacts<string, int>(
            new GraphArc<string, int>(
                original.To,
                original.Key,
                EdgeKind.Directed,
                false,
                true,
                true,
                false),
            CreateNode(original.To),
            TimeSpan.FromTicks(duration));

        var index = state.TryAdd(
            parent,
            in edge,
            departure,
            arrival,
            first,
            waiting,
            hops,
            default);

        if (index < 0)
        {
            throw new InvalidOperationException("The declared genuine prefix was unexpectedly rejected.");
        }

        return index;
    }

    private static Exception? ReleaseCaller(
        GraphJourneyStateStore<string, int> state,
        ref int index,
        Exception? primary
    )
    {
        var owned = index;
        index = -1;

        return owned < 0
            ? primary
            : state.CaptureRelease(owned, primary);
    }

    /// <summary>Checks final owners before outcomes; recorder overflow is an explicit measurement failure.</summary>
    internal static void AssertClosed(
        TerminalRun run
    )
    {
        Assert.Equal(0, run.FinalRetained);
        Assert.Equal(0, run.LiveEdgeCursors);
        Assert.Equal(2, run.Inspections);
        Assert.True(run.Io.IsValid, "The bounded test recorder overflowed or received inconsistent lifecycle data.");
        Assert.Equal(0, run.Io.DroppedCalls);

        foreach (var source in run.Io.Sources)
        {
            Assert.Equal(0, source.LiveCursors);
        }

        AssertLedger(run.Mode, run.Diagnostics.Snapshot);
    }

    /// <summary>Checks literal terminal semantics in O(witness length), without production semantic helpers.</summary>
    internal static void AssertTerminal(
        Scene scene,
        TerminalRun run
    )
    {
        AssertClosed(run);

        if (scene.Family is Family.UnknownTail)
        {
            Assert.Null(run.Result);
            Assert.Null(run.Exploration);
            Assert.Equal(
                GraphJourneyFailureReason.ArrivalNotRepresentable,
                Assert.IsType<GraphJourneyException>(run.Error)
                    .JourneyReason);

            return;
        }

        if (scene.Family is Family.Failure)
        {
            AssertFailure(scene, run);

            return;
        }

        Assert.Null(run.Error);
        var result = Assert.IsType<GraphJourneyResult<string, string, int>>(run.Result);

        if (scene.Family is Family.NoWaitAntichain or Family.CertifiedNativeEnd)
        {
            Assert.Equal(GraphJourneyOutcome.NoRoute, result.Outcome);
            Assert.Null(result.Journey);

            if (scene.Family is Family.NoWaitAntichain)
            {
                Assert.Equal(0, run.Diagnostics.Dominated);
                Assert.Equal(0, run.Diagnostics.Plateaus);
                Assert.False(run.Diagnostics.TranslationUsed);

                if (run.Diagnostics.Snapshot is { } snapshot)
                {
                    if (run.Mode is Mode.ObservedNone)
                    {
                        Assert.Equal(
                            0,
                            snapshot.Role(GraphRetainedRole.DominanceBucket)
                                .Acquired);

                        Assert.Equal(
                            0,
                            snapshot.Role(GraphRetainedRole.DominanceEntry)
                                .Acquired);
                    }
                    else
                    {
                        Assert.True(
                            snapshot.Role(GraphRetainedRole.DominanceBucket)
                                .Acquired
                            > 0);

                        Assert.True(
                            snapshot.Role(GraphRetainedRole.DominanceEntry)
                                .Acquired
                            > 0);

                        Assert.True(snapshot.Work(GraphObservationMetric.DominanceComparisons) > 0);
                    }
                }
            }

            return;
        }

        Assert.True(result.IsOptimal);
        var journey = Assert.IsType<GraphJourney<string, string, int>>(result.Journey);
        AssertOriginals(scene, journey, "S", "T");

        switch (scene.Family)
        {
            case Family.LayeredDag:
                AssertLayered(journey);

                break;
            case Family.UtcPhase:
                var utcStep = Assert.Single(journey);
                Assert.Equal(60000, utcStep.Edge.Key);
                Assert.Equal(1012, utcStep.DepartureUtc.Ticks);
                Assert.Equal(1014, journey.ArrivalUtc.Ticks);
                Assert.Equal(1012, journey.InitialDelay.Ticks);
                Assert.Equal(0, journey.TotalWaiting.Ticks);
                Assert.Equal(Ceiling(8 - (utcStep.DepartureUtc.Ticks - 1008), 2), utcStep.Duration.Ticks);

                break;
            case Family.CalendarPartners:
                AssertCalendar(journey);

                break;
            case Family.WideRaw:
                var wideStep = Assert.Single(journey);
                Assert.Equal(80000, wideStep.Edge.Key);
                Assert.Equal(0, wideStep.DepartureUtc.Ticks);
                Assert.Equal(1, journey.ArrivalUtc.Ticks);
                Assert.Equal(1, journey.Duration.Ticks);
                var origin = -(BigInteger.One << 100);
                Assert.Equal(BigInteger.One, origin + 1 + (0 - origin));

                if (run.Diagnostics.Snapshot is { } snapshot)
                {
                    Assert.Equal(
                        13,
                        snapshot.Magnitude(GraphObservationNumeric.DurationOrigin)
                            .MaximumSignedBytes);

                    Assert.Equal(
                        13,
                        snapshot.Magnitude(GraphObservationNumeric.DurationCoefficient)
                            .MaximumSignedBytes);

                    Assert.True(snapshot.Work(GraphObservationMetric.PreparedSectionsScanned) >= 128);
                    Assert.True(snapshot.Work(GraphObservationMetric.DurationAgreementChecks) > 0);
                }

                break;
            case Family.DiamondHistory:
            case Family.NoWaitAntichain:
            case Family.CertifiedNativeEnd:
            case Family.UnknownTail:
            case Family.Failure:
            default:
                // WHY: These outcomes use owner-specific assertions or return before terminal-witness checks.
                throw new InvalidOperationException("This family is an owner protocol rather than a terminal proof.");
        }
    }

    internal static void AssertDiamond(
        Scene scene,
        OwnerRun run
    )
    {
        Assert.Equal(0, run.FinalRetained);
        AssertLedger(run.Mode, run.Final);
        AssertOriginals(scene, run.Journey, A(0), A(48));
        Assert.Equal(144, run.Journey.Count);
        Assert.Equal(96, run.Journey.ArrivalUtc.Ticks);
        Assert.Equal(0, run.Journey.FirstDepartureUtc!.Value.Ticks);
        Assert.Equal(0, run.Journey.TotalWaiting.Ticks);

        for (var index = 0; index < 48; index++)
        {
            var offset = 3 * index;
            Assert.Equal(40000 + 4 * index, run.Journey[offset].Edge.Key);
            Assert.Equal(40001 + 4 * index, run.Journey[offset + 1].Edge.Key);
            Assert.Equal(40002 + 4 * index, run.Journey[offset + 2].Edge.Key);
            Assert.Equal(2 * index, run.Journey[offset].DepartureUtc.Ticks);
            Assert.Equal(2 * index, run.Journey[offset].ArrivalUtc.Ticks);
            Assert.Equal(2 * index, run.Journey[offset + 1].DepartureUtc.Ticks);
            Assert.Equal(2 * index + 1, run.Journey[offset + 1].ArrivalUtc.Ticks);
            Assert.Equal(2 * index + 1, run.Journey[offset + 2].DepartureUtc.Ticks);
            Assert.Equal(2 * index + 2, run.Journey[offset + 2].ArrivalUtc.Ticks);
        }

        if (run.Mode is not Mode.UnobservedAll)
        {
            Assert.Equal(GraphJourneyOwnershipBoundary.BeforeOutput, run.BeforeOutputOwnership.Boundary);
            Assert.Equal(193, run.BeforeOutputOwnership.LivePayloads);
            Assert.Equal(144, run.BeforeOutputOwnership.CurrentPayloads);
            Assert.Equal(1, run.BeforeOutputOwnership.InitialPayloads);
            Assert.Equal(48, run.BeforeOutputOwnership.NoncurrentPayloads);
            Assert.Equal(144, run.BeforeOutputOwnership.MaximumParentDepth);
            Assert.Equal(
                193,
                run.BeforeOutput!.Role(GraphRetainedRole.LabelPayload)
                    .Current);

            Assert.Equal(
                0,
                run.BeforeOutput.Role(GraphRetainedRole.TimedOutputStep)
                    .Current);

            Assert.Equal(
                193,
                run.WithOutput!.Role(GraphRetainedRole.LabelPayload)
                    .Current);

            Assert.Equal(
                144,
                run.WithOutput.Role(GraphRetainedRole.TimedOutputStep)
                    .Current);

            Assert.Equal(
                48,
                run.WithOutput.Role(GraphRetainedRole.StateWork)
                    .Current);

            Assert.Equal(
                48,
                run.WithOutput.Role(GraphRetainedRole.AgendaTicket)
                    .Current);
        }
    }

    private static void AssertFailure(
        Scene scene,
        TerminalRun run
    )
    {
        var control = scene.Failure!;
        Assert.Null(run.Result);

        switch (control.Case)
        {
            case FailureCase.Read:
                Assert.Same(control.ReadMarker, run.Error);

                break;
            case FailureCase.ReadAndCleanup:
                var errors = Assert
                    .IsType<AggregateException>(run.Error)
                    .Flatten()
                    .InnerExceptions;

                Assert.Equal(2, errors.Count);
                Assert.Same(control.ReadMarker, errors[0]);
                Assert.Same(control.CleanupMarker, errors[1]);

                break;
            case FailureCase.Cancellation:
                Assert.Equal(
                    control.OperationToken,
                    Assert.IsType<OperationCanceledException>(run.Error, exactMatch: false)
                        .CancellationToken);

                break;
            case FailureCase.TransitionBudget:
                Assert.Null(run.Error);
                var exploration = Assert.IsType<GraphJourneyExploration<string, string, int>>(run.Exploration);
                Assert.False(exploration.IsComplete);
                Assert.Null(exploration.Result);
                Assert.Null(exploration.Incumbent);
                Assert.Equal(GraphStopReason.TransitionLimit, exploration.StopReason);
                Assert.Equal(1, run.Examined);

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scene));
        }
    }

    private static void AssertLayered(
        GraphJourney<string, string, int> journey
    )
    {
        Assert.Equal(33, journey.Count);
        Assert.Equal(0, journey.FirstDepartureUtc!.Value.Ticks);
        Assert.Equal(129, journey.ArrivalUtc.Ticks);
        Assert.Equal(0, journey.InitialDelay.Ticks);
        var column = journey[0].Edge.Key - 10000;
        Assert.InRange(column, 0, 3);
        Assert.Equal(Layer(0, column), journey[0].To.Key);
        Assert.Equal(0, journey[0].DepartureUtc.Ticks);
        Assert.Equal(1, journey[0].ArrivalUtc.Ticks);

        for (var layer = 1; layer < 32; layer++)
        {
            var step = journey[layer];
            var local = step.Edge.Key - 20000 - 16 * (layer - 1);
            Assert.InRange(local, 0, 15);
            Assert.Equal(column, local / 4);
            Assert.Equal(Layer(layer - 1, column), step.From.Key);
            Assert.Equal(4 * layer, step.DepartureUtc.Ticks);
            Assert.Equal(1 + column, step.Duration.Ticks);
            column = local % 4;
            Assert.Equal(Layer(layer, column), step.To.Key);
        }

        Assert.Equal(30000 + column, journey[32].Edge.Key);
        Assert.Equal(Layer(31, column), journey[32].From.Key);
        Assert.Equal(128, journey[32].DepartureUtc.Ticks);
        Assert.Equal(1, journey[32].Duration.Ticks);

        // WHY: Tied routes have different waiting;96 is the all-zero-column sample, not a solver tie-break contract.
    }

    private static void AssertCalendar(
        GraphJourney<string, string, int> journey
    )
    {
        var first = CalendarTestFixtures.Utc(2026, 3, 29, 1, 15)
            .Ticks;

        var second = CalendarTestFixtures.Utc(2026, 10, 25, 1, 15)
            .Ticks;

        Assert.Equal(2, journey.Count);
        Assert.Equal(70000, journey[0].Edge.Key);
        Assert.Equal(70001, journey[1].Edge.Key);
        Assert.Equal(first, journey[0].DepartureUtc.Ticks);
        Assert.Equal(first + 1, journey[0].ArrivalUtc.Ticks);
        Assert.Equal(second, journey[1].DepartureUtc.Ticks);
        Assert.Equal(second + 1, journey.ArrivalUtc.Ticks);
        Assert.Equal(210 * TimeSpan.TicksPerDay + 1, journey.Duration.Ticks);
        Assert.Equal(210 * TimeSpan.TicksPerDay - 1, journey.TotalWaiting.Ticks);
        Assert.Equal(0, journey.InitialDelay.Ticks);
    }
}
