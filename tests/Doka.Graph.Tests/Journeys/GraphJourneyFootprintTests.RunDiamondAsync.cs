namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyFootprintTests
{
    [Fact]
    public async Task RunDiamondAsync_ForcedDiamondHistory_RetainsNoncurrentParentsAndOriginalWitness()
    {
        // Arrange
        using var reference = GraphJourneyFootprintFixtures.DiamondHistory();
        using var reduced = GraphJourneyFootprintFixtures.DiamondHistory();
        using var unobserved = GraphJourneyFootprintFixtures.DiamondHistory();
        GraphJourneyFootprintFixtures.Scene[] scenes = [reference, reduced, unobserved];
        var runs = new GraphJourneyFootprintFixtures.OwnerRun[3];
        var io = new GraphJourneyFootprintFixtures.RecorderReport[3];

        // Act
        for (var index = 0; index < runs.Length; index++)
        {
            runs[index] = await GraphJourneyFootprintFixtures.RunDiamondAsync(
                scenes[index],
                (GraphJourneyFootprintFixtures.Mode)index,
                TestContext.Current.CancellationToken);

            io[index] = scenes[index]
                .Recorder
                .Capture();
        }

        // Assert
        for (var index = 0; index < runs.Length; index++)
        {
            var run = runs[index];
            Write(
                _output,
                new Report(
                    "FP02",
                    run.Mode.ToString(),
                    "owner-lifetime-valid-nonoptimal",
                    scenes[index].Input,
                    run.Diagnostics,
                    io[index],
                    run.FinalRetained,
                    null,
                    run.Final?.ObservedPeak,
                    new
                    {
                        witness = WitnessData(run.Journey),
                        optimalityClaim = false,
                        fullTerminalOrSourceIoScope = false,
                    },
                    new Stages(run.BeforeOutput, run.WithOutput, null)));

            GraphJourneyFootprintFixtures.AssertDiamond(scenes[index], run);
            Assert.True(io[index].IsValid);
            Assert.Equal(0, io[index].DroppedCalls);
            Assert.Empty(
                io[index]
                    .Calls
                    .ToArray());

            foreach (var source in io[index].Sources)
            {
                Assert.Equal(0, source.Opens);
                Assert.Equal(0, source.LiveCursors);
            }

            Assert.Equal(runs[0].Journey.ArrivalUtc, run.Journey.ArrivalUtc);
            Assert.Equal(runs[0].Journey.Count, run.Journey.Count);
        }
    }
}
