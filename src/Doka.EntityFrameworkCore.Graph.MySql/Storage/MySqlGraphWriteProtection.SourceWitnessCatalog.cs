namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Owns native source locators, held column observations and scope receipts for one frame.</summary>
    private sealed partial class SourceWitnessCatalog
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

        private Dictionary<IEntityType, MySqlGraphMutationTable> Tables => _tables ??=
            new Dictionary<IEntityType, MySqlGraphMutationTable>(ReferenceEqualityComparer.Instance);

        private Dictionary<GraphSourceDescriptor, IReadOnlyList<IProperty>> Selections => _requiredColumns ??=
            new Dictionary<GraphSourceDescriptor, IReadOnlyList<IProperty>>(ReferenceEqualityComparer.Instance);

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

        /// <summary>Reuses immutable model SQL within this operation, without retaining native read
        /// authority.</summary>
        internal MySqlGraphMutationTable ModelTable(
            IEntityType metadata
        )
        {
            var tables = Tables;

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

        /// <summary>Borrows only completed physical locks from the same immutable scalar graph instance.</summary>
        internal bool TryBorrowScope(
            MySqlGraphWriteProtection previous,
            GraphSourceDescriptor source
        )
        {
            // WHY: A custom split or conversion could supply a different native operand on each invocation.
            // Current row contents and participation must be read again after DML.
            if (source.GraphKey is { } key
                && (key.Split is not null
                    || key.Components.Count != 1
                    || key.Components[0].Property is not { } property
                    || property.Metadata.GetRelationalTypeMapping()
                        .Converter is not null))
            {
                return false;
            }

            previous.ValidateSourceOperand(Frame);
            var prior = previous.SourceWitnesses;
            var prefix = prior.TryRequireSourceScope(source);

            if (prefix is null)
            {
                return false;
            }

            var locator = prior.RequireSourceLocator(source);
            RetainSourceLocator(source.Metadata, locator);
            var witnesses = _witnesses ?? throw Invariant("The source locator catalog is absent.");

            // WHY: The inspection holds metadata locks and the immutable source selection until
            // its Host or journal child exits. Only the inspection releases these columns. The child
            // revalidates the actual frame, locator and selected properties at every use.
            var columns = _owner._acquisitionKind is AcquisitionKind.Host || _owner.IsJournalChild
                ? prior.RequireSourceColumns(source)
                : null;

            if (columns is not null)
            {
                // WHY: Copy only this exact source's immutable model plans. Both owners clear their
                // own dictionaries independently, and neither plan confers native read authority.
                Tables.TryAdd(source.Metadata, prior.ModelTable(source.Metadata));
                Selections.TryAdd(source, prior.RequiredColumns(source));
            }

            witnesses[source] = witnesses[source] with
            {
                Scope = prefix,
                Columns = columns,
                BorrowsColumns = columns is not null,
            };

            return true;
        }

        /// <summary>Acquires the source barrier and its native operands on this exact frame.</summary>
        internal async Task EnsureScopeAsync(
            GraphSourceDescriptor source,
            CancellationToken cancellationToken,
            MySqlGraphJournalLease? journal = null
        )
        {
            if (TryRequireSourceScope(source) is not null)
            {
                return;
            }

            var table = ModelTable(source.Metadata);
            var values = _owner.ScopeValues(source);
            var anchored = journal is not null && journal.Covers(source);

            // WHY: This scope has no prior index decision. OpenRangeAsync qualifies the access path
            // before locking and CompleteLocatorAsync independently verifies it under the metadata lock.
            var completed = await _owner
                .DrainAsync(
                    table,
                    values,
                    null,
                    index: null,
                    cancellationToken,
                    scopeOnly: true,
                    journal: anchored
                        ? journal
                        : null)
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
                if (witness.BorrowsColumns)
                {
                    continue;
                }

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
            MySqlGraphNativeColumnFacts.ProtectedColumns? Columns = null,
            bool BorrowsColumns = false
        );
    }
}
