namespace Doka.Graph;

internal static partial class Net10CalendarZoneMetadata
{
    /// <summary>
    /// Consumes only the closed framework serialization event tree, retaining compact raw descriptors.
    /// </summary>
    internal sealed class SnapshotWriter : XmlDictionaryWriter
    {
        private const string ContractNamespace = "http://schemas.datacontract.org/2004/07/System";
        private const string SchemaNamespace = "http://www.w3.org/2001/XMLSchema";
        private const string InstanceNamespace = "http://www.w3.org/2001/XMLSchema-instance";
        private const string SerializationNamespace = "http://schemas.microsoft.com/2003/10/Serialization/";
        private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";
        private readonly StringBuilder _attributeText = new();
        private readonly List<Binding> _bindings = [];
        private readonly CalendarZoneCapture? _capture;
        private readonly Frame[] _frames = new Frame[5];
        private readonly List<CalendarZoneRule> _rules = [];
        private readonly StringBuilder _text = new();

        private readonly TimeZoneInfo _zone;
        private AttributeKind _attribute;
        private string? _attributePrefix;
        private long _basis;
        private bool _closed;
        private int _depth;
        private bool _finished;
        private string? _id;
        private bool _published;
        private int _retainedRules;
        private RuleBuilder _rule;
        private bool _supportsDaylight;
        private TransitionBuilder _transition;

        /// <summary>Creates exclusively owned scratch state for one framework object capture.</summary>
        internal SnapshotWriter(
            TimeZoneInfo zone,
            CalendarZoneCapture? capture = null
        )
        {
            _zone = zone;
            _capture = capture;
        }

        /// <inheritdoc />
        public override WriteState WriteState => true switch
        {
            _ when _closed => WriteState.Closed,
            _ when _attribute is not AttributeKind.None => WriteState.Attribute,
            _ when _depth is 0 => WriteState.Start,
            _ => WriteState.Content,
        };

        /// <summary>Publishes completed descriptors with their explicitly frozen native clock authority.</summary>
        internal CalendarZoneSnapshot Complete(
            TimeZoneInfo frozenZone
        )
        {
            ArgumentNullException.ThrowIfNull(frozenZone);

            if (_closed
                || _published
                || !_finished
                || _depth is not 0
                || _attribute is not AttributeKind.None
                || !string.Equals(_id, _zone.Id, StringComparison.Ordinal)
                || _basis != _zone.BaseUtcOffset.Ticks
                || _supportsDaylight != _zone.SupportsDaylightSavingTime
                || !string.Equals(_id, frozenZone.Id, StringComparison.Ordinal)
                || _basis != frozenZone.BaseUtcOffset.Ticks
                || _supportsDaylight != frozenZone.SupportsDaylightSavingTime)
            {
                throw SchemaFailure();
            }

            // WHY: The fresh array has no external alias; clearing writer scratch cannot change the published metadata.
            _capture?.Retain(_rules.Count);

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            var snapshot = new CalendarZoneSnapshot(frozenZone, _basis, _rules.ToArray(), _capture);
            _published = true;

            return snapshot;
        }

        /// <inheritdoc />
        public override string? LookupPrefix(
            string ns
        )
        {
            for (var index = _bindings.Count - 1; index >= 0; index--)
            {
                var binding = _bindings[index];

                if (string.Equals(binding.Namespace, ns, StringComparison.Ordinal)
                    && string.Equals(FindNamespace(binding.Prefix), ns, StringComparison.Ordinal))
                {
                    return binding.Prefix;
                }
            }

            return null;
        }

        /// <inheritdoc />
        public override void WriteStartElement(
            string? prefix,
            string localName,
            string? ns
        )
        {
            EnsureOpen();

            if (_attribute is not AttributeKind.None
                || _depth == _frames.Length
                || _finished)
            {
                throw SchemaFailure();
            }

            var kind = Node.Root;

            if (_depth is 0)
            {
                if (localName is not "TimeZoneInfo"
                    || ns is not ContractNamespace)
                {
                    throw SchemaFailure();
                }
            }
            else
            {
                FinishStart();
                ref var parent = ref _frames[_depth - 1];
                kind = Child(parent.Kind, localName);
                var expectedNamespace = kind is Node.Rule
                    ? ContractNamespace
                    : string.Empty;

                if (!string.Equals(ns ?? string.Empty, expectedNamespace, StringComparison.Ordinal)
                    || parent.Nil)
                {
                    throw SchemaFailure();
                }

                if (kind is not Node.Rule)
                {
                    var bit = FieldBit(kind);

                    if ((parent.Fields & bit) is not 0)
                    {
                        throw SchemaFailure();
                    }

                    parent.Fields |= bit;
                }

                // WHY: These two validated node families reset separate accumulators; other nodes leave both intact.
                // ReSharper disable once ConvertIfStatementToSwitchStatement
                if (kind is Node.Rule)
                {
                    _rule = default;
                }
                else if (kind is Node.TransitionStart or Node.TransitionEnd)
                {
                    _transition = default;
                }
            }

            _frames[_depth++] = new Frame
            {
                Kind = kind,
                BindingCount = _bindings.Count,
            };

            Bind(prefix ?? string.Empty, ns ?? string.Empty);
            _text.Clear();
        }

