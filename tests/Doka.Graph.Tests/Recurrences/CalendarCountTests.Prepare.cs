namespace Doka.Graph.Tests;

public sealed partial class CalendarCountTests
{
    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(null)]
    public void Prepare_Rc013Count_IsPositiveWhenSetAndOptionalOtherwise(
        long? count
    )
    {
        // Arrange
        var bounds = new GraphRecurrenceBounds(count, null, null);

        // Act
        var failure = Record.Exception(() => CalendarTestFixtures.Prepare(
            CalendarTestFixtures.UtcZone(),
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 10, 0),
            bounds: bounds));

        // Assert
        if (count is null)
        {
            Assert.Null(failure);
        }
        else
        {
            Assert.Equal(
                GraphRecurrenceFailureReason.InvalidOccurrenceCount,
                Assert.IsType<GraphRecurrenceException>(failure)
                    .Reason);
        }
    }
}
