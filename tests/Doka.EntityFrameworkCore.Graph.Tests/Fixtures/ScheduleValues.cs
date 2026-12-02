namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed record ScheduleValues(
    string TimeZoneId,
    DayOfWeek Day,
    TimeSpan Start,
    TimeSpan End
);
