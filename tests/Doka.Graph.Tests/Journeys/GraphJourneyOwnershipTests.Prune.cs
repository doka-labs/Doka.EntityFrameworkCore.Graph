namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyOwnershipTests
{
    [Fact]
    public async Task Prune_Dominance_RetiresMapAndIndexOwnersWithoutErasingALiveChildOrBanningAnImprovedPrefix()
    {
        // Arrange
        var request = new GraphJourneyRequest(
            Utc(0),
            GraphJourneyStartMode.Exact,
            GraphJourneyWaitMode.Allowed,
            GraphJourneyObjective.EarliestArrival,
            maximumTotalWait: TimeSpan.FromTicks(5));

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            timeProvider: null,
            observations: null,
            cancellationToken: TestContext.Current.CancellationToken);

        var state = new GraphJourneyStateStore<string, int>(
            execution,
            StringComparer.Ordinal,
            request,
            GraphJourneyReduction.R1,
            false,
            new GraphJourneyDiagnostics());

        var agenda = new GraphJourneyAgenda<string, int>(execution);
        var root = state.Initial(Node("S"));
        var first = Add(state, root, "X", 11, 0, 1);
        var middle = Add(state, first, "Z", 12, 1, 1);
        var old = Add(state, middle, "V", 13, 4, 10);
        var child = Add(state, old, "T", 14, 10, 11);
        var other = Add(state, root, "Y", 15, 0, 5);
        var otherMiddle = Add(state, other, "U", 16, 5, 5);
        var winner = Add(state, otherMiddle, "V", 17, 5, 10);
        var work = new OwnedWork(execution, state, winner, new GraphJourneyPriority(10, 3));
        agenda.Add(work);
        state.CaptureRelease(root, null);
        state.CaptureRelease(first, null);
        state.CaptureRelease(middle, null);
        state.CaptureRelease(old, null);
        state.CaptureRelease(other, null);
        state.CaptureRelease(otherMiddle, null);
        state.CaptureRelease(winner, null);
        var before = execution.RetainedRecords;
        var graph = new JourneyOracleGraph(
            [
                new JourneyOracleNode("S"), new JourneyOracleNode("X"), new JourneyOracleNode("Z"),
                new JourneyOracleNode("V"), new JourneyOracleNode("T"),
                new JourneyOracleNode("Y"), new JourneyOracleNode("U"),
            ],
            [
                Original(11, "S", "X", 0, 1), Original(12, "X", "Z", 1, 1),
                Original(13, "Z", "V", 4, 10), Original(14, "V", "T", 10, 11),
                Original(15, "S", "Y", 0, 5), Original(16, "Y", "U", 5, 5),
                Original(17, "U", "V", 5, 10), Original(22, "X", "V", 4, 10),
            ]);

        // Act
        state.Prune(winner);
        var after = execution.RetainedRecords;
        var childParent = state.Parent(child);
        var oldOriginal = state.Borrow(childParent)
            .Edge;

        var improved = Add(state, first, "V", 22, 4, 10);
        var improvedWork = new OwnedWork(execution, state, improved, new GraphJourneyPriority(10, 2));
        agenda.Add(improvedWork);
        state.Prune(improved);
        var oldCurrent = state.IsCurrent(old);
        var improvedCurrent = state.IsCurrent(improved);
        var winnerCurrent = state.IsCurrent(winner);
        var path = GraphJourneyReconstruction.Create(
            new GraphReference<string>("fixture"),
            state,
            child,
            Utc(0),
            execution);

        state.CaptureRelease(improved, null);
        state.CaptureRelease(child, null);
        await agenda.DisposeAsync();
        state.Dispose();
        execution.Release(path.Count);

        // Assert
        Assert.Equal(before - 2, after);
        Assert.Equal(old, childParent);
        Assert.Equal(13, oldOriginal);
        Assert.False(oldCurrent);
        Assert.True(improvedCurrent);
        Assert.True(winnerCurrent);
        Assert.Equal(4, path.Count);
        Assert.Equal(13, path[2].Edge.Key);
        GraphJourneyWitnessOracle.AssertValid(graph, "S", "T", request, path);
        Assert.Equal(0, execution.RetainedRecords);
    }
}
