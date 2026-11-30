namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reads and owns bounded native scalar pages independently of logical graph participation.</summary>
internal static partial class MySqlGraphPhysicalSource
{
    /// <summary>Retains one complete native seek tuple independently of previously returned scalar pages.</summary>
    internal sealed class Cursor : IDisposable
    {
        private readonly MySqlGraphNativeProtectionRead.Comparison[] _comparisons;
        private readonly IProperty[] _properties;
        private ProviderPosition? _after;
        private bool _disposed;
        private bool _ended;
        private bool _reading;

        private Cursor(
            Range range,
            MySqlGraphMutationScope frame,
            IReadOnlyList<IProperty> selected,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison>? comparisons
        )
        {
            Range = range;
            Frame = frame;
            _properties = Projection(range, selected);

            _comparisons = comparisons
                    ?.Select(comparison => comparison with
                    {
                        Value = MySqlGraphProjection.Snapshot(comparison.ExpectedProperty, comparison.Value),
                    })
                    .ToArray()
                ?? [];
        }

        internal Range Range { get; }

        internal MySqlGraphMutationScope Frame { get; }

        /// <summary>Clears the retained seek tuple without changing the Host transaction or native locks.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (_after is not null)
            {
                _after.Clear();
                _after = null;
            }

            Frame.Execution.Release(1);
        }

