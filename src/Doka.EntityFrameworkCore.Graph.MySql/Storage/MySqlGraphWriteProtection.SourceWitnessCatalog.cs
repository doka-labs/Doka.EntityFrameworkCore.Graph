namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Owns native source locators, held column observations and scope receipts for one frame.</summary>
    private sealed class SourceWitnessCatalog
    {
        private readonly MySqlGraphWriteProtection _owner;
        private Dictionary<GraphSourceDescriptor, MySqlGraphNativeProofGuard.SourceRead>? _guardedReads;
        private Dictionary<GraphSourceDescriptor, IReadOnlyList<IProperty>>? _requiredColumns;
        private Dictionary<IEntityType, MySqlGraphMutationTable>? _tables;
        private Dictionary<GraphSourceDescriptor, SourceWitness>? _witnesses;

        public SourceWitnessCatalog(
            MySqlGraphWriteProtection owner
        )
        {
            _owner = owner;
        }

        private MySqlGraphMutationScope Frame => _owner.Frame;

        /// <summary>Retains only the declared source's guard selected before native acquisition.</summary>
        internal void RetainGuardedRead(
            GraphSourceDescriptor source,
            MySqlGraphNativeProofGuard.SourceRead read
        )
        {
            _owner.ValidateSourceOperand(Frame);
            _owner.RequireDeclaredSource(source);
            read.ValidateOwner(_owner);

            if (!ReferenceEquals(read.Source, source))
            {
                throw Invariant("The guarded source read belongs to another declared source.");
            }

            (_guardedReads ??= new Dictionary<GraphSourceDescriptor, MySqlGraphNativeProofGuard.SourceRead>(
                ReferenceEqualityComparer.Instance)).Add(source, read);
        }

        /// <summary>Borrows a guarded read without substituting it for a physical scope receipt.</summary>
        internal MySqlGraphNativeProofGuard.SourceRead? TryRequireGuardedRead(
            GraphSourceDescriptor source
        )
        {
            _owner.ValidateSourceOperand(Frame);
            _owner.RequireDeclaredSource(source);
            var read = _guardedReads?.GetValueOrDefault(source);
            read?.ValidateOwner(_owner);

            if (read is not null
                && !ReferenceEquals(read.Source, source))
            {
                throw Invariant("The guarded source read belongs to another declared source.");
            }

            return read;
        }

        /// <summary>Selects the same source's guarded or ordinary scope binder in one place.</summary>
        internal MySqlGraphWriterSourceQuery.BoundRoot BindScope(
            GraphSourceDescriptor source,
            MySqlGraphWriterLock locking
        ) => TryRequireGuardedRead(source) is { } read
            ? MySqlGraphWriterSourceQuery.BindScope(read, locking)
            : MySqlGraphWriterSourceQuery.BindScope(_owner, source, locking);

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        /// <summary>Preserves guarded authority while binding the selected complete point and scalar columns.</summary>
        internal MySqlGraphWriterSourceQuery.BoundRoot BindAddress(
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> properties,
            IReadOnlyList<object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<IProperty>? selected,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress
        ) => TryRequireGuardedRead(source) is { } read
            ? MySqlGraphWriterSourceQuery.BindAddress(read, properties, values, locking, selected, nativeAddress)
            : MySqlGraphWriterSourceQuery.BindAddress(
                _owner,
                source,
                properties,
                values,
                locking,
                selected,
                nativeAddress);

        /// <summary>Selects feature or ordinary maintenance without weakening either native capability.</summary>
        internal MySqlGraphWriterSourceQuery.BoundRoot BindMaintenance(
            MaintenanceScope scope,
            GraphSourceDescriptor source,
            IReadOnlyList<IProperty> selected,
            LambdaExpression? participation,
            MySqlGraphNativeReadDependency dependency,
            MySqlGraphNativeReadDependency.RowInputs? inputs = null,
            IReadOnlyList<(int Input, IProperty Property)>? uses = null,
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
        )
        {
            var read = TryRequireGuardedRead(source);

            return _owner._features is { } features
                ? MySqlGraphWriterSourceQuery.BindFeature(
                    _owner,
                    source,
                    selected,
                    participation,
                    features,
                    read,
                    dependency,
                    inputs,
                    uses,
                    nativeAddress)
                : MySqlGraphWriterSourceQuery.BindMaintenance(
                    scope,
                    source,
                    selected,
                    participation,
                    read,
                    dependency,
                    inputs,
                    uses);
        }

        /// <summary>
        /// Prepares actual source schema identity without treating another proof owner as its locator.
        /// </summary>
        internal async ValueTask EnsureSourceLocatorAsync(
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
        {
            _owner.ValidateSourceOperand(Frame);
            _owner.RequireDeclaredSource(source);

            if (_witnesses?.ContainsKey(source) is true)
            {
                _ = RequireSourceLocator(source);

                return;
            }

            var actual = _owner._features?.TryRequireLocator(Frame, _owner._binding, source, _owner.GraphKey);

            if (actual is null)
            {
                var table = ModelTable(source.Metadata);
                actual = await AcquireMetadataLocatorAsync(Frame, table, cancellationToken)
                    .ConfigureAwait(false);
            }

            RetainSourceLocator(source.Metadata, actual);
        }

        /// <summary>Prepares source columns before publishing page or membership-only source queries.</summary>
        internal async ValueTask EnsureSourceReadBasisAsync(
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
        {
            _owner.ValidateSourceOperand(Frame);
            _owner.RequireDeclaredSource(source);

            if (RequiredColumns(source)
                    .Count
                == 0)
            {
                return;
            }

            await EnsureSourceLocatorAsync(source, cancellationToken)
                .ConfigureAwait(false);

            var witnesses = _witnesses ?? throw Invariant("The actual source locator memo is absent.");
            var witness = witnesses[source];

            if (witness.Columns is null)
            {
                var columns = await MySqlGraphPhysicalReadBasis
                        .ReadSourceColumnsAsync(
                            Frame,
                            _owner._binding,
                            source,
                            witness.Locator,
                            cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invariant("The source has no acquired native column facts.");

                try
                {
                    columns.RequireCurrent(Frame);
                    witnesses[source] = witness with { Columns = columns };
                }
                catch (Exception primary)
                {
                    var cleanup = GraphReadCleanup.Capture(columns, null);
                    GraphReadCleanup.Throw(
                        cleanup is null
                            ? primary
                            : MySqlGraphMutationCleanup.Append(Frame.Boundary, primary, cleanup));

                    throw;
                }
            }

            RequireSourceReadBasis(source);
        }

        /// <summary>Requires this exact source's held post-MDL facts without another catalog read.</summary>
        internal void RequireSourceReadBasis(
            GraphSourceDescriptor source
        ) => _ = RequireSourceColumns(source);

        /// <summary>
        /// Borrows the same source witness; an empty pure selection needs no native column capability.
        /// </summary>
        internal MySqlGraphNativeColumnFacts.ProtectedColumns? RequireSourceColumns(
            GraphSourceDescriptor source
        )
        {
            _owner.ValidateSourceOperand(Frame);
            _owner.RequireDeclaredSource(source);
            var selected = RequiredColumns(source);

            if (selected.Count == 0)
            {
                return null;
            }

            _ = RequireSourceLocator(source);
            var columns = _witnesses?.GetValueOrDefault(source)
                    ?.Columns
                ?? throw Invariant("Prepare this source's native column facts before composing its query.");

            columns.RequireCurrent(Frame);

            // WHY: Validate the reused indexed source selection against its current captured native column owner.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                _ = columns.RequireSource(Frame, _owner._binding.Descriptor, source, selected[index]);
            }

            return columns;
        }

        /// <summary>Returns only the same-frame certificate actually acquired for this declared source table.</summary>
        internal MySqlGraphNativeLocator RequireSourceLocator(
            GraphSourceDescriptor source
        )
        {
            _owner.ValidateSourceOperand(Frame);
            _owner.RequireDeclaredSource(source);

            if (_witnesses is null
                || !_witnesses.TryGetValue(source, out var witness))
            {
                throw Unsupported("The current source has no actual held complete-primary locator certificate.");
            }

            var actual = witness.Locator;
            actual.RequireCurrent(Frame, source.Metadata);

            return actual;
        }

        /// <summary>Borrows only this declared source's actual complete scoped native acquisition.</summary>
        internal MySqlGraphNativeProtectionRead.Prefix? TryRequireSourceScope(
            GraphSourceDescriptor source
        )
        {
            _owner.ValidateSourceOperand(Frame);
            _owner.RequireDeclaredSource(source);
            var witness = _witnesses?.GetValueOrDefault(source);

            // WHY: Aliases share tables but can use different graph coordinates. Table equality
            // alone cannot grant this source the receipt acquired by another source or catalog.
            if (witness is not null
                && (!ReferenceEquals(witness.Catalog, this) || !ReferenceEquals(witness.Source, source)))
            {
                throw Invariant("The physical scope receipt belongs to another source or graph acquisition.");
            }

            var actual = witness?.Scope
                ?? _owner._features?.TryRequireScope(Frame, _owner._binding, source, _owner.GraphKey);

            if (actual is not null)
            {
                actual.RequireCurrent(Frame, ModelTable(source.Metadata));
            }

            return actual;
        }

        internal void RetainSourceLocator(
            IEntityType metadata,
            MySqlGraphNativeLocator actual
        )
        {
            actual.RequireCurrent(Frame, metadata);

            // WHY: Source aliases can use different scoped columns on one physical table. The
            // existing owner memo keeps each source's full-scope receipt distinct from point reads.
            var witnesses = _witnesses ??= new Dictionary<GraphSourceDescriptor, SourceWitness>(
                ReferenceEqualityComparer.Instance);

            // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
            // are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _owner.Descriptor.Sources.Count; index++)
            {
                var source = _owner.Descriptor.Sources[index];

                if (ReferenceEquals(source.Metadata, metadata))
                {
                    var previous = witnesses.GetValueOrDefault(source);
                    previous?.Columns?.RequireCurrent(Frame);
                    witnesses[source] = new SourceWitness(this, source, actual, previous?.Scope, previous?.Columns);
                }
            }
        }

        private IReadOnlyList<IProperty> RequiredColumns(
            GraphSourceDescriptor source
        )
        {
            var selections = _requiredColumns ??= new Dictionary<GraphSourceDescriptor, IReadOnlyList<IProperty>>(
                ReferenceEqualityComparer.Instance);

            if (!selections.TryGetValue(source, out var properties))
            {
                // WHY: Source/model selection is immutable during this frame. Native column
                // capabilities are still required and revalidated on every use below this plan.
                properties = MySqlGraphPhysicalReadBasis.RequiredColumns(_owner._binding, source);
                selections.Add(source, properties);
            }

            return properties;
        }

        /// <summary>Reuses immutable model SQL within this operation, without retaining native read
        /// authority.</summary>
        internal MySqlGraphMutationTable ModelTable(
            IEntityType metadata
        )
        {
            var tables = _tables ??= new Dictionary<IEntityType, MySqlGraphMutationTable>(
                ReferenceEqualityComparer.Instance);

            if (!tables.TryGetValue(metadata, out var table))
            {
                // WHY: Only model columns and SQL delimiters are reused. This object carries
                // no native locator, session epoch, protected prefix or transaction authority.
                table = new MySqlGraphMutationTable(
                    metadata,
                    _owner._binding.Context.GetService<ISqlGenerationHelper>());

                tables.Add(metadata, table);
            }

            return table;
        }

        /// <summary>Acquires and records the exact source's full physical scope on this native frame.</summary>
        internal async ValueTask EnsureScopeAsync(
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
        {
            if (TryRequireSourceScope(source) is not null)
            {
                return;
            }

            var table = ModelTable(source.Metadata);
            var values = _owner.ScopeValues(source);
            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(Frame, table, values.Keys.ToArray(), cancellationToken)
                .ConfigureAwait(false);

            var completed = await _owner
                .DrainAsync(table, values, null, index, cancellationToken)
                .ConfigureAwait(false);

            var prefix = completed.RequireNativePrefix(Frame, table);
            var locator = RequireSourceLocator(source);
            var witnesses = _witnesses ?? throw Invariant("The source locator catalog is absent.");
            witnesses[source] = witnesses[source] with
            {
                Locator = locator,
                Scope = prefix,
            };
        }

        /// <summary>Revokes owned column observations while preserving the frame's primary failure.</summary>
        internal Exception? Release(
            Exception? failure
        )
        {
            _guardedReads?.Clear();
            _guardedReads = null;
            _requiredColumns?.Clear();
            _requiredColumns = null;
            _tables?.Clear();
            _tables = null;

            if (_witnesses is not { } witnesses)
            {
                return failure;
            }

            // WHY: Release witnesses.Values entries in traversal order and merge each cleanup failure before
            // advancing.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var witness in witnesses.Values)
            {
                var cleanup = GraphReadCleanup.Capture(witness.Columns, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
                }
            }

            witnesses.Clear();
            _witnesses = null;

            return failure;
        }

        private sealed record SourceWitness(
            SourceWitnessCatalog Catalog,
            GraphSourceDescriptor Source,
            MySqlGraphNativeLocator Locator,
            MySqlGraphNativeProtectionRead.Prefix? Scope,
            MySqlGraphNativeColumnFacts.ProtectedColumns? Columns = null
        );
    }
}
