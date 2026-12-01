namespace Doka.Graph;

internal static partial class Net10CalendarZoneMetadata
{
    internal sealed partial class SnapshotWriter
    {
        private void AddRule()
        {
            if (_rule.DateStart > _rule.DateEnd
                || (_rules.Count is not 0 && _rule.DateStart <= _rules[^1].DateEnd)
                || _rule.Daylight < -23 * TimeSpan.TicksPerHour
                || _rule.Daylight > 14 * TimeSpan.TicksPerHour
                || _rule.Daylight % TimeSpan.TicksPerMinute is not 0
                || (!_rule.NoTransitions && EquivalentTransitions(_rule.Start, _rule.End)))
            {
                throw SchemaFailure();
            }

            _capture?.Retain(1);
            _retainedRules++;
            _rules.Add(
                new CalendarZoneRule(
                    _rule.DateStart,
                    _rule.DateEnd,
                    _rule.Daylight,
                    _rule.BaseDelta,
                    _rule.NoTransitions,
                    _rule.Start,
                    _rule.End));
        }

        private static bool EquivalentTransitions(
            CalendarZoneTransition left,
            CalendarZoneTransition right
        ) => left.IsFixedDateRule == right.IsFixedDateRule
            && left.TimeOfDayTicks == right.TimeOfDayTicks
            && left.Month == right.Month
            && (left.IsFixedDateRule
                ? left.Day == right.Day
                : left.Week == right.Week && left.DayOfWeek == right.DayOfWeek);

        private CalendarZoneTransition FinishTransition()
        {
            // WHY: Native Unix NoDaylightTransitions rules carry the all-zero default TransitionTime.
            var empty = _transition is { Clock: 0, Month: 0, Week: 0, Day: 0, Weekday: DayOfWeek.Sunday, Fixed: false };

            if (!empty
                && (_transition.Month is < 1 or > 12
                    || _transition.Week is < 1 or > 5
                    || _transition.Day is < 1 or > 31))
            {
                throw SchemaFailure();
            }

            return new CalendarZoneTransition(
                _transition.Clock,
                _transition.Month,
                _transition.Week,
                _transition.Day,
                _transition.Weekday,
                _transition.Fixed);
        }

        private static DateTime ReadBoundary(
            string value
        )
        {
            var date = XmlConvert.ToDateTime(value, XmlDateTimeSerializationMode.RoundtripKind);

            if (date.Kind is not (DateTimeKind.Unspecified or DateTimeKind.Utc)
                || (date.Kind is DateTimeKind.Unspecified
                    && date != DateTime.MaxValue
                    && date.TimeOfDay != TimeSpan.Zero))
            {
                throw SchemaFailure();
            }

            return date;
        }

        private static bool ReadBoolean(
            string value
        ) => value switch
        {
            "true" or "1" => true,
            "false" or "0" => false,
            _ => throw SchemaFailure(),
        };

        private static long ReadDuration(
            Frame frame,
            string value
        ) => frame.HasRawDuration
            ? frame.RawDurationTicks
            : XmlConvert.ToTimeSpan(value)
                .Ticks;

        private static void RequireFields(
            Frame frame,
            int required
        )
        {
            if (frame.Fields != required
                || frame.Nil)
            {
                throw SchemaFailure();
            }
        }

