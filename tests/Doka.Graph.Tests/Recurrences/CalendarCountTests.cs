namespace Doka.Graph.Tests;

public sealed partial class CalendarCountTests
{
    private static PreparedCalendarRecurrence Monthly(
        GraphMissingDay policy
    ) => CalendarTestFixtures.Prepare(
        CalendarTestFixtures.UtcZone(),
        CalendarTestFixtures.Utc(2026, 1, 1),
        CalendarTestFixtures.Boundaries(9, 0, 10, 0),
        new GraphCalendarPattern.Monthly(1, 31, policy),
        bounds: new GraphRecurrenceBounds(3, null, null));

    private static CalendarZoneSnapshot MixedPartnerZone(
        DateTime day
    )
    {
        var marker0 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var marker1 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddMilliseconds(1), 1, 1);
        TimeZoneInfo.AdjustmentRule[] rules =
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue,
                day.AddTicks(20),
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(90)),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                day.AddTicks(21),
                day.AddTicks(25),
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(85)),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                day.AddTicks(26),
                day.AddTicks(34),
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(70)),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                day.AddTicks(35),
                DateTime.MaxValue.Date,
                TimeSpan.Zero,
                marker0,
                marker1,
                TimeSpan.FromTicks(100)),
        ];

        // WHY: Literal UTC labels make local tick100 invert to {10,30} and local tick110
        // invert to {20,25}. Corresponding pairs select one positive and one reversed window.
        return CalendarZonePreparation.Capture(
            TimeZoneInfo.CreateCustomTimeZone(
                "CalendarMixedPartners",
                TimeSpan.Zero,
                "CalendarMixedPartners",
                "Standard",
                "Daylight",
                rules));
    }
}
