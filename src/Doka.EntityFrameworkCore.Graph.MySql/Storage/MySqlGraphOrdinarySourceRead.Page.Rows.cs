namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphOrdinarySourceRead
{
    internal sealed partial class Page
    {
        private void Add(
            MySqlDataReader native
        )
        {
            if (_rows.Count >= Capacity)
            {
                throw Unqualified("The closed ordinary native page exceeded its finite row bound.");
            }

            Frame.Execution.Retain(1);
            object?[]? values = null;
            object?[]? models = null;
            var position = _rows.Count;

            try
            {
                if (ObservedRelation is { } staged
                    && StageDomains is { } stageDomains)
                {
                    RequireStageFields(Frame, _definition, Source, _properties, staged, stageDomains);
                }

                values = new object?[_origins.Count
                    + (ObservedRelation is null
                        ? 0
                        : 1)];

                CaptureOriginValues(native, values);

                CaptureStageSequence(native, values, position);

                if (_modelRows is not null)
                {
                    models = new object?[_models.Count + 1];

                    for (var index = 0; index < _models.Count; index++)
                    {
                        var model = _models[index];
                        models[index] = MySqlGraphValueReader.ReadModel(
                            native,
                            model.Ordinal,
                            model.Property.GetRelationalTypeMapping(),
                            model.ModelType,
                            model.SqlNullable);
                    }

                    models[^1] = position;
                }

                _rows.Add(values);
                _modelRows?.Add(models!);
            }
            catch (Exception primary)
            {
                if (_rows.Count > position)
                {
                    _rows.RemoveAt(position);
                }

                if (_modelRows is { } modelRows
                    && modelRows.Count > position)
                {
                    modelRows.RemoveAt(position);
                }

                if (values is not null)
                {
                    Array.Clear(values);
                }

                if (models is not null)
                {
                    Array.Clear(models);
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

        /// <summary>Copies native-origin values into caller buffers and preserves failure cleanup ownership.</summary>
        private void CaptureOriginValues(
            MySqlDataReader native,
            object?[] values
        )
        {
            for (var index = 0; index < _origins.Count; index++)
            {
                var origin = _origins[index];
                var nativeBytes = origin.Kind is MySqlGraphDirectQuery.Carrier.Native
                    && origin.WireType == typeof(byte[])
                    && native.GetFieldType(index) == typeof(Guid);

                object? value;

                if (native.IsDBNull(index))
                {
                    value = null;
                }
                else if (nativeBytes)
                {
                    if (ObservedRelation is { } relation
                        && StageDomains is { } domains)
                    {
                        value = MySqlGraphNativeBinaryCarrier.ReadStage(
                            Frame,
                            relation,
                            domains,
                            origin,
                            StageCarrier(relation, origin.Property),
                            native);
                    }
                    else
                    {
                        var columns = SourceColumns
                            ?? throw Unqualified("The native binary column witness was released.");

                        value = MySqlGraphNativeBinaryCarrier.Read(
                            Frame,
                            _definition,
                            Source,
                            origin,
                            columns,
                            native);
                    }
                }
                else
                {
                    value = BinaryGuid(origin)
                        ? native.GetGuid(index)
                        : native.GetValue(index);
                }

                if (value is null
                    && (!origin.IsNullable || Array.IndexOf(_locatorOrdinals, index) >= 0))
                {
                    throw Unqualified("A native source scalar violates its physical nullability qualification.");
                }

                if (!MySqlGraphNativeParameter.Supports(value))
                {
                    throw Unqualified("The native source returned an unsupported scalar representation.");
                }

                // WHY: GetBytes returns this producer's fresh buffer; it has no Host alias to detach.
                values[index] = nativeBytes
                    ? value
                    : MySqlGraphNativeParameter.SnapshotNative(value);
            }
        }

        /// <summary>Checks and captures the stage's strictly increasing published operational sequence.</summary>
        private void CaptureStageSequence(
            MySqlDataReader native,
            object?[] values,
            int position
        )
        {
            if (ObservedRelation is { } stage)
            {
                var ordinal = _origins.Count;

                if (native.IsDBNull(ordinal))
                {
                    throw Unqualified("The observed-stage operational sequence cannot be NULL.");
                }

                var sequence = native.GetInt64(ordinal);

                if (sequence <= 0
                    || sequence > stage.Count
                    || (position > 0 && sequence <= (long)_rows[position - 1][ordinal]!))
                {
                    throw Unqualified("The observed-stage sequence is outside its published ordered population.");
                }

                values[ordinal] = sequence;
            }
        }

        /// <summary>Allows only the native-backed row factory to claim this exact model list once.</summary>
        internal List<object?[]> ClaimModelRows()
        {
            RequireCurrent(Frame, Source);

            if (_modelRows is null
                || _modelRowsTaken
                || _modelRows.Count != _rows.Count)
            {
                throw Unqualified("The genuine native page has no unclaimed corresponding model row view.");
            }

            _modelRowsTaken = true;

            return _modelRows;
        }

        /// <summary>Transports only this genuine page's requested actual origin, including alias uses.</summary>
        internal MySqlGraphPhysicalSource.ProviderOperand ProviderOperand(
            int row,
            IProperty property
        ) => MySqlGraphPhysicalSource.ProviderOperand.Observe(this, row, property);

        internal (object? Value, RelationalTypeMapping Mapping, bool IsNullable) ProviderValue(
            int row,
            IProperty property
        )
        {
            RequireCurrent(Frame, Source);
            ArgumentOutOfRangeException.ThrowIfNegative(row);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, _rows.Count);

            for (var index = 0; index < _properties.Count; index++)
            {
                if (ReferenceEquals(_properties[index], property))
                {
                    var ordinal = _useOrdinals[index];
                    var origin = _origins[ordinal];

                    return (MySqlGraphNativeParameter.SnapshotNative(_rows[row][ordinal]),
                        origin.TransportMapping, origin.IsNullable);
                }
            }

            throw Unqualified("The native page did not observe the requested source-property use.");
        }
    }
}
