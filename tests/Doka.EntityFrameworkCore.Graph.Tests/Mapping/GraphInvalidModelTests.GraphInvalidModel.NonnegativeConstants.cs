namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphInvalidModelTests
{
    /// <summary>Rejects each nonnegative contribution contract at its own declaration boundary.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GraphInvalidModel_NonnegativeConstants_RejectNegativeValues(
        bool duration
    )
    {
        // Arrange
        var model = new ModelBuilder();
        Action declare = duration
            ? () => model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge.Durations(
                new GraphDurations("negative"),
                value => value.Constant(TimeSpan.FromTicks(-1)))))
            : () => model.HasGraph<BasicGraph>(graph => graph.Edges<BasicEdge>(edge => edge.Costs(
                GraphCosts.Int64("negative"),
                value => value.Constant(-1))));

        // Act
        var failure = Record.Exception(declare);

        // Assert
        if (duration)
        {
            Assert.Equal(
                GraphDurationFailureReason.NegativeDuration,
                Assert.IsType<GraphDurationException>(failure)
                    .DurationReason);
        }
        else
        {
            Assert.Equal(
                GraphCostFailureReason.NegativeValue,
                Assert.IsType<GraphCostContractException>(failure)
                    .CostReason);
        }
    }
}
