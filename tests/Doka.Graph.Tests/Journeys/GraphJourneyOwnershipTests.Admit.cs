namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
    [Fact]
    public async Task Admit_DetachedWide_WorkKeepsItsOriginalFunctionPhaseAndLiveParentAcrossLaterPieceValues()
    {
        // Arrange
        var k = (BigInteger)DateTime.MaxValue.Ticks + 1;
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 1,
                MaxRetainedSearchStates = 128,
            },
            TestContext.Current.CancellationToken);

        var request = Request();
        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            request,
            GraphJourneyReduction.None,
            false,
            new GraphJourneyDiagnostics());

        var root = state.Initial(Node("S"));
        var bounds = new GraphJourneyRangeObligations(execution);
        var source = new JourneyLiteralAvailability([new GraphJourneyTemporalRange(0, k + 1)]);
        var family = new GraphJourneyBoundaryFamily(
            new GraphJourneyTickInterval(0, 0),
            new GraphDurationContribution(default, new GraphDurationFunction(1, 1, 1), 1 - k),
            null,
            false);

        var arc = DirectedTargetArc();

        var agenda = new GraphJourneyAgenda<string, int>(execution);
        string? actualParent = null;

        // Act
        var admitted = GraphArcRules.Admit(
            new GraphRules(GraphKind.Directed),
            StringComparer.Ordinal,
            "S",
            GraphTraversalDirection.Forward,
            in arc,
            execution);

        var work = new GraphJourneyWideWork<string, int>(
            execution,
            state,
            root,
            new GraphJourneyPriority(k, 1),
            in family,
            request,
            source,
            bounds,
            new GraphJourneyDiagnostics(),
            true);

        agenda.Add(work);
        GraphReadCleanup.Throw(state.CaptureRelease(root, null));
        family = new GraphJourneyBoundaryFamily(
            new GraphJourneyTickInterval(1, 1),
            new GraphDurationContribution(default, new GraphDurationFunction(0, 0, 1), 999),
            null,
            false);

        while (agenda.Pop() is { } active)
        {
            var more = await work.ReadAsync(TestContext.Current.CancellationToken);
            actualParent = state.Borrow(active.Parent)
                .Node.Inspection.CanonicalKey;

            if (more)
            {
                agenda.Requeue();
            }
            else
            {
                await agenda.CompleteAsync();
            }
        }

        var minimum = bounds.Minimum;
        await agenda.DisposeAsync();
        bounds.Dispose();
        state.Dispose();

        // Assert
        Assert.True(admitted);
        Assert.Equal("S", actualParent);
        Assert.Equal(999, family.Duration.OriginShift);
        Assert.Equal(new GraphJourneyPriority(k, 1), minimum);
        Assert.Equal(1, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, source.LiveCursors);
    }

    private static GraphArc<string, int> DirectedTargetArc() => new(
        "T",
        11,
        EdgeKind.Directed,
        false,
        true,
        true,
        false);
}
