namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns acquired physical scopes and actual native point prefixes until their original frame ends.</summary>
internal static partial class MySqlGraphPhysicalSource
{
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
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

        internal RelationalTypeMapping CurrentProviderMapping(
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

            var mapping = ProviderMapping(property, carrier);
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
}
