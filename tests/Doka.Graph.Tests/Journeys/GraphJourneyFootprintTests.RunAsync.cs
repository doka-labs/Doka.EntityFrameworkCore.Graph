namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyFootprintTests
{
    [Fact]
    public async Task RunAsync_WideRawMetadataAndTailProofs_KeepExactRangeOutcomes()
    {
        // Arrange
        var scenes = new GraphJourneyFootprintFixtures.Scene[9];

        for (var variant = 0; variant < 3; variant++)
        {
            for (var mode = 0; mode < 3; mode++)
            {
                scenes[variant * 3 + mode] = GraphJourneyFootprintFixtures.WideOrTail(variant);
            }
        }

        var runs = new GraphJourneyFootprintFixtures.TerminalRun[9];

        // Act
        for (var index = 0; index < scenes.Length; index++)
        {
            runs[index] = await GraphJourneyFootprintFixtures.RunAsync(
                scenes[index],
                (GraphJourneyFootprintFixtures.Mode)(index % 3),
                TestContext.Current.CancellationToken);
        }

        // Assert
        for (var variant = 0; variant < 3; variant++)
        {
            for (var mode = 0; mode < 3; mode++)
            {
                var index = variant * 3 + mode;
                WriteTerminal("FP06-" + variant.ToString(CultureInfo.InvariantCulture), scenes[index], runs[index]);
                GraphJourneyFootprintFixtures.AssertTerminal(scenes[index], runs[index]);
                AssertEquivalent(runs[variant * 3], runs[index]);

                if (variant > 0
                    && mode < 2)
                {
                    var ownership = runs[index].Diagnostics.LastOwnership;
                    Assert.Equal(GraphJourneyOwnershipBoundary.BeforeCleanup, ownership.Boundary);
                    Assert.Equal(0, ownership.LivePayloads);
                    Assert.Equal(0, ownership.PendingPayloads);
                    Assert.True(ownership.UsedSlots > 0);
                    var serialized = JsonSerializer.SerializeToElement(OwnershipData(ownership));
                    Assert.Equal(
                        "BeforeCleanup",
                        serialized
                            .GetProperty("boundary")
                            .GetString());

                    Assert.Equal(
                        ownership.FreeSlots,
                        serialized
                            .GetProperty("FreeSlots")
                            .GetInt32());

                    Assert.Equal(
                        ownership.UsedSlots,
                        serialized
                            .GetProperty("UsedSlots")
                            .GetInt32());
                }
            }
        }

        Assert.Equal(128, scenes[0].Input.RawDurationRows);
        Assert.Equal(1, scenes[0].Input.LiteralAvailabilityRows);
    }
}
