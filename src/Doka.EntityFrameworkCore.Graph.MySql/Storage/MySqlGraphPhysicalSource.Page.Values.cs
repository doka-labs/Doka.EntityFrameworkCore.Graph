namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphPhysicalSource
{
    internal sealed partial class Page
    {
        /// <summary>Reads one selected actual mapped value without deriving a logical identity.</summary>
        internal object? Value(
            int row,
            IProperty property
        )
        {
            RequireCurrent();

            if (_maximumRead)
            {
                throw Invariant("A native upper locator does not publish decoded model values.");
            }

            var ordinal = Array.IndexOf(_properties, property);

            if (ordinal < 0)
            {
                throw Invariant("The requested physical scalar was not selected by this page.");
            }

            return _rows[row]
                .Values[ordinal];
        }

        /// <summary>Reads original native NULL provenance without authorizing scalar transport.</summary>
        internal bool IsNull(
            int row,
            IProperty property,
            MySqlGraphMutationScope frame
        )
        {
            RequireCurrent();

            if (!ReferenceEquals(Frame, frame))
            {
                throw Invariant("The native NULL observation belongs to another actual frame.");
            }

            var ordinal = Array.IndexOf(_properties, property);

            if (ordinal < 0)
            {
                throw Invariant("The native NULL observation requires its actual selected property.");
            }

            return ReferenceEquals(
                _rows[row]
                    .ProviderValues[ordinal],
                s_nativeNull);
        }

        /// <summary>Reads one native mapped comparison from the genuine original driver result.</summary>
        internal bool Comparison(
            int row,
            int comparisonIndex
        )
        {
            RequireCurrent();

            if ((uint)comparisonIndex >= (uint)_comparisonCount)
            {
                throw new ArgumentOutOfRangeException(nameof(comparisonIndex));
            }

            return (bool)_rows[row]
                .Values[_properties.Length + comparisonIndex]!;
        }

        /// <summary>Tests the genuine native membership bit for one requested physical point group.</summary>
        internal bool Matches(
            int row,
            int groupIndex
        )
        {
            RequireCurrent();

            if ((uint)groupIndex >= (uint)_groupCount)
            {
                throw new ArgumentOutOfRangeException(nameof(groupIndex));
            }

            return (_rows[row].Matches & (1UL << groupIndex)) != 0;
        }

        /// <summary>Transports a genuine observed native coordinate without model re-encoding.</summary>
        internal ProviderOperand ReadProviderOperand(
            int row,
            IProperty property
        ) => ProviderOperand.Observe(this, row, property);

        internal void RequireOwner(
            Range range,
            MySqlGraphMutationScope frame
        )
        {
            RequireCurrent();

            if (!ReferenceEquals(Range, range)
                || !ReferenceEquals(Frame, frame))
            {
                throw Invariant("The native scalar page belongs to another physical range or frame.");
            }
        }

        internal (object? Value, RelationalTypeMapping Mapping) ProviderValue(
            int row,
            IProperty property
        )
        {
            RequireCurrent();
            var ordinal = Array.IndexOf(_properties, property);

            if (ordinal < 0)
            {
                throw Unsupported("The selected scalar has no observed closed native carrier in this page.");
            }

            if (_rows[row]
                    .ProviderTypes[ordinal]
                == typeof(void))
            {
                throw Unsupported("The driver-normalized scalar has no observed lossless native operand.");
            }

            var value = _rows[row]
                .ProviderValues[ordinal];

            var mapping = Range.CurrentProviderMapping(
                property,
                _rows[row]
                    .ProviderTypes[ordinal]);

            return (ReferenceEquals(value, s_nativeNull)
                ? null
                : value, mapping);
        }

        private void Add(
            MySqlDataReader native,
            int rawStart,
            int maskOrdinal
        )
        {
            Frame.Execution.Retain(1);
            object?[]? values = null;
            object?[]? provider = null;

            try
            {
                provider = new object?[_properties.Length];
                var types = new Type[_properties.Length];

                CaptureProviderValues(native, rawStart, provider, types);

                values = _maximumRead
                    ? []
                    : new object?[_properties.Length + _comparisonCount];

                CaptureModelValues(native, values);

                var matches = maskOrdinal < 0
                    ? 0
                    : native.GetUInt64(maskOrdinal);

                if (_groupCount != 0
                    && (matches == 0 || (_groupCount < 64 && matches >> _groupCount != 0)))
                {
                    throw Invariant("The actual native point result has an invalid complete-group membership mask.");
                }

                _rows.Add(new Row(values, provider, types, matches));
            }
            catch (Exception primary)
            {
                if (values is not null)
                {
                    Array.Clear(values);
                }

                if (provider is not null)
                {
                    Array.Clear(provider);
                }

                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        Frame.Boundary,
                        Frame.Execution,
                        1,
                        primary));

                throw;
            }
        }

        /// <summary>Decodes native carriers into caller-owned arrays so partial failures remain clearable.</summary>
        private void CaptureProviderValues(
            MySqlDataReader native,
            int rawStart,
            object?[] provider,
            Type[] types
        )
        {
            for (var index = 0; index < provider.Length; index++)
            {
                var property = _properties[index];
                var rawIndex = Array.IndexOf(_providerProperties, property);
                var isNull = native.IsDBNull(
                    rawIndex < 0
                        ? index
                        : rawStart + rawIndex);

                if (rawIndex < 0)
                {
                    types[index] = typeof(void);
                    provider[index] = isNull
                        ? s_nativeNull
                        : null;

                    continue;
                }

                var cell = ReadProvider(
                    native,
                    rawStart + rawIndex,
                    property,
                    Range.Table.Metadata.FindPrimaryKey()!.Properties.Contains(property));

                if (cell.Carrier == typeof(void))
                {
                    types[index] = typeof(void);
                    provider[index] = isNull
                        ? s_nativeNull
                        : null;

                    continue;
                }

                if (cell.Value is null
                    && Range.Table.Metadata.FindPrimaryKey()!.Properties.Contains(property))
                {
                    throw Invariant("An actual native physical primary-key coordinate cannot be NULL.");
                }

                var mapping = Range.CurrentProviderMapping(property, cell.Carrier);
                provider[index] = isNull
                    ? s_nativeNull
                    : GraphHostProofValueSnapshots.Snapshot(mapping.ProviderValueComparer, cell.Value);

                types[index] = cell.Carrier;
            }
        }

        /// <summary>Copies mapped values and comparison bits without transferring their cleanup ownership.</summary>
        private void CaptureModelValues(
            MySqlDataReader native,
            object?[] values
        )
        {
            for (var index = 0; !_maximumRead && index < _properties.Length; index++)
            {
                var property = _properties[index];
                values[index] = MySqlGraphProjection.Snapshot(
                    property,
                    MySqlGraphValueReader.ReadValue(native, index, property.GetRelationalTypeMapping()));
            }

            for (var index = 0; index < _comparisonCount; index++)
            {
                values[_properties.Length + index] = native.GetBoolean(_properties.Length + index);
            }
        }
    }
}
