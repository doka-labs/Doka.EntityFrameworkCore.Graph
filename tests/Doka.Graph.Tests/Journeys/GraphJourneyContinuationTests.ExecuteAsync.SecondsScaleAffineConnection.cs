namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContinuationTests
{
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
}
