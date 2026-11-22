namespace Doka.Graph.Tests;

public sealed class GraphRecurrenceUnionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoveNext_OutputAdapters_ShareOverlapAndAdjacencyUnionWithoutLosingTheirBoundaryContract(
        bool finite
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 3 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new ProbeRecurrenceRanges(
            new GraphRecurrenceSegment(-3, 2),
            new GraphRecurrenceSegment(1, 5),
            new GraphRecurrenceSegment(5, 8),
            new GraphRecurrenceSegment(9, 15));

        var ranges = new GraphRecurrenceUnion(source, new GraphTickRange(0, 10), execution, finite);
        var output = new List<(Int128? Start, Int128? End)>();
        var role = finite
            ? GraphRetainedRole.Unclassified
            : GraphRetainedRole.AvailabilityWorkingRow;

        // Act
        while (ranges.MoveNext(TestContext.Current.CancellationToken))
        {
            var selected = ranges.TakeCurrent();
            output.Add((selected.Start, selected.End));
            execution.Release(1, role);
        }

        var failure = ranges.Dispose(null);

        // Assert
        Assert.Null(failure);
        Assert.Equal(
            new (Int128?, Int128?)[]
            {
                (finite
                    ? 0
                    : -3, 8),
                (9, finite
                    ? 10
                    : 15),
            },
            output);

        Assert.Equal(4, source.ReadCalls);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoveNext_SourceFailure_ReleasesReservedLookaheadAndKeepsTheOriginalFailure(
        bool finite
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var expected = new InvalidOperationException("Injected selected-source failure.");
        var source = new ProbeRecurrenceRanges(new GraphRecurrenceSegment(0, 1))
        {
            BeforeRead = () => throw expected,
        };

        var ranges = new GraphRecurrenceUnion(source, new GraphTickRange(0, 10), execution, finite);

        // Act
        var failure = Record.Exception(() => ranges.MoveNext(TestContext.Current.CancellationToken));
        var completed = ranges.Dispose(failure);

        // Assert
        Assert.Same(expected, failure);
        Assert.Same(expected, completed);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoveNext_SourceOrderViolation_CannotPublishAFalseCanonicalUnion(
        bool finite
    )
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new ProbeRecurrenceRanges(
            new GraphRecurrenceSegment(4, 6),
            new GraphRecurrenceSegment(2, 5));

        var ranges = new GraphRecurrenceUnion(source, new GraphTickRange(0, 10), execution, finite);

        // Act
        var failure = Record.Exception(() => ranges.MoveNext(TestContext.Current.CancellationToken));
        var completed = ranges.Dispose(failure);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Same(failure, completed);
        Assert.Equal(2, source.ReadCalls);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void MoveNext_Finite_UnionStopsWithoutReadingBeyondItsProvenCoverage()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new ProbeRecurrenceRanges(
            new GraphRecurrenceSegment(null, null),
            new GraphRecurrenceSegment(20, 30));

        var ranges = new GraphRecurrenceUnion(source, new GraphTickRange(0, 10), execution, finite: true);

        // Act
        var available = ranges.MoveNext(TestContext.Current.CancellationToken);
        var selected = ranges.TakeCurrent();
        execution.Release(1);
        var more = ranges.MoveNext(TestContext.Current.CancellationToken);
        var failure = ranges.Dispose(null);

        // Assert
        Assert.True(available);
        Assert.Equal((Int128)0, selected.Start);
        Assert.Equal((Int128)10, selected.End);
        Assert.False(more);
        Assert.Null(failure);
        Assert.Equal(1, source.ReadCalls);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }

    [Fact]
    public void MoveNext_True_UnionPreservesInfiniteEndpointsWithoutReplacingThemWithDemandBounds()
    {
        // Arrange
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 2 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var source = new ProbeRecurrenceRanges(
            new GraphRecurrenceSegment(null, 2),
            new GraphRecurrenceSegment(2, null));

        var ranges = new GraphRecurrenceUnion(source, new GraphTickRange(0, 10), execution, finite: false);

        // Act
        var available = ranges.MoveNext(TestContext.Current.CancellationToken);
        var selected = ranges.TakeCurrent();
        execution.Release(1, GraphRetainedRole.AvailabilityWorkingRow);
        var failure = ranges.Dispose(null);

        // Assert
        Assert.True(available);
        Assert.Null(selected.Start);
        Assert.Null(selected.End);
        Assert.Null(failure);
        Assert.Equal(2, source.ReadCalls);
        Assert.Equal(1, source.DisposeCalls);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
