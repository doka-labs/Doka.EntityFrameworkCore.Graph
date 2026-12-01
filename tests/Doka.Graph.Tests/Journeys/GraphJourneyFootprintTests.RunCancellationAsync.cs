namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyFootprintTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task RunCancellationAsync_FailurePaths_PreserveIdentityAndReleaseEveryRealOwner(
        int variant
    )
    {
        // Arrange
        var failure = (GraphJourneyFootprintFixtures.FailureCase)variant;
        using var reference = GraphJourneyFootprintFixtures.FailurePaths(
            failure,
            TestContext.Current.CancellationToken);

        using var reduced = GraphJourneyFootprintFixtures.FailurePaths(failure, TestContext.Current.CancellationToken);
        using var unobserved = GraphJourneyFootprintFixtures.FailurePaths(
            failure,
            TestContext.Current.CancellationToken);

        GraphJourneyFootprintFixtures.Scene[] scenes = [reference, reduced, unobserved];
        var runs = new GraphJourneyFootprintFixtures.TerminalRun[3];
        var gates = new GraphExecutionObservations.Snapshot?[3];
        var gateReached = new bool[3];

        // Act
        for (var index = 0; index < scenes.Length; index++)
        {
            var mode = (GraphJourneyFootprintFixtures.Mode)index;

            if (failure is GraphJourneyFootprintFixtures.FailureCase.Cancellation)
            {
                var captured = await RunCancellationAsync(scenes[index], mode, TestContext.Current.CancellationToken);
                runs[index] = captured.Run;
                gates[index] = captured.Gate;
                gateReached[index] = captured.Reached;
            }
            else
            {
                runs[index] = await GraphJourneyFootprintFixtures.RunAsync(
                    scenes[index],
                    mode,
                    TestContext.Current.CancellationToken);
            }
        }

        // Assert
        for (var index = 0; index < scenes.Length; index++)
        {
            WriteTerminal("FP07-" + failure, scenes[index], runs[index], gates[index]);
            GraphJourneyFootprintFixtures.AssertTerminal(scenes[index], runs[index]);
            AssertEquivalent(runs[0], runs[index]);

            if (failure is GraphJourneyFootprintFixtures.FailureCase.Cancellation)
            {
                Assert.True(gateReached[index]);

                if (index < 2)
                {
                    Assert.NotNull(gates[index]);
                    Assert.True(gates[index]!.IsValid);
                    Assert.Equal(
                        1,
                        gates[index]!.Role(GraphRetainedRole.CutRow)
                            .Current);
                }
                else
                {
                    Assert.Null(gates[index]);
                }
            }
        }
    }
}
