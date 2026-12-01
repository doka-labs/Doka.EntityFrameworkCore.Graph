namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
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
}
