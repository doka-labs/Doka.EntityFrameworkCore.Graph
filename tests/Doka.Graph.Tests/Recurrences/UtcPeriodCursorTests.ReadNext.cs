namespace Doka.Graph.Tests;

public sealed partial class UtcPeriodCursorTests
{
    [Fact]
    public void ReadNext_LateTinyCoverage_JumpsToAbsoluteOccurrenceWithoutPrefixIteration()
    {
        // Arrange
        const long point = 3_000_000_000_000_000_000;
        var rule = GraphRecurrencePreparation.Prepare(GraphRecurrenceTestFixtures.Rule(0, 1, 2));
        using var source = new UtcPeriodCursor(rule, new GraphTickRange(point, point + 1));

        // Act
        var result = source.ReadNext();

        // Assert
        Assert.Equal((Int128)point, result.Start);
        Assert.Equal((Int128)point + 1, result.End);
        Assert.False(source.HasNext);
    }
}