        /// <inheritdoc />
        public override void WriteEndElement() => EndElement();

        /// <inheritdoc />
        public override void WriteFullEndElement() => EndElement();

        /// <inheritdoc />
        public override void WriteStartAttribute(
            string? prefix,
            string localName,
            string? ns
        )
        {
            EnsureOpen();

            if (_depth is 0
                || _attribute is not AttributeKind.None
                || _frames[_depth - 1].StartFinished)
            {
                throw SchemaFailure();
            }

            _attribute = (prefix, localName, ns) switch
            {
                ("xmlns", _, null or "" or XmlnsNamespace) => AttributeKind.Namespace,
                (_, "xmlns", null or "" or XmlnsNamespace) => AttributeKind.Namespace,
                (_, "type", InstanceNamespace) => AttributeKind.Type,
                (_, "nil", InstanceNamespace) => AttributeKind.Nil,
                _ => throw SchemaFailure(),
            };

            _attributePrefix = prefix is "xmlns"
                ? localName
                : string.Empty;

            _attributeText.Clear();
        }

        /// <inheritdoc />
        public override void WriteEndAttribute()
        {
            if (_attribute is AttributeKind.None
                || _depth is 0)
            {
                throw SchemaFailure();
            }

            ref var frame = ref _frames[_depth - 1];
            var value = _attributeText.ToString();
            var bit = 1 << (int)_attribute;

            if (_attribute is not AttributeKind.Namespace
                && (frame.Attributes & bit) is not 0)
            {
                throw SchemaFailure();
            }

            frame.Attributes |= bit;

            switch (_attribute)
            {
                case AttributeKind.Namespace:
                    if (value is not (ContractNamespace
                        or SchemaNamespace
                        or InstanceNamespace
                        or SerializationNamespace
                        or ""))
                    {
                        throw SchemaFailure();
                    }

                    Bind(_attributePrefix!, value);
                    break;
                case AttributeKind.Type:
                    frame.Type = value;
                    break;
                case AttributeKind.Nil:
                    frame.Nil = ReadBoolean(value);
                    break;
                case AttributeKind.None:
                default:
                    // WHY: An attribute must be opened before any value can be committed to its frame.
                    throw SchemaFailure();
            }

            _attribute = AttributeKind.None;
            _attributePrefix = null;
            _attributeText.Clear();
        }

        /// <inheritdoc />
        public override void WriteString(
            string? text
        )
        {
            EnsureOpen();

            if (_attribute is not AttributeKind.None)
            {
                _attributeText.Append(text);

                return;
            }

            FinishStart();
            var kind = _frames[_depth - 1].Kind;

            if (IsContainer(kind)
                || _frames[_depth - 1].Nil)
            {
                if (!string.IsNullOrEmpty(text))
                {
                    throw SchemaFailure();
                }

                return;
            }

            if (_frames[_depth - 1].HasRawDuration
                && !string.IsNullOrEmpty(text))
            {
                throw SchemaFailure();
            }

            // WHY: Display names are schema-checked but never retained or interpreted by graph execution.
            if (kind is not (Node.DisplayName or Node.StandardName or Node.DaylightName))
            {
                _text.Append(text);
            }
        }

        /// <inheritdoc />
        public override void WriteChars(
            char[] buffer,
            int index,
            int count
        ) => WriteString(new string(buffer, index, count));

        /// <inheritdoc />
        public override void WriteWhitespace(
            string? ws
        ) => WriteString(ws);

        /// <inheritdoc />
        public override void WriteCData(
            string? text
        ) => throw SchemaFailure();

        /// <inheritdoc />
        public override void WriteComment(
            string? text
        ) => throw SchemaFailure();

        /// <inheritdoc />
        public override void WriteProcessingInstruction(
            string name,
            string? text
        ) => throw SchemaFailure();

