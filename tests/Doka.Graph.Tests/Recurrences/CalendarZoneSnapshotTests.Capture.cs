namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneSnapshotTests
{
    [Theory]
    [InlineData(30, 1, 0)]
    [InlineData(-30, -1, 2)]
    public void Capture_Capture_PreservesRawUtcTicksKindsAndNonhourSignedDeltas(
        int daylightMinutes,
        long deltaTicks,
        int baseHours
    )
    {
        // Arrange
        var boundary = new DateTime(
            2026,
            3,
            29,
            2,
            15,
            0,
            DateTimeKind.Utc).AddTicks(1234);

        var basis = TimeSpan.FromHours(baseHours);
        var (zone, _) = Custom(boundary, basis, TimeSpan.FromMinutes(daylightMinutes), deltaTicks);
        long[] expectedOffsets =
        [
            basis.Ticks, basis.Ticks + deltaTicks,
            basis.Ticks
            + deltaTicks
            + TimeSpan.FromMinutes(daylightMinutes)
                .Ticks,
        ];

        Array.Sort(expectedOffsets);

        // Act
        var snapshot = CalendarZonePreparation.Capture(zone);

        // Assert
        Assert.NotSame(zone, snapshot.Zone);
        Assert.Equal(zone.Id, snapshot.Id);
        Assert.Equal(basis.Ticks, snapshot.BaseOffsetTicks);
        Assert.Equal(2, snapshot.Rules.Length);
        Assert.Equal(DateTimeKind.Unspecified, snapshot.Rules[0].DateStart.Kind);
        Assert.Equal(boundary.AddTicks(-1), snapshot.Rules[0].DateEnd);
        Assert.Equal(DateTimeKind.Utc, snapshot.Rules[0].DateEnd.Kind);
        Assert.Equal(boundary, snapshot.Rules[1].DateStart);
        Assert.Equal(DateTimeKind.Utc, snapshot.Rules[1].DateStart.Kind);
        Assert.Equal(DateTimeKind.Unspecified, snapshot.Rules[1].DateEnd.Kind);
        Assert.Equal(
            TimeSpan.FromMinutes(daylightMinutes)
                .Ticks,
            snapshot.Rules[1].DaylightDeltaTicks);

        Assert.Equal(deltaTicks, snapshot.Rules[1].BaseUtcOffsetDeltaTicks);
        Assert.Equal(expectedOffsets, snapshot.Offsets.ToArray());
        Assert.Equal(expectedOffsets[0], snapshot.MinimumOffsetTicks);
        Assert.Equal(expectedOffsets[2], snapshot.MaximumOffsetTicks);
        Assert.Equal(
            new CalendarZoneTransition(2 * TimeSpan.TicksPerHour, 3, 1, 29, DayOfWeek.Sunday, true),
            snapshot.Rules[1].DaylightTransitionStart);
    }

    [Fact]
    public void Capture_EqualPublicRules_CanConcealDifferentRawActivationTicksAndUtcMaps()
    {
        // Arrange
        var firstPosition = new DateTime(
            2026,
            3,
            29,
            2,
            15,
            0,
            DateTimeKind.Utc).AddTicks(1234);

        var secondPosition = firstPosition.AddMinutes(5);
        var first = HiddenIsland(firstPosition);
        var second = HiddenIsland(secondPosition);
        var firstPublic = first.GetAdjustmentRules();
        var secondPublic = second.GetAdjustmentRules();

        // Act
        var firstSnapshot = CalendarZonePreparation.Capture(first);
        var secondSnapshot = CalendarZonePreparation.Capture(second);

        // Assert
        Assert.Equal(firstPublic, secondPublic);
        Assert.Equal(firstPosition.AddTicks(2), firstSnapshot.Rules[3].DateStart);
        Assert.Equal(secondPosition.AddTicks(2), secondSnapshot.Rules[3].DateStart);
        Assert.NotEqual(firstSnapshot.Rules[3].DateStart, secondSnapshot.Rules[3].DateStart);
        Assert.Equal(TimeSpan.FromMinutes(30), first.GetUtcOffset(firstPosition.AddTicks(2)));
        Assert.Equal(TimeSpan.Zero, second.GetUtcOffset(firstPosition.AddTicks(2)));
    }

    [Theory]
    [InlineData(24, -23)]
    [InlineData(-24, 14)]
    public void Capture_CompleteCoefficientSet_DoesNotImposeUniversalFourteenHourLimit(
        int standardHours,
        int daylightHours
    )
    {
        // Arrange
        var boundary = new DateTime(
            2026,
            3,
            29,
            2,
            15,
            0,
            DateTimeKind.Utc).AddTicks(1234);

        var (zone, _) = Custom(
            boundary,
            TimeSpan.Zero,
            TimeSpan.FromHours(daylightHours),
            TimeSpan.FromHours(standardHours)
                .Ticks);

        // Act
        var snapshot = CalendarZonePreparation.Capture(zone);

        // Assert
        Assert.Contains(
            TimeSpan.FromHours(standardHours)
                .Ticks,
            snapshot.Offsets.ToArray());

        Assert.Contains(
            TimeSpan.FromHours(standardHours + daylightHours)
                .Ticks,
            snapshot.Offsets.ToArray());
    }

    [Fact]
    public void Capture_Capture_PreservesFloatingWeekFiveAndMillisecondClock()
    {
        // Arrange
        var start = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
            new DateTime(1, 1, 1, 2, 0, 0).AddMilliseconds(123),
            3,
            5,
            DayOfWeek.Sunday);

        var end = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(
            new DateTime(1, 1, 1, 3, 0, 0),
            10,
            5,
            DayOfWeek.Sunday);

        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2026, 1, 1),
            new DateTime(2026, 12, 31),
            TimeSpan.FromHours(1),
            start,
            end);

        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Floating",
            TimeSpan.Zero,
            "Floating",
            "Standard",
            "Daylight",
            [rule]);

        // Act
        var snapshot = CalendarZonePreparation.Capture(zone);

        // Assert
        Assert.Equal(
            new CalendarZoneTransition(
                2 * TimeSpan.TicksPerHour + 123 * TimeSpan.TicksPerMillisecond,
                3,
                5,
                1,
                DayOfWeek.Sunday,
                false),
            snapshot.Rules[0].DaylightTransitionStart);
    }

    [Theory]
    [InlineData("Europe/Berlin")]
    [InlineData("Pacific/Apia")]
    [InlineData("Australia/Lord_Howe")]
    [InlineData("Asia/Kathmandu")]
    public void Capture_Capture_RetainsNamedZoneRawRulesAndNoTransitionFlags(
        string zoneId
    )
    {
        // Arrange
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);

        // Act
        var snapshot = CalendarZonePreparation.Capture(zoneId);

        // Assert
        Assert.Equal(zone.Id, snapshot.Id);
        Assert.NotEmpty(snapshot.Rules.ToArray());

        if (!OperatingSystem.IsWindows())
        {
            // WHY: Unix's raw UTC interval form is the metadata public rules reconstruct and can lose.
            Assert.Contains(snapshot.Rules.ToArray(), static rule => rule.NoDaylightTransitions);
        }

        for (var index = 1; index < snapshot.Rules.Length; index++)
        {
            Assert.True(snapshot.Rules[index - 1].DateEnd < snapshot.Rules[index].DateStart);
        }
    }

    [Fact]
    public void Capture_Utc_CaptureHasNoRulesAndOneZeroOffset()
    {
        // Arrange
        var zone = TimeZoneInfo.Utc;

        // Act
        var snapshot = CalendarZonePreparation.Capture(zone);

        // Assert
        Assert.Empty(snapshot.Rules.ToArray());
        Assert.Equal(new long[] { 0 }, snapshot.Offsets.ToArray());
        Assert.Equal(0, snapshot.MinimumOffsetTicks);
        Assert.Equal(0, snapshot.MaximumOffsetTicks);
    }
}
