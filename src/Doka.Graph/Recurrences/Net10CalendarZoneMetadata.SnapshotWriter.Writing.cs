namespace Doka.Graph;

internal static partial class Net10CalendarZoneMetadata
{
    internal sealed partial class SnapshotWriter
    {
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
    }
}
