namespace Doka.Graph.Tests;

public sealed class CalendarZoneSnapshotTests
{
    private const string ContractNamespace = "http://schemas.datacontract.org/2004/07/System";
    private const string InstanceNamespace = "http://www.w3.org/2001/XMLSchema-instance";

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

    [Fact]
    public void GetAdjustmentRules_Capture_OwnsMetadataIndependentlyOfCallerRuleArray()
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

        var (zone, input) = Custom(boundary, TimeSpan.Zero, TimeSpan.FromMinutes(30), 1);
        var snapshot = CalendarZonePreparation.Capture(zone);
        var original = snapshot.Rules.ToArray();

        // Act
        input[0] = input[1];
        var publicCopy = zone.GetAdjustmentRules();
        publicCopy[0] = publicCopy[^1];

        // Assert
        Assert.Equal(original, snapshot.Rules.ToArray());
        Assert.Equal(1, snapshot.Rules[1].BaseUtcOffsetDeltaTicks);
    }

    [Fact]
    public void CreateAdjustmentRule_DisabledDaylightCustomZone_CannotChangeCapturedClockMapThroughCallerArray()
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

        var (_, input) = Custom(boundary, TimeSpan.Zero, TimeSpan.FromMinutes(30), 1);
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Disabled",
            TimeSpan.Zero,
            "Disabled",
            "Standard",
            "Daylight",
            input,
            disableDaylightSavingTime: true);

        var snapshot = CalendarZonePreparation.Capture(zone);
        var utc = new DateTime(
            2026,
            6,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        var expectedTicks = utc.Ticks + 30 * TimeSpan.TicksPerMinute + 1;

        // Act
        input[1] = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            boundary,
            DateTime.MaxValue.Date,
            TimeSpan.FromMinutes(30),
            input[1].DaylightTransitionStart,
            input[1].DaylightTransitionEnd,
            TimeSpan.FromTicks(17));

        var actual = snapshot.ToLocal(utc);

        // Assert
        Assert.Equal(expectedTicks, actual.Ticks);
        Assert.Equal(1, snapshot.Rules[1].BaseUtcOffsetDeltaTicks);
        Assert.False(snapshot.Zone.SupportsDaylightSavingTime);
        Assert.NotSame(zone, snapshot.Zone);
        Assert.Equal(zone.Id, snapshot.Id);
        Assert.Equal(zone.BaseUtcOffset, snapshot.Zone.BaseUtcOffset);
        Assert.Equal(zone.DisplayName, snapshot.Zone.DisplayName);
        Assert.Equal(zone.StandardName, snapshot.Zone.StandardName);
        Assert.Equal(zone.DaylightName, snapshot.Zone.DaylightName);
    }

    [Fact]
    public async Task Run_Concurrent_CapturesHaveIndependentImmutableMetadata()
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

        var (zone, _) = Custom(boundary, TimeSpan.Zero, TimeSpan.FromMinutes(30), 1);
        var captures = new Task<CalendarZoneSnapshot>[8];

        // Act
        for (var index = 0; index < captures.Length; index++)
        {
            captures[index] = Task.Run(() => CalendarZonePreparation.Capture(zone));
        }

        var snapshots = await Task.WhenAll(captures);

        // Assert
        for (var index = 0; index < snapshots.Length; index++)
        {
            Assert.Equal(
                boundary,
                snapshots[index]
                    .Rules[1].DateStart);

            Assert.Equal(
                1,
                snapshots[index]
                    .Rules[1].BaseUtcOffsetDeltaTicks);

            if (index is not 0)
            {
                Assert.NotSame(snapshots[0], snapshots[index]);
                Assert.Equal(
                    snapshots[0]
                        .Rules
                        .ToArray(),
                    snapshots[index]
                        .Rules
                        .ToArray());
            }
        }
    }

    [Fact]
    public void ToLocal_ToLocal_UsesActualTickOffsetAndReturnsUnspecified()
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

        var (zone, _) = Custom(boundary, TimeSpan.Zero, TimeSpan.FromMinutes(30), 1);
        var snapshot = CalendarZonePreparation.Capture(zone);
        var utc = new DateTime(
            2026,
            6,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc).AddTicks(5);

        // Act
        var local = snapshot.ToLocal(utc);

        // Assert
        Assert.Equal(utc.Ticks + 30 * TimeSpan.TicksPerMinute + 1, local.Ticks);
        Assert.Equal(DateTimeKind.Unspecified, local.Kind);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(1, true)]
    public void ToLocal_ToLocal_RejectsUnrepresentableImageInsteadOfClamping(
        int hours,
        bool maximum
    )
    {
        // Arrange
        var zone = TimeZoneInfo.CreateCustomTimeZone("Range", TimeSpan.FromHours(hours), "Range", "Range");
        var snapshot = CalendarZonePreparation.Capture(zone);
        var utc = DateTime.SpecifyKind(
            maximum
                ? DateTime.MaxValue
                : DateTime.MinValue,
            DateTimeKind.Utc);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => snapshot.ToLocal(utc));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.ClockRange, exception.Reason);
    }

    [Theory]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Unspecified)]
    public void ToLocal_ToLocal_RequiresExplicitUtcInput(
        DateTimeKind kind
    )
    {
        // Arrange
        var snapshot = CalendarZonePreparation.Capture(TimeZoneInfo.Utc);
        var input = new DateTime(
            2026,
            1,
            1,
            0,
            0,
            0,
            kind);

        // Act
        var exception = Assert.Throws<ArgumentException>(() => snapshot.ToLocal(input));

        // Assert
        Assert.Equal("utc", exception.ParamName);
    }

    [Theory]
    [InlineData("wrong-root-namespace")]
    [InlineData("wrong-member-namespace")]
    [InlineData("unknown-member")]
    [InlineData("duplicate-member")]
    [InlineData("wrong-nesting")]
    [InlineData("missing-fields")]
    [InlineData("wrong-type-namespace")]
    [InlineData("reference")]
    [InlineData("local-kind")]
    [InlineData("invalid-transition-month")]
    [InlineData("invalid-transition-clock")]
    [InlineData("utc-transition-clock")]
    [InlineData("invalid-weekday")]
    [InlineData("raw-order")]
    [InlineData("reversed-rule")]
    public void WriteMalformed_ClosedWriter_RejectsMalformedEventTrees(
        string fault
    )
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => WriteMalformed(writer, fault));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
    }

    [Fact]
    public void Complete_ClosedWriter_RejectsPublicationBeforeRootCompletes()
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => writer.Complete(TimeZoneInfo.Utc));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
    }

    [Fact]
    public void WriteQualifiedUtc_ClosedWriter_AcceptsTheCompleteQualifiedUtcEventTree()
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);

        // Act
        WriteQualifiedUtc(writer);
        var snapshot = writer.Complete(TimeZoneInfo.Utc);

        // Assert
        Assert.Same(TimeZoneInfo.Utc, snapshot.Zone);
        Assert.Empty(snapshot.Rules.ToArray());
        Assert.Equal(new long[] { 0 }, snapshot.Offsets.ToArray());
    }

    [Fact]
    public void Complete_ClosedWriter_RefusesASecondPublication()
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);
        WriteQualifiedUtc(writer);
        var snapshot = writer.Complete(TimeZoneInfo.Utc);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => writer.Complete(TimeZoneInfo.Utc));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
        Assert.Equal(new long[] { 0 }, snapshot.Offsets.ToArray());
    }

    [Theory]
    [InlineData("BaseUtcOffset", "PT0S")]
    [InlineData("DaylightDelta", "-PT30M")]
    [InlineData("BaseUtcOffsetDelta", "PT0.0000001S")]
    public void WriteRaw_ClosedWriter_AcceptsCanonicalRawTokensOnlyForQualifiedDurationFields(
        string field,
        string token
    )
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);
        BeginDurationField(writer, field);

        // Act
        var exception = Record.Exception(() =>
        {
            // WHY: Record.Exception completes this callback before writer is disposed.
            // ReSharper disable once AccessToDisposedClosure
            writer.WriteRaw(token);

            // WHY: Record.Exception completes this callback before writer is disposed.
            // ReSharper disable once AccessToDisposedClosure
            writer.WriteEndElement();
        });

        // Assert
        Assert.Null(exception);
    }

    [Theory]
    [InlineData("Id", "UTC")]
    [InlineData("SupportsDaylightSavingTime", "false")]
    [InlineData("BaseUtcOffset", "PT0S<Id>UTC</Id>")]
    [InlineData("BaseUtcOffset", "PT0S&amp;")]
    [InlineData("BaseUtcOffset", "not-a-duration")]
    [InlineData("BaseUtcOffset", "P0D")]
    [InlineData("BaseUtcOffset", " PT0S")]
    public void WriteRaw_ClosedWriter_RejectsRawTokensOutsideTheExactDurationDialect(
        string field,
        string token
    )
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);
        writer.WriteStartElement(null, "TimeZoneInfo", ContractNamespace);
        StartMember(writer, field);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => writer.WriteRaw(token));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
    }

    [Fact]
    public void WriteRaw_ClosedWriter_RejectsRawAttributeText()
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);
        writer.WriteStartElement(null, "TimeZoneInfo", ContractNamespace);
        writer.WriteStartElement(null, "Id", string.Empty);
        writer.WriteStartAttribute("i", "type", InstanceNamespace);

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => writer.WriteRaw("x:string"));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
    }

    [Fact]
    public void WriteRaw_ClosedWriter_RejectsASecondRawDurationToken()
    {
        // Arrange
        using var writer = new Net10CalendarZoneMetadata.SnapshotWriter(TimeZoneInfo.Utc);
        BeginDurationField(writer, "BaseUtcOffset");
        writer.WriteRaw("PT0S");

        // Act
        var exception = Assert.Throws<GraphRecurrenceException>(() => writer.WriteRaw("PT0S"));

        // Assert
        Assert.Equal(GraphRecurrenceFailureReason.UnsupportedZoneSchema, exception.Reason);
    }

    private static (TimeZoneInfo Zone, TimeZoneInfo.AdjustmentRule[] Rules) Custom(
        DateTime boundary,
        TimeSpan basis,
        TimeSpan daylight,
        long deltaTicks
    )
    {
        var marker0 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var marker1 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddMilliseconds(1), 1, 1);
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 29);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        TimeZoneInfo.AdjustmentRule[] rules =
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue,
                boundary.AddTicks(-1),
                TimeSpan.Zero,
                marker0,
                marker1),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                boundary,
                DateTime.MaxValue.Date,
                daylight,
                start,
                end,
                TimeSpan.FromTicks(deltaTicks)),
        ];

        return (TimeZoneInfo.CreateCustomTimeZone("Exact", basis, "Exact", "Standard", "Daylight", rules), rules);
    }

    private static TimeZoneInfo HiddenIsland(
        DateTime island
    )
    {
        var daylight = TimeSpan.FromMinutes(30);
        var firstStart = new DateTime(
            2026,
            3,
            29,
            1,
            0,
            0,
            DateTimeKind.Utc);

        var firstEnd = island
            .Subtract(daylight)
            .AddTicks(-1);

        var marker0 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue, 1, 1);
        var marker1 = TimeZoneInfo.TransitionTime.CreateFixedDateRule(DateTime.MinValue.AddMilliseconds(1), 1, 1);
        var start = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 29);
        var end = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 3, 0, 0), 10, 25);
        TimeZoneInfo.AdjustmentRule[] rules =
        [
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                DateTime.MinValue,
                firstStart.AddTicks(-1),
                TimeSpan.Zero,
                marker0,
                marker1),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(firstStart, firstEnd, daylight, start, end),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                firstEnd.AddTicks(1),
                island.AddTicks(1),
                TimeSpan.Zero,
                marker0,
                marker1),
            TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
                island.AddTicks(2),
                DateTime.MaxValue.Date,
                daylight,
                start,
                end),
        ];

        return TimeZoneInfo.CreateCustomTimeZone("Island", TimeSpan.Zero, "Island", "Standard", "Daylight", rules);
    }

    private static void WriteMalformed(
        Net10CalendarZoneMetadata.SnapshotWriter writer,
        string fault
    )
    {
        writer.WriteStartElement(
            null,
            "TimeZoneInfo",
            fault is "wrong-root-namespace"
                ? "wrong"
                : ContractNamespace);

        if (fault is "wrong-member-namespace")
        {
            writer.WriteStartElement(null, "Id", ContractNamespace);
        }
        else if (fault is "unknown-member")
        {
            writer.WriteStartElement(null, "Unknown", string.Empty);
        }
        else if (fault is "duplicate-member")
        {
            Scalar(writer, "Id", "UTC");
            Scalar(writer, "Id", "UTC");
        }
        else if (fault is "wrong-nesting")
        {
            StartMember(writer, "Id");
            writer.WriteStartElement(null, "DateStart", string.Empty);
        }
        else if (fault is "missing-fields")
        {
            writer.WriteEndElement();
        }
        else if (fault is "wrong-type-namespace")
        {
            writer.WriteStartElement(null, "Id", string.Empty);
            writer.WriteAttributeString("xmlns", "a", null, ContractNamespace);
            writer.WriteAttributeString("i", "type", InstanceNamespace, "a:string");
            writer.WriteString("UTC");
        }
        else if (fault is "reference")
        {
            writer.WriteAttributeString("z", "Ref", "http://schemas.microsoft.com/2003/10/Serialization/", "1");
        }
        else
        {
            StartMember(writer, "AdjustmentRules");
            writer.WriteStartElement(null, "TimeZoneInfo.AdjustmentRule", ContractNamespace);

            if (fault is "local-kind")
            {
                Scalar(writer, "DateStart", "2026-01-01T00:00:00+02:00");
            }
            else if (fault is "raw-order")
            {
                Rule(writer, "2026-01-02T00:00:00Z", "2026-01-03T00:00:00Z");
                writer.WriteStartElement(null, "TimeZoneInfo.AdjustmentRule", ContractNamespace);
                Rule(writer, "2026-01-01T00:00:00Z", "2026-01-02T00:00:00Z");
            }
            else if (fault is "reversed-rule")
            {
                Rule(writer, "2026-01-03T00:00:00Z", "2026-01-02T00:00:00Z");
            }
            else
            {
                StartMember(writer, "DaylightTransitionStart");
                Transition(writer, fault);
            }
        }
    }

    private static void Rule(
        Net10CalendarZoneMetadata.SnapshotWriter writer,
        string start,
        string end
    )
    {
        Scalar(writer, "DateStart", start);
        Scalar(writer, "DateEnd", end);
        Scalar(writer, "DaylightDelta", "PT0S");
        Scalar(writer, "BaseUtcOffsetDelta", "PT0S");
        Scalar(writer, "NoDaylightTransitions", "true");
        StartMember(writer, "DaylightTransitionStart");
        Transition(writer, string.Empty);
        StartMember(writer, "DaylightTransitionEnd");
        Transition(writer, string.Empty);
        writer.WriteEndElement();
    }

    private static void Transition(
        Net10CalendarZoneMetadata.SnapshotWriter writer,
        string fault
    )
    {
        var clock = fault switch
        {
            "invalid-transition-clock" => "0001-01-01T00:00:00.0000001",
            "utc-transition-clock" => "0001-01-01T00:00:00Z",
            _ => "0001-01-01T00:00:00",
        };

        Scalar(writer, "TimeOfDay", clock);

        Scalar(
            writer,
            "Month",
            fault is "invalid-transition-month"
                ? "13"
                : "1");

        Scalar(writer, "Week", "1");
        Scalar(writer, "Day", "1");
        Scalar(
            writer,
            "DayOfWeek",
            fault is "invalid-weekday"
                ? "Funday"
                : "Sunday");

        Scalar(writer, "IsFixedDateRule", "true");
        writer.WriteEndElement();
    }

    private static void Scalar(
        Net10CalendarZoneMetadata.SnapshotWriter writer,
        string name,
        string value
    )
    {
        StartMember(writer, name);
        writer.WriteString(value);
        writer.WriteEndElement();
    }

    private static void WriteQualifiedUtc(
        Net10CalendarZoneMetadata.SnapshotWriter writer
    )
    {
        writer.WriteStartElement(null, "TimeZoneInfo", ContractNamespace);
        Scalar(writer, "Id", TimeZoneInfo.Utc.Id);
        Scalar(writer, "DisplayName", "UTC");
        Scalar(writer, "StandardName", "UTC");
        Scalar(writer, "DaylightName", "UTC");
        Scalar(writer, "BaseUtcOffset", "PT0S");
        writer.WriteStartElement(null, "AdjustmentRules", string.Empty);
        writer.WriteAttributeString("i", "nil", InstanceNamespace, "true");
        writer.WriteEndElement();
        Scalar(writer, "SupportsDaylightSavingTime", "false");
        writer.WriteEndElement();
    }

    private static void BeginDurationField(
        Net10CalendarZoneMetadata.SnapshotWriter writer,
        string field
    )
    {
        writer.WriteStartElement(null, "TimeZoneInfo", ContractNamespace);

        if (field is not "BaseUtcOffset")
        {
            StartMember(writer, "AdjustmentRules");
            writer.WriteStartElement(null, "TimeZoneInfo.AdjustmentRule", ContractNamespace);
        }

        StartMember(writer, field);
    }

    private static void StartMember(
        Net10CalendarZoneMetadata.SnapshotWriter writer,
        string name
    )
    {
        var type = name switch
        {
            "AdjustmentRules" => "ArrayOfTimeZoneInfo.AdjustmentRule",
            "DaylightTransitionStart" or "DaylightTransitionEnd" => "TimeZoneInfo.TransitionTime",
            "Id" or "DisplayName" or "StandardName" or "DaylightName" => "string",
            "DateStart" or "DateEnd" or "TimeOfDay" => "dateTime",
            "DaylightDelta" or "BaseUtcOffsetDelta" or "BaseUtcOffset" => "duration",
            "NoDaylightTransitions" or "IsFixedDateRule" or "SupportsDaylightSavingTime" => "boolean",
            "Month" or "Week" or "Day" => "unsignedByte",
            "DayOfWeek" => "DayOfWeek",
            _ => throw new InvalidOperationException("Unknown closed test fixture member."),
        };

        var ns = type switch
        {
            "ArrayOfTimeZoneInfo.AdjustmentRule" or "TimeZoneInfo.TransitionTime" or "DayOfWeek" => ContractNamespace,
            "duration" => "http://schemas.microsoft.com/2003/10/Serialization/",
            _ => "http://www.w3.org/2001/XMLSchema",
        };

        writer.WriteStartElement(null, name, string.Empty);
        writer.WriteAttributeString("xmlns", "t", null, ns);
        writer.WriteAttributeString("i", "type", InstanceNamespace, "t:" + type);
    }
}
