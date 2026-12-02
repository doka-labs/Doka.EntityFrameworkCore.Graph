namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInvalidModelTests
{
    /// <summary>Rejected declarations leave the same builder able to publish signed costs.</summary>
    [Fact]
    public void HasGraph_RejectedNonnegativeDeclarations_DoNotPoisonSignedCosts()
    {
        // Arrange
        var model = new ModelBuilder();

        // Act
        // WHY: Both rejected declarations precede success to exercise recovery of the same declaration owner.
        var costFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph =>
            graph.Edges<BasicEdge>(edge => edge.Costs(GraphCosts.Int64("negative"), cost => cost.Constant(-1)))));

        var durationFailure = Record.Exception(() => model.HasGraph<BasicGraph>(graph =>
            graph.Edges<BasicEdge>(edge => edge.Durations(
                new GraphDurations("negative"),
                duration => duration.Constant(TimeSpan.FromTicks(-1))))));

        var signed = model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge
            .Costs(GraphCosts.SignedInt64("signed-long"), cost => cost.Constant(-1))
            .Costs(GraphCosts.SignedDecimal("signed-decimal"), cost => cost.Constant(-0.5m))));

        // Assert
        Assert.Equal(
            GraphCostFailureReason.NegativeValue,
            Assert.IsType<GraphCostContractException>(costFailure)
                .CostReason);

        Assert.Equal(
            GraphDurationFailureReason.NegativeDuration,
            Assert.IsType<GraphDurationException>(durationFailure)
                .DurationReason);

        Assert.Same(model, signed);
    }
}
