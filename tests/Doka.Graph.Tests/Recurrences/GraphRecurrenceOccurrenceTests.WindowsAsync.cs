namespace Doka.Graph.Tests;

public sealed partial class GraphRecurrenceOccurrenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WindowsAsync_TrueAvailability_RetainsFiniteKSeparatelyFromInfinity(
        bool infinite
    )
    {
        // Arrange
        var maximum = DateTime.MaxValue.Ticks;
        var rule = infinite
            ? GraphDurationContributionTests.Rule(null, null, 1, 1)
            : GraphDurationContributionTests.Rule(maximum - 1, maximum, 1, 2);

        var source = new GraphRecurrenceAvailabilitySource(rule);

        // Act
        var rows = await DurationContributionFixture.WindowsAsync(
            source,
            new GraphTickRange(maximum, maximum + 1),
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            infinite
                ? null
                : new BigInteger(maximum + 1),
            Assert.Single(rows)
                .EndExclusive);

        Assert.Equal(infinite, source.IsUnbounded);
    }
}
