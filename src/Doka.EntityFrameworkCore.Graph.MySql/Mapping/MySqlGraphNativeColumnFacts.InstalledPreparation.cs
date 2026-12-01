namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeColumnFacts
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Retains actual schema and MDL without granting installed ownership or rows.</summary>
    internal sealed class InstalledPreparation : IDisposable
    {
        private readonly GraphBinding _binding;
        private readonly MySqlGraphMutationScope _frame;
        private readonly GraphObservedRelationLayout _layout;
        private readonly Column[] _observed;
        private readonly MySqlGraphMutationTable _owner;
        private readonly MySqlGraphNativeLocator _ownerLocator;
        private readonly MySqlGraphInstalledObservedClaim _pending;
        private readonly long _retained;
        private readonly MySqlGraphNativeLocator _rowLocator;
        private readonly MySqlGraphMutationTable _rows;
        private readonly ProtectedColumns _source;
        private bool _disposed;

        private InstalledPreparation(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            MySqlGraphInstalledObservedClaim pending,
            MySqlGraphMutationTable rows,
            MySqlGraphMutationTable owner,
            MySqlGraphNativeLocator rowLocator,
            MySqlGraphNativeLocator ownerLocator,
            Column[] observed,
            long retained
        )
        {
            _frame = frame;
            _binding = binding;
            _layout = layout;
            _source = source;
            _pending = pending;
            _rows = rows;
            _owner = owner;
            _rowLocator = rowLocator;
            _ownerLocator = ownerLocator;
            _observed = observed;
            _retained = retained;
            Fields = observed
                .Skip(2)
                .Take(layout.Fields.Count)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        internal Column[] Fields { get; }

        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        private static GraphInstalledObservedLayout RequireStorage(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            MySqlGraphInstalledObservedClaim pending,
            CancellationToken cancellationToken
        )
        {
            RequireDefinition(frame, binding, cancellationToken);
            layout.RequireDefinition(binding.Descriptor);
            pending.RequireDeclarationCurrent(frame, binding);
            var storage = pending.Storage;
            if (!ReferenceEquals(storage.Observed, layout))
            {
                throw Invariant("The installed preparation belongs to another actual principal purpose.");
            }

            return storage;
        }

        private static IProperty[] RowProperties(
            GraphInstalledObservedLayout storage
        )
        {
            var properties = new IProperty[storage.StoredFields.Count + 2];
            properties[0] = storage.RowOperationId;
            properties[1] = storage.RowSequence;

            for (var index = 0; index < storage.StoredFields.Count; index++)
            {
                properties[index + 2] = storage.StoredFields[index];
            }

            return properties;
        }

        private static long RetainedCount(
            GraphInstalledObservedLayout storage
        )
        {
            var retained = 8L + 4L * storage.StoredFields.Count;

            foreach (var index in storage.Rows.GetIndexes())
            {
                retained += index.Properties.Count + 1;
            }

            return checked(retained);
        }

        private static Address[] InstalledAddresses(
            GraphInstalledObservedLayout storage,
            IProperty[] rowProperties,
            MySqlGraphMutationTable rows,
            MySqlGraphMutationTable owner
        )
        {
            var addresses = new Address[rowProperties.Length + 1];

            for (var index = 0; index < rowProperties.Length; index++)
            {
                addresses[index] = new Address(
                    rows.Store.Schema,
                    rows.Store.Name,
                    rowProperties[index]
                        .GetColumnName(rows.Store)
                    ?? throw Unsupported("An installed staging field lost its physical column."));
            }

            addresses[^1] = new Address(
                owner.Store.Schema,
                owner.Store.Name,
                storage.OwnerOperationId.GetColumnName(owner.Store)
                ?? throw Unsupported("The installed owner lost its operation column."));

            return addresses;
        }

        /// <summary>Requires every observed staging field to match its mapping and protected source domain.</summary>
        private static void RequireObservedFields(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            GraphInstalledObservedLayout storage,
            MySqlGraphMutationTable rows,
            IProperty[] rowProperties,
            Column[] observed
        )
        {
            for (var index = 0; index < rowProperties.Length; index++)
            {
                var property = rowProperties[index];
                if (!MatchesMappedColumn(observed[index], property, property.IsColumnNullable(rows.Store)))
                {
                    throw Unsupported("The actual installed field differs from its exact declared native mapping.");
                }

                if (index >= 2)
                {
                    var original = source.RequireSource(
                        frame,
                        binding.Descriptor,
                        layout.Source,
                        layout.Fields[index - 2].Origin);

                    if (observed[index].Nullable != original.Nullable
                        || !SameCopiedDomain(original, observed[index])
                        || (IsFinite(original)
                            && !original.NativeFiniteMemberHex!
                                .SequenceEqual(observed[index].NativeFiniteMemberHex!)))
                    {
                        throw Unsupported("The installed copied field differs from its protected source domain.");
                    }
                }
            }

            if (!MatchesMappedColumn(observed[^1], storage.OwnerOperationId, false)
                || !SameCopiedDomain(observed[0], observed[^1]))
            {
                throw Unsupported("The installed operation owner and source rows have different native domains.");
            }
        }

        private static string OwnerConstraintName(
            GraphInstalledObservedLayout storage,
            MySqlGraphMutationTable rows,
            MySqlGraphMutationTable owner
        ) => storage
                .Rows
                .GetForeignKeys()
                .Single()
                .GetConstraintName(rows.Store, owner.Store)
            ?? throw Unsupported("The installed stage lost its declared owner constraint name.");

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        internal static async ValueTask<InstalledPreparation> ReadAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphObservedRelationLayout layout,
            ProtectedColumns source,
            MySqlGraphInstalledObservedClaim pending,
            CancellationToken cancellationToken
        )
        {
            var storage = RequireStorage(frame, binding, layout, pending, cancellationToken);
            var retained = RetainedCount(storage);

            frame.Execution.Retain(retained);
            Column[]? observed = null;
            try
            {
                var helper = frame.Lease.Context.GetService<ISqlGenerationHelper>();
                var rows = new MySqlGraphMutationTable(storage.Rows, helper);
                var owner = new MySqlGraphMutationTable(storage.Owner, helper);

                // WHY: Preparation needs MDL and schema identity; empty operation gaps would block unrelated claims.
                var rowLocator = await MySqlGraphWriteProtection
                    .AcquireMetadataLocatorAsync(
                        frame,
                        rows,
                        cancellationToken)
                    .ConfigureAwait(false);

                var ownerLocator = await MySqlGraphWriteProtection
                    .AcquireMetadataLocatorAsync(
                        frame,
                        owner,
                        cancellationToken)
                    .ConfigureAwait(false);

                RequireInstalled(
                    frame,
                    binding,
                    layout,
                    source,
                    pending,
                    rows,
                    owner,
                    rowLocator,
                    ownerLocator,
                    cancellationToken);

                using var observation = frame.BeginNativeScalarObservation(cancellationToken);
                var reader = new MySqlGraphNativeMetadataReader(frame);
                var rowProperties = RowProperties(storage);

                var addresses = InstalledAddresses(storage, rowProperties, rows, owner);

                observed = await ReadCoreAsync(reader, addresses, cancellationToken, frame)
                    .ConfigureAwait(false);

                observation.RequireScalarCurrent(frame, cancellationToken);
                RequireInstalled(
                    frame,
                    binding,
                    layout,
                    source,
                    pending,
                    rows,
                    owner,
                    rowLocator,
                    ownerLocator,
                    cancellationToken);

                RequireObservedFields(
                    frame,
                    binding,
                    layout,
                    source,
                    storage,
                    rows,
                    rowProperties,
                    observed);

                await RequireInstalledProducersAsync(
                        reader,
                        frame.Execution,
                        binding,
                        rows,
                        owner,
                        rowProperties,
                        storage.OwnerOperationId,
                        observed,
                        cancellationToken)
                    .ConfigureAwait(false);

                await RequireInstalledIndexesAsync(frame, storage.Rows, rows.Store, cancellationToken)
                    .ConfigureAwait(false);

                await RequireInstalledIndexesAsync(frame, storage.Owner, owner.Store, cancellationToken)
                    .ConfigureAwait(false);

                var foreignName = OwnerConstraintName(storage, rows, owner);

                await RequireInstalledConstraintsAsync(reader, rows, foreignName, cancellationToken)
                    .ConfigureAwait(false);

                await RequireInstalledConstraintsAsync(reader, owner, null, cancellationToken)
                    .ConfigureAwait(false);

                await RequireInstalledOwnerAsync(reader, storage, rows, owner, cancellationToken)
                    .ConfigureAwait(false);

                observation.RequireScalarCurrent(frame, cancellationToken);
                RequireInstalled(
                    frame,
                    binding,
                    layout,
                    source,
                    pending,
                    rows,
                    owner,
                    rowLocator,
                    ownerLocator,
                    cancellationToken);

                return new InstalledPreparation(
                    frame,
                    binding,
                    layout,
                    source,
                    pending,
                    rows,
                    owner,
                    rowLocator,
                    ownerLocator,
                    observed,
                    retained);
            }
            catch (Exception primary)
            {
                primary = ReleaseFiniteStorage(observed, primary) ?? primary;
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        frame.Boundary,
                        frame.Execution,
                        retained,
                        primary));

                throw;
            }
        }

        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            MySqlGraphInstalledObservedClaim pending
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!ReferenceEquals(frame, _frame)
                || !ReferenceEquals(binding, _binding)
                || !ReferenceEquals(pending, _pending))
            {
                throw Invariant("The native installed preparation belongs to another actual pending claim.");
            }

            RequireInstalled(
                frame,
                binding,
                _layout,
                _source,
                pending,
                _rows,
                _owner,
                _rowLocator,
                _ownerLocator,
                CancellationToken.None);
        }

        internal Exception? Release(
            Exception? primary
        )
        {
            if (_disposed)
            {
                return primary;
            }

            _disposed = true;
            primary = ReleaseFiniteStorage(_observed, primary);
            Array.Clear(Fields);
            Array.Clear(_observed);

            return MySqlGraphMutationCleanup.Release(_frame.Boundary, _frame.Execution, _retained, primary);
        }
    }
}
