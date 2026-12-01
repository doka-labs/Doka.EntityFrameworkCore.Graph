namespace Doka.Graph;

internal static partial class Net10CalendarZoneMetadata
{
    /// <summary>
    /// Consumes only the closed framework serialization event tree, retaining compact raw descriptors.
    /// </summary>
    internal sealed partial class SnapshotWriter : XmlDictionaryWriter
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
        public override void WriteEndElement() => EndElement();

        /// <inheritdoc />
        public override void WriteFullEndElement() => EndElement();

        /// <inheritdoc />
        public override void Flush() => EnsureOpen();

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
    }
}