        /// <summary>Creates a cursor only after validating its privately acquired actual range.</summary>
        internal static Cursor Create(
            Range range,
            MySqlGraphMutationScope frame,
            IReadOnlyList<IProperty> selected,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison>? comparisons
        )
        {
            range.RequireCurrent(frame);
            frame.Execution.Retain(1);

            try
            {
                return new Cursor(range, frame, selected, comparisons);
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

        /// <summary>Returns a closed bounded native page, or null after an actually observed empty result.</summary>
        internal async ValueTask<Page?> ReadAsync(
            int maximum,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
            Range.RequireCurrent(Frame);
            Frame.Validate(cancellationToken);

            if (_reading)
            {
                throw Invariant("A physical cursor cannot overlap its actual native page reads.");
            }

            if (_ended)
            {
                return null;
            }

            _reading = true;
            Page? page = null;
            Exception? failure = null;

            try
            {
                using var upper = await Page
                    .ReadMaximumAsync(Range, Frame, _after, cancellationToken)
                    .ConfigureAwait(false);

                if (upper is not null
                    && upper.CanAdvance)
                {
                    page = await Page
                        .ReadAsync(
                            Range,
                            Frame,
                            _properties,
                            _after,
                            maximum,
                            _comparisons,
                            upper,
                            cancellationToken)
                        .ConfigureAwait(false);
                }

                ObjectDisposedException.ThrowIf(_disposed, this);
                Range.RequireCurrent(Frame);
                Frame.Validate(cancellationToken);

                if (page is { Count: > 0 })
                {
                    if (_after is null)
                    {
                        _after = ProviderPosition.Capture(this, page, page.Count - 1);
                    }
                    else
                    {
                        _after.Replace(this, page, page.Count - 1);
                    }
                }
                else
                {
                    _ended = true;
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            _reading = false;

            if (failure is not null)
            {
                _ended = true;
                failure = MySqlGraphPhysicalSource.Dispose(Frame, page, failure);
                failure = MySqlGraphPhysicalSource.Dispose(Frame, this, failure);
                GraphReadCleanup.Throw(failure);
            }

            return page;
        }

        internal void RequirePosition(
            Page page
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Range.RequireCurrent(Frame);
            page.RequireOwner(Range, Frame);
        }
    }

    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Owns physical scalar rows with no compatibility with logical current-source pages.</summary>
    internal sealed class Page : IDisposable
    {
        private static readonly object s_nativeNull = new();
        private readonly int _comparisonCount;
        private readonly int _groupCount;
        private readonly bool _maximumRead;
        private readonly IProperty[] _properties;
        private readonly IProperty[] _providerProperties;
        private readonly List<Row> _rows = [];
        private bool _canAdvance;
        private bool _disposed;

        private Page(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty[] properties,
            int comparisonCount,
            int groupCount = 0,
            bool maximumRead = false
        )
        {
            Range = range;
            Frame = frame;
            _properties = properties;
            _comparisonCount = comparisonCount;
            _groupCount = groupCount;
            _maximumRead = maximumRead;
            _providerProperties = ProviderColumns(range.Table, properties)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        /// <summary>Gets the number of retained actual physical rows.</summary>
        internal int Count => _rows.Count;

        /// <summary>Reports the native upper row's comparison with the caller's previous position.</summary>
        internal bool CanAdvance
        {
            get
            {
                RequireMaximum(Frame, Range.Table);

                return _canAdvance;
            }
        }

        internal Range Range { get; }

        internal MySqlGraphMutationScope Frame { get; }

        /// <summary>Clears every owned row and releases its actual reservations even after cancellation.</summary>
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
                Array.Clear(_rows[index].Values);
                Array.Clear(_rows[index].ProviderValues);
            }

            _rows.Clear();
            Frame.Execution.Release(count + 1L);
        }

        internal static ValueTask<Page?> ReadAsync(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty[] properties,
            IReadOnlyList<object?>? after,
            int maximum,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            Page upper,
            CancellationToken cancellationToken
        ) => ReadCoreAsync(
            range,
            frame,
            properties,
            after,
            maximum,
            comparisons,
            null,
            maximumRead: false,
            upper: upper,
            cancellationToken);

        /// <summary>Owns only raw locator cells and the actual native continuation comparison.</summary>
        internal static ValueTask<Page?> ReadMaximumAsync(
            Range range,
            MySqlGraphMutationScope frame,
            IReadOnlyList<object?>? after,
            CancellationToken cancellationToken
        ) => ReadCoreAsync(
            range,
            frame,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            range.Table.Metadata.FindPrimaryKey()!.Properties.ToArray(),
            after,
            1,
            [],
            null,
            maximumRead: true,
            upper: null,
            cancellationToken);

        internal static ValueTask<Page?> ReadGroupsAsync(
            Range range,
            MySqlGraphMutationScope frame,
            PointBatch points,
            CancellationToken cancellationToken
        ) => ReadCoreAsync(
            range,
            frame,
            points.Properties,
            null,
            points.MaximumRows,
            [],
            points,
            maximumRead: false,
            upper: null,
            cancellationToken);

        /// <summary>Publishes rows only after their actual native producer closes and completes.</summary>
        private static async ValueTask<Page?> ReadCoreAsync(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty[] properties,
            IReadOnlyList<object?>? after,
            int maximum,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            PointBatch? points,
            bool maximumRead,
            Page? upper,
            CancellationToken cancellationToken
        )
        {
            range.RequireCurrent(frame);
            MySqlGraphNativeProtectionRead? read = null;
            Page? page = null;
            Exception? failure = null;

            try
            {
                read = true switch
                {
                    _ when points is not null => await range
                        .OpenNativePointsAsync(frame, properties, points.Groups, cancellationToken)
                        .ConfigureAwait(false),
                    _ when maximumRead => await range
                        .OpenNativeMaximumAsync(frame, after, cancellationToken)
                        .ConfigureAwait(false),
                    _ => await range
                        .OpenNativePageAsync(
                            frame,
                            properties,
                            after,
                            maximum,
                            comparisons,
                            upper ?? throw Invariant("The native page has no fresh upper locator."),
                            cancellationToken)
                        .ConfigureAwait(false),
                };

                var native = read.RequireNativeReader();

                while (await read
                    .ReadNativeAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    frame.Execution.AcquireTransition();
                    frame.Validate(cancellationToken);

                    if (page is null)
                    {
                        frame.Execution.Retain(1);

                        try
                        {
                            page = new Page(
                                range,
                                frame,
                                properties,
                                comparisons.Count,
                                points?.Groups.Length ?? 0,
                                maximumRead);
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

                    if (page.Count >= maximum)
                    {
                        throw Invariant("The actual physical page exceeded its sealed native row limit.");
                    }

                    page.Add(
                        native,
                        properties.Length
                        + comparisons.Count
                        + (points is null
                            ? 0
                            : 1),
                        points is null
                            ? -1
                            : properties.Length);

                    if (maximumRead)
                    {
                        if (native.FieldCount != properties.Length + page._providerProperties.Length + 1
                            || native.GetName(native.FieldCount - 1) != "__doka_advance")
                        {
                            throw Invariant("The native maximum lost its complete locator and continuation bit.");
                        }

                        page._canAdvance = native.GetBoolean(native.FieldCount - 1);
                    }
                }

                frame.Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(frame.Boundary, read, failure)
                .ConfigureAwait(false);

            if (failure is null)
            {
                try
                {
                    await (read ?? throw Invariant("The actual physical page producer is absent."))
                        .CompleteAsync(cancellationToken)
                        .ConfigureAwait(false);

                    range.RequireCurrent(frame);
                    frame.Validate(cancellationToken);
                }
                catch (Exception completion)
                {
                    failure = completion;
                }
            }

            if (failure is not null)
            {
                failure = MySqlGraphPhysicalSource.Dispose(frame, page, failure);
                GraphReadCleanup.Throw(failure);
            }

            return page;
        }

        /// <summary>Requires one genuine raw maximum on the same actual range and mutation frame.</summary>
        internal void RequireMaximum(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationTable table
        )
        {
            RequireOwner(Range, frame);

            if (!_maximumRead
                || Count != 1
                || !ReferenceEquals(table, Range.Table))
            {
                throw Invariant("The native upper bound is not this actual range's one fresh maximum.");
            }
        }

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

        private void RequireCurrent()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Range.RequireCurrent(Frame);
        }

        private readonly record struct Row(
            object?[] Values,
            object?[] ProviderValues,
            Type[] ProviderTypes,
            ulong Matches
        );
    }
}
