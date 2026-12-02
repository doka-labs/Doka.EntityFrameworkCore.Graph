namespace Doka.Graph.Tests;

public sealed partial class GraphFailureContractTests
{
    [Fact]
    public void Combine_ExistingReadCleanup_StillAggregatesTheOriginalErrors()
    {
        // Arrange
        var primary = new InvalidOperationException("Read failure.");
        var cleanup = new InvalidOperationException("Read cleanup failure.");

        // Act
        var result = GraphReadCleanup.Combine(primary, cleanup);

        // Assert
        var aggregate = Assert.IsType<AggregateException>(result);
        Assert.Collection(
            aggregate.InnerExceptions,
            value => Assert.Same(primary, value),
            value => Assert.Same(cleanup, value));

        Assert.Null(GraphFailures.Inspect(primary));
    }
}
