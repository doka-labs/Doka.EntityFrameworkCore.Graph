namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyContinuationTests
{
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
        var execution = RebuildExecution(mode, clock, operation.Token);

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

        // WHY: The temporal state is released before the final ownership ledger is checked.
        // ReSharper disable once DisposeOnUsingVariable
        state.Dispose();

        // Assert
        AssertFloorFailure(
            mode,
            error,
            failedMinimum,
            failedActivePriority,
            before,
            failedRetained,
            operation.Token);

        if (mode != 2)
        {
            AssertRebuiltOrder(rebuiltActivePriority, [boundaryFast, fast, slow, boundarySlow], observedOrder);
        }

        Assert.Equal(0, execution.RetainedRecords);
        AssertDisposedOnce([active, slow, fast, boundarySlow, boundaryFast]);
    }

    private static GraphExecutionScope RebuildExecution(
        int mode,
        RebuildClock clock,
        CancellationToken cancellationToken
    ) => new(
        new GraphQueryOptions
        {
            MaxRetainedSearchStates = 128,
            MaxElapsedTime = mode == 2
                ? TimeSpan.FromDays(1)
                : null,
        },
        clock,
        observations: null,
        cancellationToken: cancellationToken);

    private static void AssertFloorFailure(
        int mode,
        Exception? error,
        GraphJourneyPriority? failedMinimum,
        GraphJourneyPriority failedActivePriority,
        long? before,
        long? failedRetained,
        CancellationToken operationToken
    )
    {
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
                    operationToken,
                    Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                        .CancellationToken);
            }
        }
    }

    private static void AssertRebuiltOrder(
        GraphJourneyPriority rebuiltActivePriority,
        AgendaProbeWork[] expectedOrder,
        (GraphJourneyWork<string, int>? Work, BigInteger Primary)[] observedOrder
    )
    {
        Assert.Equal(new GraphJourneyPriority(10, 0), rebuiltActivePriority);

        // WHY: Pair the captured pops and priorities with their independently declared expected ordinal.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < expectedOrder.Length; index++)
        {
            Assert.Same(expectedOrder[index], observedOrder[index].Work);
            Assert.Equal(10, observedOrder[index].Primary);
        }
    }

    private static void AssertDisposedOnce(
        AgendaProbeWork[] works
    )
    {
        foreach (var work in works)
        {
            Assert.Equal(1, work.DisposalCount);
        }
    }
}
