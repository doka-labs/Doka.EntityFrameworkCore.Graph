namespace Doka.Graph.Tests;

public sealed partial class CalendarCountTests
{
    [Fact]
    public async Task DrainAsync_Rc017IndependentRules_KeepIndependentCountPrefixes()
    {
        // Arrange
        var zone = CalendarTestFixtures.UtcZone();
        var first = CalendarTestFixtures.Prepare(
            zone,
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(9, 0, 11, 0),
            bounds: new GraphRecurrenceBounds(1, null, null));

        var second = CalendarTestFixtures.Prepare(
            zone,
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Boundaries(10, 0, 12, 0),
            bounds: new GraphRecurrenceBounds(1, null, null));

        var request = CalendarTestFixtures.Range(
            CalendarTestFixtures.Utc(2026, 1, 1),
            CalendarTestFixtures.Utc(2026, 1, 4));

        // Act
        var firstResult = await CalendarTestFixtures.DrainAsync(
            first,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        var secondResult = await CalendarTestFixtures.DrainAsync(
            second,
            request,
            cuts: null,
            batchSize: 1,
            cancellationToken: TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 1, 9),
                CalendarTestFixtures.Utc(2026, 1, 1, 11)),
            Assert.Single(firstResult.Ranges));

        Assert.Equal(
            CalendarTestFixtures.Range(
                CalendarTestFixtures.Utc(2026, 1, 1, 10),
                CalendarTestFixtures.Utc(2026, 1, 1, 12)),
            Assert.Single(secondResult.Ranges));
    }
}
