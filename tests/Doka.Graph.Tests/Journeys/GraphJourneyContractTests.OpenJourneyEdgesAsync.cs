namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContractTests
{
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
}
