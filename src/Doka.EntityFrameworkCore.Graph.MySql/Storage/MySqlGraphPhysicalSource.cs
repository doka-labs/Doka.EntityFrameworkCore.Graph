using System.Collections;

namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns actual physical ranges and bounded scalar pages on an existing mutation frame.</summary>
/// <remarks>These handles confer neither logical participation nor proof or domain permissions.</remarks>
internal static class MySqlGraphPhysicalSource
{
    private const int MaximumPointGroups = 64;

    /// <summary>Drains and closes a genuine native range before publishing any bounded-page capability.</summary>
    internal static ValueTask<Range> AcquireAsync(
        MySqlGraphMutationScope frame,
        IEntityType metadata,
        IReadOnlyDictionary<IProperty, object?> prefix,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<IProperty, object?>? alternative = null
    ) => Range.AcquireAsync(frame, metadata, prefix, alternative, cancellationToken);

    /// <summary>Orders the exact additional native scalars beside the unchanged decoded projection.</summary>
    internal static IReadOnlyList<IProperty> ProviderColumns(
        MySqlGraphMutationTable table,
        IReadOnlyList<IProperty> properties
    ) => properties
        .Where(property => CarrierHint(property.GetRelationalTypeMapping()) != typeof(void))
        .Concat(table.Metadata.FindPrimaryKey()!.Properties)
        .Distinct()
        .ToArray();

    private static IProperty[] Projection(
        Range range,
        IReadOnlyList<IProperty> selected
    )
    {
        var properties = selected
            .Concat(range.Table.Metadata.FindPrimaryKey()!.Properties)
            .Distinct()
            .ToArray();

        if (properties.Any(property => !range.Table.Properties.Contains(property))
            || properties
                .Select(property => property.GetColumnName(range.Table.Store))
                .Distinct(StringComparer.Ordinal)
                .Count()
            != properties.Length)
        {
            throw Invariant("A physical projection requires unambiguous actual mapped scalar columns.");
        }

        return properties;
    }

