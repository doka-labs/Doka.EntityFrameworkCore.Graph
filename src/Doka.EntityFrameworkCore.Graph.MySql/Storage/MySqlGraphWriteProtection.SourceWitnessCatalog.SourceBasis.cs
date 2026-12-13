namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    private sealed partial class SourceWitnessCatalog
    {
        /// <summary>
        /// Prepares actual source schema identity without treating another proof owner as its locator.
        /// </summary>
        internal async Task EnsureSourceLocatorAsync(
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
        internal async Task EnsureSourceReadBasisAsync(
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
                    witnesses[source] = previous is null
                        ? new SourceWitness(this, source, actual, null)
                        : previous with { Locator = actual };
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
    }
}