        /// <inheritdoc />
        public override void WriteEntityRef(
            string name
        ) => throw SchemaFailure();

        /// <inheritdoc />
        public override void WriteCharEntity(
            char ch
        ) => throw SchemaFailure();

        /// <inheritdoc />
        public override void WriteSurrogateCharEntity(
            char lowChar,
            char highChar
        ) => throw SchemaFailure();

        /// <inheritdoc />
        public override void WriteRaw(
            char[] buffer,
            int index,
            int count
        ) => throw SchemaFailure();

        /// <inheritdoc />
        public override void WriteRaw(
            string data
        )
        {
            EnsureOpen();

            if (_depth is 0
                || _attribute is not AttributeKind.None)
            {
                throw SchemaFailure();
            }

            FinishStart();
            ref var frame = ref _frames[_depth - 1];

            if (frame.Kind is not (Node.Basis or Node.DaylightDelta or Node.BaseDelta)
                || frame.HasRawDuration
                || _text.Length is not 0)
            {
                throw SchemaFailure();
            }

            // WHY: The qualified XmlDictionaryWriter TimeSpan path emits one raw XML-duration token.
            // Accepting arbitrary raw XML would bypass the closed tree; only this exact scalar dialect is needed.
            try
            {
                var ticks = XmlConvert.ToTimeSpan(data)
                    .Ticks;

                if (!string.Equals(XmlConvert.ToString(TimeSpan.FromTicks(ticks)), data, StringComparison.Ordinal))
                {
                    throw SchemaFailure();
                }

                frame.RawDurationTicks = ticks;
                frame.HasRawDuration = true;
            }
            catch (Exception exception) when (exception is FormatException or OverflowException)
            {
                throw SchemaFailure();
            }
        }

        /// <inheritdoc />
        public override void WriteBase64(
            byte[] buffer,
            int index,
            int count
        ) => throw SchemaFailure();

        /// <inheritdoc />
        public override void WriteDocType(
            string name,
            string? pubid,
            string? sysid,
            string? subset
        ) => throw SchemaFailure();

        /// <inheritdoc />
        public override void WriteStartDocument() => EnsureOpen();

        /// <inheritdoc />
        public override void WriteStartDocument(
            bool standalone
        ) => EnsureOpen();

        /// <inheritdoc />
        public override void WriteEndDocument()
        {
            if (!_finished
                || _depth is not 0)
            {
                throw SchemaFailure();
            }
        }

        /// <inheritdoc />
        public override void Flush() => EnsureOpen();

        /// <inheritdoc />
        public override void Close()
        {
            if (_closed)
            {
                return;
            }

            // WHY: Cleanup must release incomplete capture state without replacing a serializer's original failure.
            _closed = true;
            _rules.Clear();
            _rules.Capacity = 0;
            _bindings.Clear();
            _bindings.Capacity = 0;
            _text.Clear();
            _text.Capacity = 0;
            _attributeText.Clear();
            _attributeText.Capacity = 0;
            Array.Clear(_frames);
            _rule = default;
            _transition = default;
            _id = null;
            _attributePrefix = null;
            var retained = _retainedRules;
            _retainedRules = 0;
            _capture?.ReleaseRecords(retained);
        }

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

        private void EnsureOpen()
        {
            if (_closed || _published)
            {
                throw SchemaFailure();
            }
        }

        private static GraphRecurrenceException SchemaFailure() => new(
            GraphRecurrenceFailureReason.UnsupportedZoneSchema,
            "The framework zone serialization does not match the qualified closed raw schema.",
            "zone");

        private enum AttributeKind
        {
            None,
            Namespace,
            Type,
            Nil,
        }

        private enum Node
        {
            Root,
            Rule,
            Id,
            DisplayName,
            StandardName,
            DaylightName,
            Basis,
            Rules,
            SupportsDaylight,
            DateStart,
            DateEnd,
            DaylightDelta,
            TransitionStart,
            TransitionEnd,
            BaseDelta,
            NoTransitions,
            TimeOfDay,
            Month,
            Week,
            Day,
            Weekday,
            Fixed,
        }

        private readonly record struct Binding(
            string Prefix,
            string Namespace
        );

        private struct Frame
        {
            internal Node Kind;
            internal int Fields;
            internal int Attributes;
            internal int BindingCount;
            internal bool Nil;
            internal bool StartFinished;
            internal string? Type;
            internal bool HasRawDuration;
            internal long RawDurationTicks;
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
