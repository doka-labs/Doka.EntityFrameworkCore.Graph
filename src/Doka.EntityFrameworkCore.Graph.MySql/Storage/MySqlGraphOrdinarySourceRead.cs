namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns closed ordinary-query execution and native scalars before any model reader customization.</summary>
internal static class MySqlGraphOrdinarySourceRead
{
    /// <summary>Consumes one prepared query and publishes only an original-native, completely closed page.</summary>
    internal static ValueTask<Page?> OpenAsync(
        MySqlGraphDirectQuery query,
        CancellationToken cancellationToken
    ) => Page.ReadAsync(query, cancellationToken);

    /// <summary>Streams the sole original-native operational sequence before a point relation is admitted.</summary>
    internal static async ValueTask ValidatePointsAsync(
        MySqlGraphDirectQuery.PointRelation relation,
        CancellationToken cancellationToken
    )
    {
        var frame = relation.Frame;
        using var loan = frame.BeginNativeScalarObservation(cancellationToken);
        using var concurrency = EnterConcurrency(frame);
        RelationalDataReader? reader = null;
        MySqlDataReader? original = null;
        Exception? failure = null;

        try
        {
            relation.RequireCurrent();
            var dispatched = await MySqlGraphCommand
                .ReadOrdinaryPointsAsync(relation, cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            relation.RequireCurrent();
            var native = dispatched.NativeReader
                ?? throw Unqualified(
                    "The point relation requires its genuine original native sequence reader.");

            original = native;

            var carrier = native.FieldCount == 1
                ? native.GetFieldType(0)
                : null;

            if (native.FieldCount != 1
                || (carrier != typeof(long)
                    && (carrier != typeof(int)
                        || !StringComparer.Ordinal.Equals(native.GetDataTypeName(0), "INT")))
                || !StringComparer.Ordinal.Equals(native.GetName(0), relation.SequenceName))
            {
                throw Unqualified("The native point witness differs from its closed sequence layout.");
            }

            var count = 0;

            while (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                loan.RequireScalarCurrent(frame, cancellationToken);
                frame.Execution.AcquireTransition();

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                if (count >= relation.ExpectedCount
                    || native.IsDBNull(0)
                    || native.GetInt64(0) != count)
                {
                    throw Unqualified("The native point relation has missing, extra or nonunique page ordinals.");
                }

                count++;
            }

            if (count != relation.ExpectedCount
                || await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unqualified("The native point relation lost its exact complete page sequence.");
            }

            relation.RequireCurrent();
            loan.RequireScalarCurrent(frame, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        if (failure is null
            && original is { IsClosed: false })
        {
            failure = Unqualified("The point witness cleanup did not close its original native reader.");
        }

        GraphReadCleanup.Throw(failure);
        loan.RequireScalarCurrent(frame, cancellationToken);
        relation.RequireCurrent();
    }

    private static ConcurrencyDetectorCriticalSectionDisposer? EnterConcurrency(
        MySqlGraphMutationScope frame
    )
    {
        var options = frame
            .Lease
            .Context
            .GetService<IDbContextOptions>()
            .FindExtension<CoreOptionsExtension>();

        return options?.ThreadSafetyChecksEnabled is not false
            ? frame
                .Lease
                .Context
                .GetService<IConcurrencyDetector>()
                .EnterCriticalSection()
            : null;
    }

    private static void ValidateLayout(
        MySqlGraphDirectQuery query,
        MySqlDataReader reader
    )
    {
        var staged = query.ObservedRelation;

        if (reader.FieldCount
            != query.Origins.Count
            + query.Models.Count
            + (staged is null
                ? 0
                : 1)
            || query.Properties.Count != query.UseOrdinals.Count)
        {
            throw Unqualified("The native source differs from its closed direct-column layout.");
        }

        ValidateStageLayout(query, reader, staged);
        ValidateModelFields(query, reader);
        ValidateOriginFields(query, reader, staged);
        ValidateSourceUses(query, staged);
    }

    /// <summary>Checks operational stage sequencing independently of origin and model field carriers.</summary>
    private static void ValidateStageLayout(
        MySqlGraphDirectQuery query,
        MySqlDataReader reader,
        MySqlGraphObservedRelation? staged
    )
    {
        if (staged is not null)
        {
            var sequence = query.StageSequence;

            if (query.Models.Count != 0
                || sequence is null
                || sequence.ClrType != typeof(long)
                || !NativeSequence(reader, query.Origins.Count, sequence.Name))
            {
                throw Unqualified("The observed stage lost its closed operational sequence projection.");
            }

            RequireStageFields(query.Frame, query.Definition, query.Source, query.Properties, staged, staged.Domains);
        }
        else if (query.StageSequence is not null)
        {
            throw Unqualified("An ordinary source cannot manufacture an observed-stage sequence.");
        }
    }

    /// <summary>Checks the closed model projection against its actual mapped field names and ordinals.</summary>
    private static void ValidateModelFields(
        MySqlGraphDirectQuery query,
        MySqlDataReader reader
    )
    {
        // WHY: ValidateLayout checks query.Models in stored order and stops at the first invalid coordinate.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < query.Models.Count; index++)
        {
            var model = query.Models[index];

            if (model.Ordinal != query.Origins.Count + index
                || !StringComparer.Ordinal.Equals(reader.GetName(model.Ordinal), model.ExpectedName)
                || !ReferenceEquals(model.Property.DeclaringType.Model, query.Source.Metadata.Model))
            {
                throw Unqualified("An ordinary model field differs from its closed direct-column layout.");
            }
        }
    }

    /// <summary>Checks native wire carriers and their actual binary column witnesses.</summary>
    private static void ValidateOriginFields(
        MySqlGraphDirectQuery query,
        MySqlDataReader reader,
        MySqlGraphObservedRelation? staged
    )
    {
        for (var index = 0; index < query.Origins.Count; index++)
        {
            var origin = query.Origins[index];

            var actual = reader.GetFieldType(index);
            var binaryGuid = BinaryGuid(origin);
            var nativeBytes = origin.Kind is MySqlGraphDirectQuery.Carrier.Native
                && origin.WireType == typeof(byte[])
                && actual == typeof(Guid);

            if (origin.Ordinal != index
                || !StringComparer.Ordinal.Equals(reader.GetName(index), origin.ExpectedName)
                || (actual != origin.WireType && !(binaryGuid && actual == typeof(byte[])) && !nativeBytes)
                || origin.TransportMapping.ClrType != origin.WireType
                || (origin.Kind == MySqlGraphDirectQuery.Carrier.Int64 && origin.WireType != typeof(long))
                || (origin.Kind == MySqlGraphDirectQuery.Carrier.Text && origin.WireType != typeof(string))
                || origin.Kind is not (MySqlGraphDirectQuery.Carrier.Native
                    or MySqlGraphDirectQuery.Carrier.Int64
                    or MySqlGraphDirectQuery.Carrier.Text))
            {
                throw Unqualified(
                    "An ordinary source field differs from its qualified native wire carrier: "
                    + origin.Property.DeclaringType.Name
                    + "."
                    + origin.Property.Name
                    + " at "
                    + index.ToString(CultureInfo.InvariantCulture)
                    + "; name="
                    + reader.GetName(index)
                    + "; expectedName="
                    + origin.ExpectedName
                    + "; actualType="
                    + actual.FullName
                    + "; wireType="
                    + origin.WireType.FullName
                    + "; mappingType="
                    + origin.TransportMapping.ClrType.FullName
                    + ".");
            }

            if (nativeBytes)
            {
                if (staged is not null)
                {
                    MySqlGraphNativeBinaryCarrier.RequireStageLayout(
                        query.Frame,
                        staged,
                        staged.Domains,
                        origin,
                        StageCarrier(staged, origin.Property),
                        reader);
                }
                else
                {
                    var columns = query.SourceColumns
                        ?? throw Unqualified("The original binary source requires its held native column witness.");

                    MySqlGraphNativeBinaryCarrier.RequireLayout(
                        query.Frame,
                        query.Definition,
                        query.Source,
                        origin,
                        columns,
                        reader);
                }
            }
        }
    }

    /// <summary>Checks each property use against the actual physical locator and origin inventory.</summary>
    private static void ValidateSourceUses(
        MySqlGraphDirectQuery query,
        MySqlGraphObservedRelation? staged
    )
    {
        var locator = MySqlGraphSourceQuery.Locator(query.Source);

        for (var index = 0; index < query.Properties.Count; index++)
        {
            var ordinal = query.UseOrdinals[index];

            if (ordinal < 0
                || ordinal >= query.Origins.Count
                || !ReferenceEquals(query.Properties[index].DeclaringType.Model, query.Frame.Lease.Context.Model))
            {
                throw Unqualified("A native source use lost its exact current mapped origin.");
            }

            if (staged is null
                && locator.Contains(query.Properties[index])
                && !MySqlGraphIdentityFacts.PhysicalProviderSeekMapping(
                    query
                        .Properties[index]
                        .GetRelationalTypeMapping(),
                    query.Origins[ordinal].WireType))
            {
                throw Unqualified("The original native locator carrier is outside its qualified physical profile.");
            }
        }
    }

    private static bool NativeSequence(
        MySqlDataReader reader,
        int ordinal,
        string name
    )
    {
        var type = reader.GetFieldType(ordinal);

        return StringComparer.Ordinal.Equals(reader.GetName(ordinal), name)
            && (type == typeof(long)
                || (type == typeof(int)
                    && StringComparer.Ordinal.Equals(reader.GetDataTypeName(ordinal), "INT")));
    }

    private static IProperty StageCarrier(
        MySqlGraphObservedRelation relation,
        IProperty property
    )
    {
        // WHY: Return the copied carrier for the first reference-equal origin in the captured stage layout.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var fieldIndex = 0; fieldIndex < relation.Layout.Fields.Count; fieldIndex++)
        {
            var field = relation.Layout.Fields[fieldIndex];

            if (ReferenceEquals(field.Origin, property))
            {
                return field.Carrier;
            }
        }

        throw Unqualified("The observed stage has no copied field for this original source property.");
    }

    private static void RequireStageFields(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> properties,
        MySqlGraphObservedRelation relation,
        MySqlGraphNativeColumnFacts.StageDomains domains
    )
    {
        relation.RequireCurrent(frame, definition);

        if (!ReferenceEquals(relation.Layout.Source, source)
            || !ReferenceEquals(relation.Domains, domains))
        {
            throw Unqualified("The observed native stage belongs to another source or copied-domain witness.");
        }

        // WHY: Require each selected stage field against the same borrowed source-column owner.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < properties.Count; index++)
        {
            var property = properties[index];
            _ = domains.RequireField(
                frame,
                relation.Binding,
                domains.Table,
                relation.Layout,
                property,
                StageCarrier(relation, property));
        }
    }

    private static bool BinaryGuid(
        MySqlGraphDirectQuery.Origin origin
    ) => origin.WireType == typeof(Guid)
        && MySqlGraphIdentityFacts.ScalarTypeNameBase(origin.Property.GetRelationalTypeMapping())
            is "binary" or "varbinary"
        && (origin.Property.GetRelationalTypeMapping()
                .Converter?.ProviderClrType
            ?? origin.Property.GetRelationalTypeMapping()
                .ClrType)
        == typeof(Guid);

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Owns a completed native sidecar independently of its consumed query and reader buffers.</summary>
    internal sealed class Page : IDisposable
    {
        private readonly GraphModelDescriptor _definition;
        private readonly MySqlGraphNativeReadDependency _dependency;
        private readonly int[] _locatorOrdinals;
        private readonly List<object?[]>? _modelRows;
        private readonly IReadOnlyList<MySqlGraphDirectQuery.ModelOrigin> _models;
        private readonly IReadOnlyList<MySqlGraphDirectQuery.Origin> _origins;
        private readonly IReadOnlyList<IProperty> _properties;
        private readonly List<object?[]> _rows = [];
        private readonly IReadOnlyList<int> _useOrdinals;
        private bool _disposed;
        private bool _modelRowsTaken;

        private Page(
            MySqlGraphDirectQuery query
        )
        {
            Frame = query.Frame;
            Source = query.Source;
            _definition = query.Definition;
            SourceColumns = query.SourceColumns;
            CurrentView = query.CurrentView;
            _origins = query.Origins;
            _properties = query.Properties;
            _useOrdinals = query.UseOrdinals;
            _models = query.Models;
            _dependency = query.Dependency;
            _modelRows = _models.Count == 0
                ? null
                : [];

            var locator = MySqlGraphSourceQuery.Locator(query.Source);
            _locatorOrdinals = new int[locator.Count];

            for (var index = 0; index < locator.Count; index++)
            {
                var use = -1;

                for (var position = 0; position < _properties.Count; position++)
                {
                    if (ReferenceEquals(_properties[position], locator[index]))
                    {
                        use = position;

                        break;
                    }
                }

                if (use < 0)
                {
                    throw Unqualified("The native page lost a complete actual locator property use.");
                }

                _locatorOrdinals[index] = _useOrdinals[use];
            }

            Capacity = query.Maximum;
        }

        private Page(
            MySqlGraphDirectQuery query,
            MySqlGraphObservedRelation relation,
            MySqlGraphNativeColumnFacts.StageDomains domains
        ) : this(query)
        {
            ObservedRelation = relation;
            StageDomains = domains;
        }

        internal int Count => _rows.Count;
        internal int Capacity { get; }
        internal MySqlGraphMutationScope Frame { get; }

        internal GraphSourceDescriptor Source { get; }

        internal MySqlGraphNativeColumnFacts.ProtectedColumns? SourceColumns { get; }

        internal MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? CurrentView { get; }

        internal MySqlGraphObservedRelation? ObservedRelation { get; }

        internal MySqlGraphNativeColumnFacts.StageDomains? StageDomains { get; }

        internal MySqlGraphNativeReadDependency Dependency => _dependency;

        /// <summary>Clears native values and returns exactly this completed page's reservations.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            var count = _rows.Count;

            for (var index = 0; index < count; index++)
            {
                Array.Clear(_rows[index]);

                if (_modelRows is not null)
                {
                    Array.Clear(_modelRows[index]);
                }
            }

            _rows.Clear();
            _modelRows?.Clear();
            Frame.Execution.Release(count + 1L);
        }

        private static Page FromStage(
            MySqlGraphDirectQuery query
        )
        {
            var relation = query.ObservedRelation
                ?? throw Unqualified("The native stage requires its actual published copied population.");

            var domains = relation.Domains;
            RequireStageFields(query.Frame, query.Definition, query.Source, query.Properties, relation, domains);

            if (query.StageSequence is null
                || query.Models.Count != 0
                || query.CurrentView is not null)
            {
                throw Unqualified("The observed stage cannot substitute an ordinary current-source owner.");
            }

            // WHY: Source properties are semantic tags. Actual lineage is this owned stage and copied-field proof.
            return new Page(query, relation, domains);
        }

        internal static async ValueTask<Page?> ReadAsync(
            MySqlGraphDirectQuery query,
            CancellationToken cancellationToken
        )
        {
            var frame = query.Frame;
            MySqlGraphMutationScope.NativeObservation? loan = null;
            ConcurrencyDetectorCriticalSectionDisposer? concurrency = null;
            RelationalDataReader? reader = null;
            MySqlDataReader? original = null;
            Page? page = null;
            Exception? failure = null;

            try
            {
                try
                {
                    loan = frame.BeginNativeScalarObservation(cancellationToken);
                    concurrency = EnterConcurrency(frame);
                    var dispatched = await MySqlGraphCommand
                        .ReadOrdinarySourceAsync(query, cancellationToken)
                        .ConfigureAwait(false);

                    reader = dispatched.Reader;
                    query.RequireDependency();
                    query.RequireSourceColumns();
                    var native = dispatched.NativeReader
                        ?? throw Unqualified(
                            "The ordinary source requires its genuine original native reader.");

                    original = native;
                    ValidateLayout(query, native);
                    loan
                        .GetValueOrDefault()
                        .RequireScalarCurrent(frame, cancellationToken);

                    while (await native
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                    {
                        loan
                            .GetValueOrDefault()
                            .RequireScalarCurrent(frame, cancellationToken);

                        if (query.Maximum == 0)
                        {
                            throw frame.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
                        }

                        frame.Execution.AcquireTransition();

                        if (page is null)
                        {
                            frame.Execution.Retain(1);

                            try
                            {
                                page = query.ObservedRelation is null
                                    ? new Page(query)
                                    : FromStage(query);
                            }
                            catch (Exception primary)
                            {
                                GraphReadCleanup.Throw(
                                    MySqlGraphMutationCleanup.Release(
                                        frame.Boundary,
                                        frame.Execution,
                                        1,
                                        primary));

                                throw;
                            }
                        }

                        page.Add(native);
                    }

                    if (await native
                        .NextResultAsync(cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Unqualified("The closed ordinary source returned an additional native result.");
                    }

                    query.RequireDependency();
                    query.RequireSourceColumns();
                    loan
                        .GetValueOrDefault()
                        .RequireScalarCurrent(frame, cancellationToken);
                }
                catch (Exception primary)
                {
                    failure = primary;
                }

                failure = await MySqlGraphMutationCleanup
                    .DisposeAsync(frame.Boundary, reader, failure)
                    .ConfigureAwait(false);

                if (failure is null
                    && original is { IsClosed: false })
                {
                    failure = Unqualified("The ordinary source cleanup did not close its original native reader.");
                }

                var queryCleanup = GraphReadCleanup.Capture(query, null);

                if (queryCleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, queryCleanup);
                }

                if (failure is null)
                {
                    try
                    {
                        loan
                            .GetValueOrDefault()
                            .RequireScalarCurrent(frame, cancellationToken);

                        query.RequireDependency();
                        query.RequireSourceColumns();
                    }
                    catch (Exception validation)
                    {
                        failure = validation;
                    }
                }

                if (failure is not null)
                {
                    var cleanup = GraphReadCleanup.Capture(page, null);

                    if (cleanup is not null)
                    {
                        failure = MySqlGraphMutationCleanup.Append(frame.Boundary, failure, cleanup);
                    }

                    GraphReadCleanup.Throw(failure);
                }

                return page;
            }
            finally
            {
                concurrency?.Dispose();
                loan?.Dispose();
            }
        }

        /// <summary>Requires the actual source, frame and native epoch that produced this undisposed page.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(frame, Frame)
                || !ReferenceEquals(source, Source))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The ordinary native page belongs to another actual frame or source.");
            }

            frame.Validate(CancellationToken.None);
            _dependency.RequireCurrent();
            SourceColumns?.RequireCurrent(frame);
            CurrentView?.RequireCurrent(frame, _definition, source);

            if (ObservedRelation is { } relation
                && StageDomains is { } domains)
            {
                RequireStageFields(frame, _definition, source, _properties, relation, domains);
            }
        }

        /// <summary>Requires the exact published copied population behind this native stage page.</summary>
        internal void RequireObservedOwner(
            MySqlGraphObservedRelation relation
        )
        {
            RequireCurrent(Frame, Source);

            if (!ReferenceEquals(ObservedRelation, relation)
                || StageDomains is null)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.StateInvariantViolation,
                    "The native page belongs to another actual observed population.");
            }
        }

        /// <summary>Reads only the genuine stage's operational sequence, without creating a row operand.</summary>
        internal long StageSequence(
            int row
        )
        {
            RequireCurrent(Frame, Source);
            ArgumentOutOfRangeException.ThrowIfNegative(row);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, _rows.Count);

            return ObservedRelation is not null && _rows[row][_origins.Count] is long sequence
                ? sequence
                : throw Unqualified("The ordinary native page has no observed-stage sequence.");
        }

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

        /// <summary>Transfers the model view of these same logical rows without another reservation.</summary>
        internal MySqlGraphRows<object?[]> TakeModelRows() => MySqlGraphRows<object?[]>.FromNativePage(this);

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