        private static Node Child(
            Node parent,
            string name
        ) => (parent, name) switch
        {
            (Node.Root, "Id") => Node.Id,
            (Node.Root, "DisplayName") => Node.DisplayName,
            (Node.Root, "StandardName") => Node.StandardName,
            (Node.Root, "DaylightName") => Node.DaylightName,
            (Node.Root, "BaseUtcOffset") => Node.Basis,
            (Node.Root, "AdjustmentRules") => Node.Rules,
            (Node.Root, "SupportsDaylightSavingTime") => Node.SupportsDaylight,
            (Node.Rules, "TimeZoneInfo.AdjustmentRule") => Node.Rule,
            (Node.Rule, "DateStart") => Node.DateStart,
            (Node.Rule, "DateEnd") => Node.DateEnd,
            (Node.Rule, "DaylightDelta") => Node.DaylightDelta,
            (Node.Rule, "DaylightTransitionStart") => Node.TransitionStart,
            (Node.Rule, "DaylightTransitionEnd") => Node.TransitionEnd,
            (Node.Rule, "BaseUtcOffsetDelta") => Node.BaseDelta,
            (Node.Rule, "NoDaylightTransitions") => Node.NoTransitions,
            (Node.TransitionStart or Node.TransitionEnd, "TimeOfDay") => Node.TimeOfDay,
            (Node.TransitionStart or Node.TransitionEnd, "Month") => Node.Month,
            (Node.TransitionStart or Node.TransitionEnd, "Week") => Node.Week,
            (Node.TransitionStart or Node.TransitionEnd, "Day") => Node.Day,
            (Node.TransitionStart or Node.TransitionEnd, "DayOfWeek") => Node.Weekday,
            (Node.TransitionStart or Node.TransitionEnd, "IsFixedDateRule") => Node.Fixed,
            _ => throw SchemaFailure(),
        };

        private static int FieldBit(
            Node kind
        ) => (int)kind switch
        {
            >= (int)Node.Id and <= (int)Node.SupportsDaylight => 1 << ((int)kind - (int)Node.Id),
            >= (int)Node.DateStart and <= (int)Node.NoTransitions => 1 << ((int)kind - (int)Node.DateStart),
            >= (int)Node.TimeOfDay and <= (int)Node.Fixed => 1 << ((int)kind - (int)Node.TimeOfDay),
            _ => throw SchemaFailure(),
        };

        private static bool IsContainer(
            Node kind
        ) => kind is Node.Root or Node.Rules or Node.Rule or Node.TransitionStart or Node.TransitionEnd;

        private static (string Name, string Namespace) ExpectedType(
            Node kind
        ) => kind switch
        {
            Node.Rules => ("ArrayOfTimeZoneInfo.AdjustmentRule", ContractNamespace),
            Node.TransitionStart or Node.TransitionEnd => ("TimeZoneInfo.TransitionTime", ContractNamespace),
            Node.Id or Node.DisplayName or Node.StandardName or Node.DaylightName => ("string", SchemaNamespace),
            Node.Basis or Node.DaylightDelta or Node.BaseDelta => ("duration", SerializationNamespace),
            Node.SupportsDaylight or Node.NoTransitions or Node.Fixed => ("boolean", SchemaNamespace),
            Node.DateStart or Node.DateEnd or Node.TimeOfDay => ("dateTime", SchemaNamespace),
            Node.Month or Node.Week or Node.Day => ("unsignedByte", SchemaNamespace),
            Node.Weekday => ("DayOfWeek", ContractNamespace),
            _ => throw SchemaFailure(),
        };

        private void Bind(
            string prefix,
            string ns
        )
        {
            if (!string.Equals(FindNamespace(prefix), ns, StringComparison.Ordinal))
            {
                _bindings.Add(new Binding(prefix, ns));
            }
        }

        private string? FindNamespace(
            string prefix
        )
        {
            for (var index = _bindings.Count - 1; index >= 0; index--)
            {
                if (string.Equals(_bindings[index].Prefix, prefix, StringComparison.Ordinal))
                {
                    return _bindings[index].Namespace;
                }
            }

            return null;
        }

        private struct RuleBuilder
        {
            internal DateTime DateStart;
            internal DateTime DateEnd;
            internal long Daylight;
            internal long BaseDelta;
            internal bool NoTransitions;
            internal CalendarZoneTransition Start;
            internal CalendarZoneTransition End;
        }

        private struct TransitionBuilder
        {
            internal long Clock;
            internal int Month;
            internal int Week;
            internal int Day;
            internal DayOfWeek Weekday;
            internal bool Fixed;
        }
    }
}
