namespace Doka.Graph;

internal static partial class Net10CalendarZoneMetadata
{
    internal sealed partial class SnapshotWriter
    {
        private void EndElement()
        {
            EnsureOpen();
            FinishStart();
            var frame = _frames[_depth - 1];

            switch (frame.Kind)
            {
                case Node.Root:
                    RequireFields(frame, 127);
                    _finished = true;
                    break;
                case Node.Rules:
                    break;
                case Node.Rule:
                    RequireFields(frame, 127);
                    AddRule();
                    break;
                case Node.TransitionStart:
                case Node.TransitionEnd:
                    RequireFields(frame, 63);
                    var transition = FinishTransition();

                    if (frame.Kind is Node.TransitionStart)
                    {
                        _rule.Start = transition;
                    }
                    else
                    {
                        _rule.End = transition;
                    }

                    break;
                case Node.Id:
                case Node.DisplayName:
                case Node.StandardName:
                case Node.DaylightName:
                case Node.Basis:
                case Node.SupportsDaylight:
                case Node.DateStart:
                case Node.DateEnd:
                case Node.DaylightDelta:
                case Node.BaseDelta:
                case Node.NoTransitions:
                case Node.TimeOfDay:
                case Node.Month:
                case Node.Week:
                case Node.Day:
                case Node.Weekday:
                case Node.Fixed:
                    // WHY: Only declared scalar members delegate to value decoding; containers finish above.
                    ReadScalar(frame);
                    break;
                default:
                    throw SchemaFailure();
            }

            _bindings.RemoveRange(frame.BindingCount, _bindings.Count - frame.BindingCount);
            _frames[--_depth] = default;
            _text.Clear();
        }

        private void FinishStart()
        {
            if (_depth is 0
                || _attribute is not AttributeKind.None)
            {
                throw SchemaFailure();
            }

            ref var frame = ref _frames[_depth - 1];

            if (frame.StartFinished)
            {
                return;
            }

            if (frame is
                {
                    Nil: true, Kind: not (Node.Rules or Node.DisplayName or Node.StandardName or Node.DaylightName),
                })
            {
                throw SchemaFailure();
            }

            // WHY: The qualified ISerializable route supplies exact runtime type metadata for every non-null member.
            // Root and statically typed array items have no type override, reference identity or size attributes.
            if (frame is { Nil: true, Type: not null }
                || (frame.Kind is Node.Root or Node.Rule && frame.Type is not null)
                || frame is { Nil: false, Kind: not (Node.Root or Node.Rule), Type: null })
            {
                throw SchemaFailure();
            }

            if (frame.Type is not null)
            {
                var colon = frame.Type.IndexOf(':');
                var prefix = colon < 0
                    ? string.Empty
                    : frame.Type[..colon];

                var localName = colon < 0
                    ? frame.Type
                    : frame.Type[(colon + 1)..];

                var expected = ExpectedType(frame.Kind);

                if (!string.Equals(localName, expected.Name, StringComparison.Ordinal)
                    || !string.Equals(FindNamespace(prefix), expected.Namespace, StringComparison.Ordinal))
                {
                    throw SchemaFailure();
                }
            }

            frame.StartFinished = true;
        }

        private void ReadScalar(
            Frame frame
        )
        {
            var value = _text.ToString();

            try
            {
                switch (frame.Kind)
                {
                    case Node.Id:
                        if (value.Length is 0)
                        {
                            throw SchemaFailure();
                        }

                        _id = value;
                        break;
                    case Node.DisplayName:
                    case Node.StandardName:
                    case Node.DaylightName:
                        break;
                    case Node.Basis:
                        _basis = ReadDuration(frame, value);
                        break;
                    case Node.SupportsDaylight:
                        _supportsDaylight = ReadBoolean(value);
                        break;
                    case Node.DateStart:
                        _rule.DateStart = ReadBoundary(value);
                        break;
                    case Node.DateEnd:
                        _rule.DateEnd = ReadBoundary(value);
                        break;
                    case Node.DaylightDelta:
                        _rule.Daylight = ReadDuration(frame, value);
                        break;
                    case Node.BaseDelta:
                        _rule.BaseDelta = ReadDuration(frame, value);
                        break;
                    case Node.NoTransitions:
                        _rule.NoTransitions = ReadBoolean(value);
                        break;
                    case Node.TimeOfDay:
                        var clock = XmlConvert.ToDateTime(value, XmlDateTimeSerializationMode.RoundtripKind);

                        if (clock.Kind is not DateTimeKind.Unspecified
                            || clock.Ticks >= TimeSpan.TicksPerDay
                            || clock.Ticks % TimeSpan.TicksPerMillisecond is not 0)
                        {
                            throw SchemaFailure();
                        }

                        _transition.Clock = clock.Ticks;
                        break;
                    case Node.Month:
                        _transition.Month = XmlConvert.ToByte(value);
                        break;
                    case Node.Week:
                        _transition.Week = XmlConvert.ToByte(value);
                        break;
                    case Node.Day:
                        _transition.Day = XmlConvert.ToByte(value);
                        break;
                    case Node.Weekday:
                        _transition.Weekday = value switch
                        {
                            "Sunday" => DayOfWeek.Sunday,
                            "Monday" => DayOfWeek.Monday,
                            "Tuesday" => DayOfWeek.Tuesday,
                            "Wednesday" => DayOfWeek.Wednesday,
                            "Thursday" => DayOfWeek.Thursday,
                            "Friday" => DayOfWeek.Friday,
                            "Saturday" => DayOfWeek.Saturday,
                            _ => throw SchemaFailure(),
                        };

                        break;
                    case Node.Fixed:
                        _transition.Fixed = ReadBoolean(value);
                        break;
                    case Node.Root:
                    case Node.Rule:
                    case Node.Rules:
                    case Node.TransitionStart:
                    case Node.TransitionEnd:
                    default:
                        // WHY: Container frames finish in EndElement and cannot be decoded as scalar values.
                        throw SchemaFailure();
                }
            }
            catch (Exception exception) when (exception is FormatException or OverflowException)
            {
                throw SchemaFailure();
            }
        }
    }
}
