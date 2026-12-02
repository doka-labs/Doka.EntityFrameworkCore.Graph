namespace Doka.Graph.Tests;

public sealed partial class CalendarPatternTests
{
    private static PreparedCalendarRecurrence Rule(
        GraphCalendarPattern pattern,
        DateTime anchor
    ) => CalendarTestFixtures.Prepare(
        CalendarTestFixtures.UtcZone(),
        anchor,
        CalendarTestFixtures.Boundaries(9, 0, 10, 0),
        pattern,
        bounds: new GraphRecurrenceBounds(10, null, null));

    private static DateTime?[] Read(
        CalendarPatternCursor cursor,
        int count
    )
    {
        var result = new DateTime?[count];

        for (var index = 0; index < count; index++)
        {
            if (!cursor.TryReadDate(out result[index]))
            {
                throw new InvalidOperationException("The literal fixture unexpectedly exhausted the local axis.");
            }
        }

        return result;
    }

    private sealed record UnknownPattern : GraphCalendarPattern;
}
