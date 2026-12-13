namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Owns native domains read after an actual table capability, never logical row participation.</summary>
    internal sealed class ProtectedColumns : IDisposable
    {
        private readonly Dictionary<IProperty, HeldColumn> _columns;
        private readonly GraphBinding _definition;
        private readonly bool _fixedLayout;
        private readonly MySqlGraphMutationScope _frame;
        private readonly MySqlGraphNativeLocator _locator;
        private readonly GraphSourceDescriptor? _privateOwner;
        private readonly MySqlGraphPhysicalSource.Range? _range;
        private readonly long _retained;
        private readonly GraphSourceDescriptor _source;
        private readonly StoreObjectIdentifier _store;
        private bool _disposed;

        private ProtectedColumns(
            MySqlGraphMutationScope frame,
            GraphBinding definition,
            GraphSourceDescriptor source,
            MySqlGraphNativeLocator locator,
            MySqlGraphPhysicalSource.Range? range,
            GraphSourceDescriptor? privateOwner,
            StoreObjectIdentifier store,
            Dictionary<IProperty, HeldColumn> columns,
            long retained
        )
        {
            _frame = frame;
            _definition = definition;
            _fixedLayout = MySqlGraphPhysicalReadBasis.HasFixedLayout(source.Metadata);
            _source = source;
            _locator = locator;
            _range = range;
            _privateOwner = privateOwner;
            _store = store;
            _columns = columns;
            _retained = retained;
        }

        /// <summary>Revokes this witness and releases its owned metadata records after any frame outcome.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Exception? failure = null;

            foreach (var column in _columns.Values)
            {
                if (column.Facts.NativeFiniteMemberHex is NativeFiniteHex native)
                {
                    failure = native.Release(failure);
                }
            }

            _columns.Clear();
            GraphReadCleanup.Throw(
                MySqlGraphMutationCleanup.Release(
                    _frame.Boundary,
                    _frame.Execution,
                    _retained,
                    failure));
        }

        internal static ValueTask<ProtectedColumns> ReadSourceAsync(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationScope.NativeObservation observation,
            GraphBinding definition,
            GraphSourceDescriptor source,
            MySqlGraphNativeLocator locator,
            IReadOnlyList<IProperty> properties,
            CancellationToken cancellationToken
        )
        {
            RequireDefinition(frame, definition, cancellationToken);
            observation.RequireScalarCurrent(frame, cancellationToken);

            if (definition.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
            {
                throw Unsupported("A protected source domain requires its actual declared source.");
            }

            locator.RequireCurrent(frame, source.Metadata);

            return ReadAsync(
                frame,
                observation,
                definition,
                source,
                locator,
                null,
                null,
                properties,
                cancellationToken);
        }

        internal static ValueTask<ProtectedColumns> ReadPrivateAsync(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationScope.NativeObservation observation,
            GraphBinding definition,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphPhysicalSource.Range heldRange,
            IReadOnlyList<IProperty> properties,
            CancellationToken cancellationToken
        )
        {
            RequireDefinition(frame, definition, cancellationToken);
            observation.RequireMetadataCurrent(frame, heldRange, binding.Source.Metadata, cancellationToken);

            return ReadAsync(
                frame,
                observation,
                definition,
                binding.Source,
                heldRange.RequireLocator(frame, binding.Source.Metadata),
                heldRange,
                binding,
                properties,
                cancellationToken);
        }

        private static async ValueTask<ProtectedColumns> ReadAsync(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationScope.NativeObservation observation,
            GraphBinding definition,
            GraphSourceDescriptor source,
            MySqlGraphNativeLocator locator,
            MySqlGraphPhysicalSource.Range? range,
            GraphPrivateProofSchema.Binding? privateBinding,
            IReadOnlyList<IProperty> properties,
            CancellationToken cancellationToken
        )
        {
            if (properties.Count == 0)
            {
                throw Unsupported("A protected native domain requires at least one actual mapped column.");
            }

            var retained = checked(1L + properties.Count);
            frame.Execution.Retain(retained);
            Column[]? actual = null;

            try
            {
                var canonical = privateBinding is null
                    ? null
                    : Canonical(definition, privateBinding);

                source = canonical?.Source ?? source;
                var metadata = source.Metadata;
                var table = new MySqlGraphMutationTable(
                    metadata,
                    frame.Lease.Context.GetService<ISqlGenerationHelper>());

                locator.RequireCurrent(frame, table);
                var store = table.Store;
                var plan = PlanColumns(definition, metadata, store, properties);
                RequireObservation(frame, observation, locator, range, metadata, cancellationToken);
                actual = await ReadCoreAsync(
                        new MySqlGraphNativeMetadataReader(frame),
                        plan.Addresses,
                        cancellationToken,
                        frame)
                    .ConfigureAwait(false);

                RequireObservation(frame, observation, locator, range, metadata, cancellationToken);
                var columns = HoldColumns(frame, plan, actual);

                RequireDefinition(frame, definition, cancellationToken);
                RequireObservation(frame, observation, locator, range, metadata, cancellationToken);

                return new ProtectedColumns(
                    frame,
                    definition,
                    source,
                    locator,
                    range,
                    canonical?.Owner,
                    store,
                    columns,
                    retained);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        retained,
                        ReleaseFiniteStorage(actual, primary)));

                throw;
            }
        }

        private static ColumnPlan PlanColumns(
            GraphBinding definition,
            IEntityType metadata,
            StoreObjectIdentifier store,
            IReadOnlyList<IProperty> properties
        )
        {
            var selected = properties.ToArray();
            List<Address> addresses = [];
            var positions = new int[selected.Length];
            var byColumn = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var declarations = new GraphNativePropertyFacts[selected.Length];
            var seen = new HashSet<IProperty>(ReferenceEqualityComparer.Instance);

            for (var index = 0; index < selected.Length; index++)
            {
                var property = selected[index];

                if (!metadata
                        .GetProperties()
                        .Contains(property)
                    || !seen.Add(property)
                    || property.GetColumnName(store) is not { } column)
                {
                    throw Unsupported("A protected column requires one exact source-property use on its table.");
                }

                declarations[index] = Declaration(definition, property, store);

                if (declarations[index].ColumnName != column)
                {
                    throw Unsupported("The observed native address differs from its exact captured column.");
                }

                if (!byColumn.TryGetValue(column, out var position))
                {
                    position = addresses.Count;
                    byColumn.Add(column, position);
                    addresses.Add(new Address(store.Schema, store.Name, column));
                }

                positions[index] = position;
            }

            return new ColumnPlan(selected, addresses, positions, declarations);
        }

        private static GraphNativePropertyFacts Declaration(
            GraphBinding definition,
            IProperty property,
            StoreObjectIdentifier store
        ) => definition.Descriptor.NativeFacts?.Properties.SingleOrDefault(fact =>
                fact.EntityName == property.DeclaringType.Name
                && fact.PropertyName == property.Name
                && fact.TableName == store.Name
                && fact.Schema == store.Schema)
            ?? throw Unsupported("The protected column has no captured native source declaration.");

        private static Dictionary<IProperty, HeldColumn> HoldColumns(
            MySqlGraphMutationScope frame,
            ColumnPlan plan,
            Column[] actual
        )
        {
            var columns = new Dictionary<IProperty, HeldColumn>(
                plan.Selected.Length,
                ReferenceEqualityComparer.Instance);

            for (var index = 0; index < plan.Selected.Length; index++)
            {
                frame.Execution.AcquireTransition();
                var column = actual[plan.Positions[index]];

                if (!MatchesDeclaredColumn(column, plan.Selected[index], plan.Declarations[index]))
                {
                    throw Unsupported("The fresh installed column differs from its captured native declaration.");
                }

                columns.Add(
                    plan.Selected[index],
                    new HeldColumn(plan.Addresses[plan.Positions[index]].ColumnName, column));
            }

            return columns;
        }

        /// <summary>Requires these same held native facts without granting participation or a proof baseline.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(frame, _frame))
            {
                throw Invariant("The protected native columns belong to another actual mutation frame.");
            }

            RequireDefinition(frame, _definition, CancellationToken.None);
            _locator.RequireCurrent(frame, _source.Metadata);
            _range?.RequireCurrent(frame);

            // WHY: PlanColumns already checked every address on this exact immutable EF entity.
            // The frame, model, locator and range above must still be current on every use.
            if (!_fixedLayout
                && !HasCurrentAddresses())
            {
                throw Invariant("The protected native table or column address changed in the actual model.");
            }
        }

        private bool HasCurrentAddresses()
        {
            if (StoreObjectIdentifier.Create(_source.Metadata, StoreObjectType.Table) is not { } store
                || !_store.Equals(store))
            {
                return false;
            }

            foreach (var (property, held) in _columns)
            {
                if (property.GetColumnName(store) != held.Name)
                {
                    return false;
                }
            }

            return true;
        }

        internal Column RequireSource(
            MySqlGraphMutationScope frame,
            GraphBinding definition,
            IProperty property
        )
        {
            RequireSameDefinition(frame, definition);

            if (_range is not null)
            {
                throw Unsupported("A private native domain cannot replace an original source domain.");
            }

            return RequireColumn(property);
        }

        /// <summary>Requires the exact original source captured by this current binding envelope.</summary>
        internal Column RequireSource(
            MySqlGraphMutationScope frame,
            GraphModelDescriptor definition,
            GraphSourceDescriptor source,
            IProperty property
        )
        {
            RequireCurrent(frame);

            if (_range is not null
                || !ReferenceEquals(_definition.Descriptor, definition)
                || !ReferenceEquals(_source, source)
                || !source
                    .Metadata
                    .GetProperties()
                    .Contains(property))
            {
                throw Unsupported("The protected native column belongs to another original source or definition.");
            }

            return RequireColumn(property);
        }

        internal Column RequirePrivate(
            MySqlGraphMutationScope frame,
            GraphBinding definition,
            GraphPrivateProofSchema.Binding canonical,
            IProperty property
        )
        {
            RequireSameDefinition(frame, definition);

            if (_range is null
                || !ReferenceEquals(_privateOwner, canonical.Owner)
                || !ReferenceEquals(_source.Metadata, canonical.Source.Metadata)
                || !canonical.Address.Contains(property))
            {
                throw Unsupported("A private domain belongs to another actual shared schema coordinate.");
            }

            return RequireColumn(property);
        }

        private Column RequireColumn(
            IProperty property
        ) => _columns.TryGetValue(property, out var column)
            ? column.Facts
            : throw Unsupported("The protected native read did not observe the requested exact property.");

        private void RequireSameDefinition(
            MySqlGraphMutationScope frame,
            GraphBinding definition
        )
        {
            RequireCurrent(frame);

            if (!ReferenceEquals(_definition.Descriptor, definition.Descriptor))
            {
                throw Unsupported("The protected column belongs to another actual graph definition.");
            }
        }

        /// <summary>Holds the requested properties, their deduplicated addresses and captured declarations.</summary>
        private readonly record struct ColumnPlan(
            IProperty[] Selected,
            List<Address> Addresses,
            int[] Positions,
            GraphNativePropertyFacts[] Declarations
        );

        private readonly record struct HeldColumn(
            string Name,
            Column Facts
        );
    }
}
