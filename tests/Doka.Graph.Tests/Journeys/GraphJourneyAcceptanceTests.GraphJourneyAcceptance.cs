namespace Doka.Graph.Tests;

public sealed partial class GraphJourneyAcceptanceTests
{
    /// <summary>Checks unsupported point samples, explicit FIFO and the non-atomic core part of GA-075N.</summary>
    [Theory]
    [InlineData("GA-030N", "samples", GraphDurationFailureReason.InvalidSection)]
    [InlineData("GA-115N", "fifo", GraphDurationFailureReason.NonFifo)]
    [InlineData("GA-075N", "gap", GraphDurationFailureReason.MissingDuration)]
    [InlineData("GA-075N", "overlap", GraphDurationFailureReason.ConflictingSections)]
    public void GraphJourneyAcceptance_ProfileContractValidation_DoesNotInventInterpolationOrRepairInvalidData(
        string caseId,
        string variant,
        GraphDurationFailureReason expected
    )
    {
        // Arrange
        _output.WriteLine($"Contract {caseId}; profile variant {variant}.");

        // WHY: GA-075N's atomic sequencing and GX-PROFILE-ATOMIC require actual mutation integration separately.
        Func<GraphDurationProfile> operation = variant switch
        {
            "samples" => () => GraphDurationProfile.Create(
                [new SamplePoints(new GraphTimeWindow(Utc(0), Utc(20)), [(0, 10), (20, 20)])]),
            "fifo" => () => GraphDurationProfile.Create(
                [
                    new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(10)), TimeSpan.FromTicks(20)),
                    new GraphDurationSection.Constant(new GraphTimeWindow(Utc(10), Utc(30)), TimeSpan.FromTicks(1)),
                ],
                requireFifo: true),
            "gap" => () => GraphDurationProfile
                .Create(
                    [new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(10)), TimeSpan.FromTicks(1))])
                .RequireCoverage(GraphWindowSet.Create([new GraphTimeWindow(Utc(0), Utc(20))])),
            _ => () => GraphDurationProfile.Create(
            [
                new GraphDurationSection.Constant(new GraphTimeWindow(Utc(0), Utc(10)), TimeSpan.FromTicks(1)),
                new GraphDurationSection.Constant(new GraphTimeWindow(Utc(5), Utc(15)), TimeSpan.FromTicks(2)),
            ]),
        };

        // Act
        var error = Record.Exception(operation);

        // Assert
        Assert.Equal(
            expected,
            Assert.IsType<GraphDurationException>(error)
                .DurationReason);
    }
}
