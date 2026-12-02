namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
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
}
