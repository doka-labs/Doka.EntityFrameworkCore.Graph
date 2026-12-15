namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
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
        var result =
            await new GraphJourneyTraversal<string, string, int>(source, reductions: GraphJourneyReduction.None)
                .ExecuteAsync(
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
}