    private static Type CarrierHint(
        RelationalTypeMapping mapping
    ) => MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping) switch
    {
        "char" or "varchar" or "uuid" => typeof(string),
        "binary" or "varbinary" => (mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(Guid)
            ? typeof(Guid)
            : typeof(byte[]),
        "tinyint" => typeof(long),
        "smallint" => typeof(short),
        "mediumint" or "int" or "integer" => typeof(int),
        "bigint" => typeof(long),
        "decimal" or "numeric" => typeof(decimal),
        _ => typeof(void),
    };

    private static (object? Value, Type Carrier) ReadProvider(
        MySqlDataReader native,
        int ordinal,
        IProperty property,
        bool primaryKey
    )
    {
        var mapping = property.GetRelationalTypeMapping();
        var storeType = MySqlGraphIdentityFacts.ScalarTypeNameBase(mapping);
        var isNull = native.IsDBNull(ordinal);

        if (storeType is "tinyint" && primaryKey)
        {
            // WHY: This typed CAST(column AS SIGNED) ordinal exposes values discarded by the
            // driver's Boolean adapter. The original column still feeds the unchanged model decoder.
            return (isNull
                ? null
                : native.GetInt64(ordinal), typeof(long));
        }

        if (storeType is "tinyint"
            && native.GetFieldType(ordinal) == typeof(bool))
        {
            return (null, typeof(void));
        }

        if (storeType is "char" or "varchar" or "uuid")
        {
            return (isNull
                ? null
                : native.GetString(ordinal), typeof(string));
        }

        if (storeType is "binary" or "varbinary")
        {
            if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) == typeof(Guid))
            {
                return (isNull
                    ? null
                    : native.GetGuid(ordinal), typeof(Guid));
            }

            if (isNull)
            {
                return (null, typeof(byte[]));
            }

            var length = native.GetBytes(ordinal, 0, null, 0, 0);

            if (length > int.MaxValue)
            {
                throw Unsupported("The native binary coordinate exceeds the bounded scalar profile.");
            }

            var bytes = new byte[(int)length];

            if (native.GetBytes(ordinal, 0, bytes, 0, bytes.Length) != length)
            {
                throw Invariant("The actual native binary coordinate was not read completely.");
            }

            return (bytes, typeof(byte[]));
        }

        var carrier = native.GetFieldType(ordinal);

        return (isNull
            ? null
            : native.GetValue(ordinal), carrier);
    }

    internal static RelationalTypeMapping ProviderMapping(
        IProperty property,
        Type carrier
    )
    {
        var mapping = property.GetRelationalTypeMapping();

        if (!MySqlGraphIdentityFacts.PhysicalProviderSeekMapping(mapping, carrier))
        {
            throw Unsupported("The actual native scalar carrier has no qualified physical profile.");
        }

        return MySqlGraphNativeScalarMapping.Create(property, carrier);
    }

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private static Exception? Dispose(
        MySqlGraphMutationScope frame,
        IDisposable? owner,
        Exception? primary
    )
    {
        var cleanup = GraphReadCleanup.Capture(owner, null);

        return cleanup is null
            ? primary
            : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup);
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Describes one complete physical PK and its optional native reverse alternative.</summary>
    internal sealed record PointGroup(
        IReadOnlyList<object?> Forward,
        IReadOnlyList<object?>? Reverse = null
    );

    /// <summary>Retains an immutable requested prefix independently of every cursor and returned page.</summary>
    internal sealed class Range : IDisposable
    {
        private readonly Dictionary<IProperty, object?>? _alternative;
        private readonly MySqlGraphMutationScope _frame;
        private readonly IReadOnlyList<IProperty> _locator;
        private readonly Dictionary<IProperty, object?> _prefix;
        private readonly Dictionary<IProperty, RelationalTypeMapping> _providerMappings = [];
        private bool _disposed;
        private string? _index;
        private MySqlGraphNativeLocator? _locatorFacts;
        private MySqlGraphNativeProtectionRead.Prefix? _nativePrefix;

        private Range(
            MySqlGraphMutationScope frame,
            IEntityType metadata,
            IReadOnlyDictionary<IProperty, object?> prefix,
            IReadOnlyDictionary<IProperty, object?>? alternative,
            IReadOnlyList<IProperty> locator
        )
        {
            _frame = frame;
            _locator = locator;
            Table = new MySqlGraphMutationTable(metadata, frame.Lease.Context.GetService<ISqlGenerationHelper>());
            _prefix = Snapshot(prefix);
            _alternative = alternative is null
                ? null
                : Snapshot(alternative);

            if (_alternative is not null
                && (_alternative.Count != _prefix.Count
                    || _alternative.Keys.Any(property => !_prefix.ContainsKey(property))))
            {
                throw Invariant("Alternative physical ranges require the same complete indexed prefix columns.");
            }
        }

        /// <summary>Gets the actual mapped table, without granting a source or domain interpretation.</summary>
        internal MySqlGraphMutationTable Table { get; }

        /// <summary>Releases client prefixes while native locks remain owned by the Host transaction.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _prefix.Clear();
            _alternative?.Clear();
            _providerMappings.Clear();
            _nativePrefix = null;
            _locatorFacts = null;
            _frame.Execution.Release(1);
        }

        /// <summary>Acquires this private range only through its genuine full native drain.</summary>
        internal static async ValueTask<Range> AcquireAsync(
            MySqlGraphMutationScope frame,
            IEntityType metadata,
            IReadOnlyDictionary<IProperty, object?> prefix,
            IReadOnlyDictionary<IProperty, object?>? alternative,
            CancellationToken cancellationToken
        )
        {
            frame.Validate(cancellationToken);
            MySqlGraphPhysicalReadBasis.Validate(metadata);

            if (!ReferenceEquals(metadata.Model, frame.Lease.Context.Model))
            {
                throw Invariant("The physical source belongs to another actual native model.");
            }

            var locator = metadata.FindPrimaryKey()
                    ?.Properties
                ?? throw Invariant("A bounded physical source requires its complete actual primary key.");

            // WHY: AcquireAsync checks locator in stored order and stops at the first invalid coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < locator.Count; index++)
            {
                var property = locator[index];
                var mapping = property.GetRelationalTypeMapping();

                if (property.IsNullable
                    || !MySqlGraphIdentityFacts.PhysicalProviderSeekMapping(mapping, CarrierHint(mapping)))
                {
                    throw Unsupported("The actual physical primary key has no closed native scalar seek profile.");
                }
            }

            await MySqlGraphWriteProtection
                .RequireRangeIsolationAsync(frame, frame.Binding, cancellationToken)
                .ConfigureAwait(false);

            frame.Execution.Retain(1);
            Range? range = null;
            MySqlGraphNativeProtectionRead? read = null;
            string? qualifiedIndex = null;
            Exception? failure = null;

            try
            {
                range = new Range(frame, metadata, prefix, alternative, locator);
                var opened = await MySqlGraphNativeProtectionRead
                    .OpenRangeAsync(
                        frame,
                        range.Table,
                        range._prefix,
                        cancellationToken,
                        range._alternative)
                    .ConfigureAwait(false);

                read = opened.Read;
                qualifiedIndex = opened.Index;

                // WHY: A first LIMIT page says nothing about the rest of an empty or nonempty
                // requested prefix. Only this genuine unbounded drain acquires its complete range.
                while (await read
                    .ReadNativeAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    frame.Execution.AcquireTransition();
                    frame.Validate(cancellationToken);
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
                    var actualRange = range ?? throw Invariant("The actual physical range is absent.");
                    var actualRead = read ?? throw Invariant("The actual physical range producer is absent.");
                    var actualIndex = qualifiedIndex ?? throw Invariant("The physical range index is absent.");
                    actualRange._locatorFacts = await actualRead
                        .CompleteLocatorAsync(cancellationToken)
                        .ConfigureAwait(false);

                    actualRange._nativePrefix = actualRead.RequireNativePrefix(frame, actualRange.Table);
                    frame.Validate(cancellationToken);
                    actualRange._index = actualIndex;
                }
                catch (Exception completion)
                {
                    failure = completion;
                }
            }

            if (failure is not null)
            {
                failure = range is null
                    ? MySqlGraphMutationCleanup.Release(frame.Boundary, frame.Execution, 1, failure)
                    : MySqlGraphPhysicalSource.Dispose(frame, range, failure);

                GraphReadCleanup.Throw(failure);
            }

            return range ?? throw Invariant("The actual physical range was not acquired.");
        }

        /// <summary>Requires this live range on its original native frame and execution.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(frame, _frame)
                || _index is null
                || _locatorFacts is null
                || _nativePrefix is null)
            {
                throw Invariant("The physical range is not acquired on this actual mutation frame.");
            }

            frame.Validate(frame.Execution.CancellationToken);
            _locatorFacts.RequireCurrent(frame, Table);
            _nativePrefix.RequireCurrent(frame, Table);
        }

        /// <summary>Returns the acquired locator certificate for this exact physical entity metadata.</summary>
        internal MySqlGraphNativeLocator RequireLocator(
            MySqlGraphMutationScope frame,
            IEntityType expected
        )
        {
            RequireCurrent(frame);

            if (!ReferenceEquals(Table.Metadata, expected))
            {
                throw Invariant("The acquired locator belongs to another actual physical entity metadata.");
            }

            return _locatorFacts ?? throw Invariant("The acquired physical locator certificate is absent.");
        }

        /// <summary>Returns the captured native prefix for this exact physical entity metadata.</summary>
        internal MySqlGraphNativeProtectionRead.Prefix RequirePrefix(
            MySqlGraphMutationScope frame,
            IEntityType expected
        )
        {
            RequireCurrent(frame);

            if (!ReferenceEquals(Table.Metadata, expected))
            {
                throw Invariant("The captured native prefix belongs to another actual physical entity metadata.");
            }

            return _nativePrefix ?? throw Invariant("The acquired native prefix receipt is absent.");
        }

        /// <summary>Binds one captured native prefix input to this exact range's complete-PK points.</summary>
        internal PrefixPointInput PrefixPoint(
            MySqlGraphMutationScope frame,
            IProperty property
        ) => PrefixPointInput.Create(this, frame, property);

        /// <summary>Creates an owned complete-PK cursor with optional native comparisons.</summary>
        internal Cursor OpenCursor(
            IReadOnlyList<IProperty> selected,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison>? comparisons = null
        ) => Cursor.Create(this, _frame, selected, comparisons);

        /// <summary>Opens only this held range's actual bounded native projection.</summary>
        internal ValueTask<MySqlGraphNativeProtectionRead> OpenNativePageAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<IProperty> properties,
            IReadOnlyList<object?>? after,
            int maximum,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            Page upper,
            CancellationToken cancellationToken
        )
        {
            RequireCurrent(frame);
            upper.RequireOwner(this, frame);

            return MySqlGraphNativeProtectionRead.OpenPageAsync(
                frame,
                Table,
                properties,
                _nativePrefix!,
                _index!,
                _locator,
                after,
                maximum,
                cancellationToken,
                comparisons,
                upper);
        }

        /// <summary>Reads a fresh current upper locator through this same completed native prefix.</summary>
        internal ValueTask<MySqlGraphNativeProtectionRead> OpenNativeMaximumAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<object?>? after,
            CancellationToken cancellationToken
        )
        {
            RequireCurrent(frame);

            return MySqlGraphNativeProtectionRead.OpenMaximumAsync(
                frame,
                Table,
                _nativePrefix!,
                _index!,
                _locator,
                after,
                cancellationToken);
        }

        /// <summary>Reads a complete bounded group set on this already acquired physical range.</summary>
        internal async ValueTask<Page?> ReadGroupsAsync(
            IReadOnlyList<IProperty> selected,
            IReadOnlyList<PointGroup> groups,
            CancellationToken cancellationToken
        )
        {
            RequireCurrent(_frame);
            _frame.Validate(cancellationToken);
            PointBatch? batch = null;
            Page? result = null;
            Exception? failure = null;

            try
            {
                batch = PointBatch.Create(this, _frame, selected, groups);
                result = await Page
                    .ReadGroupsAsync(this, _frame, batch, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = MySqlGraphPhysicalSource.Dispose(_frame, batch, failure);

            if (failure is not null)
            {
                failure = MySqlGraphPhysicalSource.Dispose(_frame, result, failure);
                GraphReadCleanup.Throw(failure);
            }

            return result;
        }

        internal ValueTask<MySqlGraphNativeProtectionRead> OpenNativePointsAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<IProperty> properties,
            IReadOnlyList<PointGroup> groups,
            CancellationToken cancellationToken
        )
        {
            RequireCurrent(frame);

            return MySqlGraphNativeProtectionRead.OpenPointsAsync(
                frame,
                Table,
                _locatorFacts!,
                properties,
                _nativePrefix!,
                groups,
                cancellationToken);
        }

        internal RelationalTypeMapping ProviderMapping(
            IProperty property,
            Type carrier
        )
        {
            RequireCurrent(_frame);

            if (_providerMappings.TryGetValue(property, out var existing))
            {
                if (existing.ClrType != carrier)
                {
                    throw Invariant("The actual native physical scalar carrier changed on its protected table.");
                }

                return existing;
            }

            var mapping = MySqlGraphPhysicalSource.ProviderMapping(property, carrier);
            _providerMappings.Add(property, mapping);

            return mapping;
        }

        private Dictionary<IProperty, object?> Snapshot(
            IReadOnlyDictionary<IProperty, object?> values
        )
        {
            var result = new Dictionary<IProperty, object?>(values.Count);

            foreach (var (property, value) in values)
            {
                if (!Table.Properties.Contains(property)
                    || (value is null && !property.IsNullable))
                {
                    throw Invariant("A physical range prefix requires actual mapped and valid scalar coordinates.");
                }

                result.Add(property, MySqlGraphNativeParameter.SnapshotMappedValue(property, value));
            }

            return result;
        }
    }

    /// <summary>Replays a captured range predicate input without claiming an observed source row.</summary>
    internal sealed class PrefixPointInput
    {
        private readonly MySqlGraphMutationScope _frame;
        private readonly MySqlGraphNativeProtectionRead.Prefix _prefix;
        private readonly IProperty _property;
        private readonly Range _range;

        private PrefixPointInput(
            Range range,
            MySqlGraphMutationScope frame,
            MySqlGraphNativeProtectionRead.Prefix prefix,
            IProperty property
        )
        {
            _range = range;
            _frame = frame;
            _prefix = prefix;
            _property = property;
        }

        internal static PrefixPointInput Create(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty property
        )
        {
            range.RequireCurrent(frame);

            if (!range.Table.Metadata.FindPrimaryKey()!.Properties.Contains(property))
            {
                throw Unsupported("A prefix point input requires an actual complete-PK property.");
            }

            var prefix = range.RequirePrefix(frame, range.Table.Metadata);
            _ = prefix.PointParameter(frame, range.Table, property, "prefixPoint");

            return new PrefixPointInput(range, frame, prefix, property);
        }

        internal PrefixPointInput Snapshot(
            Range range,
            MySqlGraphMutationScope frame,
            IProperty property
        )
        {
            _range.RequireCurrent(_frame);

            if (!ReferenceEquals(_range, range)
                || !ReferenceEquals(_frame, frame)
                || !ReferenceEquals(_property, property))
            {
                throw Unsupported("A prefix point input requires its original actual range, frame and property.");
            }

            return this;
        }

        internal MySqlGraphParameter Parameter(
            IProperty property,
            string name
        )
        {
            Snapshot(_range, _frame, property);

            return _prefix.PointParameter(_frame, _range.Table, _property, name);
        }
    }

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
        internal ProviderOperand ProviderOperand(
            int row,
            IProperty property
        ) => MySqlGraphPhysicalSource.ProviderOperand.Observe(this, row, property);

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

            var mapping = Range.ProviderMapping(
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

                    var mapping = Range.ProviderMapping(property, cell.Carrier);
                    provider[index] = isNull
                        ? s_nativeNull
                        : GraphHostProofValueSnapshots.Snapshot(mapping.ProviderValueComparer, cell.Value);

                    types[index] = cell.Carrier;
                }

                values = _maximumRead
                    ? []
                    : new object?[_properties.Length + _comparisonCount];

                for (var index = 0; !_maximumRead && index < _properties.Length; index++)
                {
                    var property = _properties[index];
                    values[index] = MySqlGraphProjection.Snapshot(
                        property,
                        MySqlGraphValueReader.Read(native, index, property.GetRelationalTypeMapping()));
                }

                for (var index = 0; index < _comparisonCount; index++)
                {
                    values[_properties.Length + index] = native.GetBoolean(_properties.Length + index);
                }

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

    /// <summary>Retains an authentic native seek tuple independently of decoded row values.</summary>
    internal sealed class ProviderPosition : IReadOnlyList<object?>
    {
        private readonly RelationalTypeMapping[] _mappings;
        private readonly Cursor _owner;
        private readonly IReadOnlyList<IProperty> _properties;
        private readonly object?[] _values;
        private bool _cleared;

        private ProviderPosition(
            Cursor owner
        )
        {
            _owner = owner;
            _properties = owner.Range.Table.Metadata.FindPrimaryKey()!.Properties;
            _values = new object?[_properties.Count];
            _mappings = new RelationalTypeMapping[_properties.Count];
        }

        public int Count => _values.Length;

        public object? this[
            int index
        ] => _values[index];

        public IEnumerator<object?> GetEnumerator() => ((IEnumerable<object?>)_values).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        internal static ProviderPosition Capture(
            Cursor owner,
            Page page,
            int row
        )
        {
            owner.RequirePosition(page);
            var position = new ProviderPosition(owner);

            try
            {
                position.Replace(owner, page, row);

                return position;
            }
            catch
            {
                position.Clear();

                throw;
            }
        }

        internal void Replace(
            Cursor owner,
            Page page,
            int row
        )
        {
            owner.RequirePosition(page);

            if (_cleared || !ReferenceEquals(owner, _owner))
            {
                throw Invariant("A native provider position cannot be replaced by another actual cursor.");
            }

            for (var index = 0; index < _values.Length; index++)
            {
                var value = page.ProviderValue(row, _properties[index]);
                _mappings[index] = value.Mapping;
                _values[index] = GraphHostProofValueSnapshots.Snapshot(
                    value.Mapping.ProviderValueComparer,
                    value.Value);
            }
        }

        internal void Require(
            IReadOnlyList<IProperty> properties
        )
        {
            ObjectDisposedException.ThrowIf(_cleared, this);
            _owner.Range.RequireCurrent(_owner.Frame);

            if (!_properties.SequenceEqual(properties))
            {
                throw Invariant("The native provider position omitted or replaced an actual primary-key coordinate.");
            }
        }

        internal MySqlGraphParameter Parameter(
            int index,
            string name
        )
        {
            Require(_properties);
            var mapping = _mappings[index];

            return new MySqlGraphParameter(
                name,
                mapping,
                GraphHostProofValueSnapshots.Snapshot(mapping.ProviderValueComparer, _values[index]),
                false);
        }

        internal void Clear()
        {
            if (_cleared)
            {
                return;
            }

            _cleared = true;
            Array.Clear(_values);
            Array.Clear(_mappings);
        }
    }

    /// <summary>Transports one genuine observed scalar without granting logical participation or proof.</summary>
    internal sealed class ProviderOperand
    {
        private readonly MySqlGraphMutationScope _frame;
        private readonly bool _isNullable;
        private readonly RelationalTypeMapping _mapping;
        private readonly MySqlGraphNativeColumnFacts.ProtectedColumns? _ordinaryColumns;
        private readonly MySqlGraphWriterSourceQuery.BoundRoot.CurrentView? _ordinaryCurrentView;
        private readonly MySqlGraphNativeReadDependency _ordinaryDependency;
        private readonly MySqlGraphOrdinarySourceRead.Page? _ordinaryPage;
        private readonly GraphSourceDescriptor? _ordinarySource;
        private readonly MySqlGraphObservedRelation? _ordinaryStage;
        private readonly Page? _page;
        private readonly Range? _range;
        private readonly ProviderOperand? _relatedOrigin;
        private readonly MySqlGraphNativeColumnFacts.Relation? _relation;
        private readonly int _row;
        private readonly object? _value;

        private ProviderOperand(
            Page page,
            int row,
            IProperty property
        )
        {
            var observed = page.ProviderValue(row, property);
            _range = page.Range;
            _frame = page.Frame;
            _page = page;
            _row = row;
            _mapping = observed.Mapping;
            _isNullable = property.IsNullable;
            Property = property;
        }

        private ProviderOperand(
            MySqlGraphOrdinarySourceRead.Page page,
            int row,
            IProperty property
        )
        {
            var observed = page.ProviderValue(row, property);
            _frame = page.Frame;
            _ordinaryPage = page;
            _ordinarySource = page.Source;
            _ordinaryDependency = page.Dependency;
            _ordinaryColumns = page.SourceColumns;
            _ordinaryCurrentView = page.CurrentView;
            _ordinaryStage = page.ObservedRelation;

            if (_ordinaryStage is { } stage)
            {
                if (!ReferenceEquals(page.StageDomains, stage.Domains))
                {
                    throw Invariant("The copied native operand lost its actual stage field certificate.");
                }
            }

            _mapping = observed.Mapping;
            _isNullable = observed.IsNullable;
            _value = observed.Value;
            Property = property;
        }

        private ProviderOperand(
            ProviderOperand original,
            object? value
        )
        {
            _range = original._range;
            _frame = original._frame;
            _mapping = original._mapping;
            _ordinarySource = original._ordinarySource;
            _ordinaryDependency = original._ordinaryDependency;
            _ordinaryColumns = original._ordinaryColumns;
            _ordinaryCurrentView = original._ordinaryCurrentView;
            _ordinaryStage = original._ordinaryStage;
            _relatedOrigin = original._relatedOrigin;
            _relation = original._relation;
            _isNullable = original._isNullable;
            Property = original.Property;
            _value = value;
        }

        private ProviderOperand(
            ProviderOperand original,
            MySqlGraphNativeColumnFacts.Relation relation
        )
        {
            _frame = original._frame;
            _relatedOrigin = original;
            _relation = relation;
            Property = relation.Destination;
            _mapping = original._mapping;
            _isNullable = original._isNullable;
            _value = MySqlGraphNativeParameter.SnapshotNative(original._value);
        }

        /// <summary>Gets the exact mapped coordinate authorized for this observed native scalar.</summary>
        internal IProperty Property { get; }

        internal static ProviderOperand Observe(
            Page page,
            int row,
            IProperty property
        ) => new(page, row, property);

        internal static ProviderOperand Observe(
            MySqlGraphOrdinarySourceRead.Page page,
            int row,
            IProperty property
        ) => new(page, row, property);

        internal void RequireCurrent(
            MySqlGraphMutationScope frame
        )
        {
            if (!ReferenceEquals(frame, _frame))
            {
                throw Invariant("The observed native scalar belongs to another actual mutation frame.");
            }

            if (_relatedOrigin is { } origin
                && _relation is { } relation)
            {
                origin.RequireCurrent(frame);
                relation.RequireCurrent(frame, origin.Property, Property);

                return;
            }

            if (_range is { } range)
            {
                range.RequireCurrent(frame);
                _page?.RequireOwner(range, frame);
            }
            else if (_ordinaryPage is { } page
                && _ordinarySource is { } source)
            {
                page.RequireCurrent(frame, source);
            }
            else if (_ordinarySource is { } detachedSource
                && ReferenceEquals(detachedSource.Metadata.Model, frame.Lease.Context.Model))
            {
                frame.Validate(CancellationToken.None);
                _ordinaryDependency.RequireCurrent();
                _ordinaryColumns?.RequireCurrent(frame);
                _ordinaryCurrentView?.RequireCurrent(frame, _ordinaryCurrentView.Definition, detachedSource);

                if (_ordinaryStage is { } stage)
                {
                    stage.RequireCurrent(frame, stage.Binding.Descriptor);

                    if (!ReferenceEquals(stage.Layout.Source, detachedSource))
                    {
                        throw Invariant("The copied native operand belongs to another stage or source domain.");
                    }

                    IProperty? carrier = null;

                    // WHY: Find this property's copied carrier in the captured stage layout before checking its native
                    // evidence.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var fieldIndex = 0; fieldIndex < stage.Layout.Fields.Count; fieldIndex++)
                    {
                        var field = stage.Layout.Fields[fieldIndex];

                        if (ReferenceEquals(field.Origin, Property))
                        {
                            carrier = field.Carrier;

                            break;
                        }
                    }

                    if (carrier is null)
                    {
                        throw Invariant("The copied native operand has no certified source field.");
                    }

                    // WHY: The published owner retains the same immutable stage domains and table after page disposal.
                    var domains = stage.Domains;
                    _ = domains.RequireField(frame, stage.Binding, domains.Table, stage.Layout, Property, carrier);
                }
            }
            else
            {
                throw Invariant("The native scalar has no genuine current source owner.");
            }
        }

        /// <summary>Reports only this genuine current operand's observed native NULL state.</summary>
        internal bool IsNull(
            MySqlGraphMutationScope frame
        )
        {
            RequireCurrent(frame);

            return (_page is null
                ? _value
                : _page.ProviderValue(_row, Property)
                    .Value) is null;
        }

        /// <summary>Transports a native scalar only through a controlled protected schema relation.</summary>
        internal ProviderOperand Relate(
            MySqlGraphMutationScope frame,
            MySqlGraphNativeColumnFacts.Relation relation
        )
        {
            RequireCurrent(frame);
            relation.RequireCurrent(frame, Property, relation.Destination);

            if (!ReferenceEquals(Property, relation.Origin)
                || (IsNull(frame) && !relation.DestinationNullable))
            {
                throw Unsupported("The protected native relation does not authorize this observed scalar.");
            }

            var observed = Snapshot(frame);

            return new ProviderOperand(observed, relation);
        }

        internal ProviderOperand Snapshot(
            MySqlGraphMutationScope frame
        )
        {
            RequireCurrent(frame);
            var value = _page is null
                ? _value
                : _page.ProviderValue(_row, Property)
                    .Value;

            return new ProviderOperand(
                this,
                _ordinarySource is not null || _relation is not null
                    ? MySqlGraphNativeParameter.SnapshotNative(value)
                    : GraphHostProofValueSnapshots.Snapshot(_mapping.ProviderValueComparer, value));
        }

        internal MySqlGraphParameter Parameter(
            IProperty destination,
            string name
        )
        {
            RequireCurrent(_frame);

            if (!ReferenceEquals(Property, destination))
            {
                throw Unsupported("A raw point operand requires its exact observed mapped property.");
            }

            var value = _page is null
                ? _value
                : _page.ProviderValue(_row, Property)
                    .Value;

            if (_ordinarySource is not null
                || _relation is not null)
            {
                return MySqlGraphCommand.NativeParameter(name, _mapping, value, _isNullable);
            }

            return new MySqlGraphParameter(
                name,
                _mapping,
                GraphHostProofValueSnapshots.Snapshot(_mapping.ProviderValueComparer, value),
                _isNullable);
        }
    }

    internal sealed class PointBatch : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly long _retained;
        private bool _disposed;

        private PointBatch(
            Range range,
            MySqlGraphMutationScope frame,
            IReadOnlyList<IProperty> selected,
            IReadOnlyList<PointGroup> groups,
            long retained,
            int maximumRows
        )
        {
            _execution = frame.Execution;
            _retained = retained;
            MaximumRows = maximumRows;
            Properties = Projection(range, selected);
            var locator = range.Table.Metadata.FindPrimaryKey()!.Properties;
            Groups = new PointGroup[groups.Count];

            for (var index = 0; index < groups.Count; index++)
            {
                var group = groups[index];
                Groups[index] = new PointGroup(
                    Snapshot(group.Forward),
                    group.Reverse is null
                        ? null
                        : Snapshot(group.Reverse));
            }

            object?[] Snapshot(
                IReadOnlyList<object?> values
            )
            {
                var result = new object?[values.Count];

                for (var component = 0; component < result.Length; component++)
                {
                    if (values[component] is PrefixPointInput bound)
                    {
                        result[component] = bound.Snapshot(range, frame, locator[component]);
                    }
                    else if (values[component] is ProviderOperand observed)
                    {
                        if (!ReferenceEquals(observed.Property, locator[component]))
                        {
                            throw Unsupported("A raw point operand requires its exact observed mapped property.");
                        }

                        result[component] = observed.Snapshot(frame);
                    }
                    else
                    {
                        result[component] = MySqlGraphProjection.Snapshot(locator[component], values[component]);
                    }
                }

                return result;
            }
        }

        internal PointGroup[] Groups { get; }
        internal IProperty[] Properties { get; }
        internal int MaximumRows { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            foreach (var group in Groups)
            {
                if (group.Forward is object?[] forward)
                {
                    Array.Clear(forward);
                }

                if (group.Reverse is object?[] reverse)
                {
                    Array.Clear(reverse);
                }
            }

            Array.Clear(Groups);
            _execution.Release(_retained);
        }

        internal static PointBatch Create(
            Range range,
            MySqlGraphMutationScope frame,
            IReadOnlyList<IProperty> selected,
            IReadOnlyList<PointGroup> groups
        )
        {
            range.RequireCurrent(frame);

            if (groups.Count is < 1 or > MaximumPointGroups)
            {
                throw Unsupported("A native point lookup requires between one and 64 complete groups.");
            }

            var locator = range.Table.Metadata.FindPrimaryKey()!.Properties;
            var tuples = 0;

            // WHY: Validate each native point group before reserving and copying this finite comparison page.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < groups.Count; index++)
            {
                RequireTuple(groups[index].Forward);
                tuples++;

                if (groups[index].Reverse is { } reverse)
                {
                    RequireTuple(reverse);
                    tuples++;
                }
            }

            // WHY: Repeated SELECT/WHERE references reuse these actual slots. Keep the single
            // statement inside the native protocol ceiling without truncating candidate groups.
            if ((long)locator.Count * tuples * 2 + range.Table.Properties.Length * 2L > ushort.MaxValue)
            {
                throw Unsupported("The complete point lookup exceeds the native parameter ceiling.");
            }

            var retained = 1L + tuples;
            frame.Execution.Retain(retained);

            try
            {
                return new PointBatch(range, frame, selected, groups, retained, tuples);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        retained,
                        primary));

                throw;
            }

            void RequireTuple(
                IReadOnlyList<object?> values
            )
            {
                if (values.Count != locator.Count
                    || values.Any(value => value is null))
                {
                    throw Unsupported("A native point requires every actual nonnull primary-key coordinate.");
                }
            }
        }
    }
}
