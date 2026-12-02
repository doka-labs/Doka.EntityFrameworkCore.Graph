namespace Doka.Graph.Tests;

public sealed partial class CalendarZoneSnapshotTests
{
    private const string ContractNamespace = "http://schemas.datacontract.org/2004/07/System";
    private const string InstanceNamespace = "http://www.w3.org/2001/XMLSchema-instance";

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
