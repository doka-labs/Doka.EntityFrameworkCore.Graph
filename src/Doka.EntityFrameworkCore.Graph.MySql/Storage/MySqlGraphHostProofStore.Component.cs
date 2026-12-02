namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphHostProofStore
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Binds one selected scalar to its existing physical owner and ordinary snapshot root.</summary>
    internal sealed class Component
    {
        public Component(
            Range range,
            IProperty property,
            IQueryable snapshotRoot
        )
        {
            Range = range;
            Property = property;
            SnapshotRoot = snapshotRoot;
        }

        internal Range Range { get; }
        internal IProperty Property { get; }
        internal IQueryable SnapshotRoot { get; }

        /// <summary>Returns the actual locked owner or absence without initializing private storage.</summary>
        internal async ValueTask<CurrentComponent?> ReadCurrentAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var observed = await ReadCoreAsync(scope, null, cancellationToken)
                .ConfigureAwait(false);

            return observed.Current;
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Compares a predecessor through its mapping against the current native column.</summary>
        internal ValueTask<CurrentComparison> CompareCurrentAsync(
            MySqlGraphMutationScope scope,
            IProperty expectedProperty,
            object? expectedValue,
            CancellationToken cancellationToken
        )
        {
            ArgumentNullException.ThrowIfNull(expectedProperty);

            return ReadCoreAsync(
                scope,
                new Expected(expectedProperty, Snapshot(expectedProperty, expectedValue)),
                cancellationToken);
        }

        /// <summary>Tests a requested scope against an already protected complete native owner tuple.</summary>
        internal async ValueTask<bool> ContainsOwnerAsync(
            MySqlGraphMutationScope scope,
            OwnerAddress protectedOwner,
            CancellationToken cancellationToken
        )
        {
            ArgumentNullException.ThrowIfNull(protectedOwner);
            scope.RequireHostBinding(Range.Binding);

            if (Range.DomainKey is { } key
                && !await MySqlGraphNativeLiteralEquality
                    .MatchAsync(
                        scope,
                        key,
                        Range.DomainOperand ?? throw Invariant("The requested native domain operand is absent."),
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                return false;
            }

            // WHY: The literal matcher owns its separate observation. Keep all remaining
            // native preparation and cleanup inside one loan without minting another owner witness.
            using var nativeObservation = scope.BeginNativeScalarObservation(cancellationToken);
            var table = Range.Table;
            var runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            var database = table.Store.Schema
                ?? runtime.Database
                ?? throw Invariant("The requested proof owner has no actual native database.");

            if (!StringComparer.Ordinal.Equals(database, protectedOwner.Database)
                || !StringComparer.Ordinal.Equals(table.Store.Name, protectedOwner.Store.Name))
            {
                return false;
            }

            var primary = table.Metadata.FindPrimaryKey()
                ?? throw Invariant("A protected proof owner requires its original complete primary key.");

            if (primary.Properties.Count != protectedOwner.Properties.Count)
            {
                return false;
            }

            List<MySqlGraphParameter> parameters = [];
            var clauses = new List<string>(protectedOwner.Properties.Count + 1)
            {
                table.Match(Range.DetachedValues(), parameters),
            };

            AppendOwnerTuple(table, primary.Properties, protectedOwner, parameters, clauses);
            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexForScalarAsync(
                    scope,
                    table,
                    primary.Properties,
                    nativeObservation,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!StringComparer.Ordinal.Equals(index, "PRIMARY"))
            {
                throw Invariant("The requested proof owner lost its qualified original physical primary key.");
            }

            // WHY: Both predicates anchor the existing protected PK on the actual native table.
            // A separately boxed or CI-equivalent graph key can match; another domain cannot borrow it.
            return await ReadOwnerMatchAsync(
                    scope,
                    table,
                    index,
                    parameters,
                    clauses,
                    nativeObservation,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        private IProperty[] OwnerProjection()
        {
            var projection = new IProperty[Range.Locator.Count + 1];

            for (var ordinal = 0; ordinal < Range.Locator.Count; ordinal++)
            {
                projection[ordinal] = Range.Locator[ordinal];
            }

            projection[^1] = Property;

            return projection;
        }

        // WHY: Locator values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
        // object.
        /// <summary>Decodes the current owner address and proof component of the read row.</summary>
        private CurrentComponent CurrentOf(
            MySqlDataReader reader,
            MySqlGraphMutationTable table,
            string? runtimeDatabase
        )
        {
            var address = new object?[Range.Locator.Count];

            for (var ordinal = 0; ordinal < address.Length; ordinal++)
            {
                address[ordinal] = Snapshot(
                    Range.Locator[ordinal],
                    MySqlGraphValueReader.ReadValue(
                        reader,
                        ordinal,
                        Range
                            .Locator[ordinal]
                            .GetRelationalTypeMapping()));
            }

            var database = table.Store.Schema
                ?? runtimeDatabase
                ?? throw Invariant("The actual proof owner has no resolved native database address.");

            var owner = new OwnerAddress(table.Metadata, table.Store, database, Range.Locator, address);
            var value = MySqlGraphValueReader.ReadValue(
                reader,
                address.Length,
                Property.GetRelationalTypeMapping());

            return new CurrentComponent(owner, Property, value);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private async ValueTask<CurrentComparison> ReadCoreAsync(
            MySqlGraphMutationScope scope,
            Expected? expected,
            CancellationToken cancellationToken
        )
        {
            // WHY: Owner stamps consume decoded locator values. A raw range drain does not
            // establish the separate model roundtrip required by that consumer.
            MySqlGraphWriterSourceQuery.ValidatePhysicalLocator(Range.Locator);
            scope.RequireHostBinding(Range.Binding);
            var table = Range.Table;
            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    scope,
                    table,
                    Range.ScopeProperties,
                    cancellationToken)
                .ConfigureAwait(false);

            var projection = OwnerProjection();
            var comparison = expected is null
                ? null
                : new MySqlGraphNativeProtectionRead.Comparison(
                    Property,
                    expected.Property,
                    Snapshot(expected.Property, expected.Value));

            var runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphNativeProtectionRead? read = null;
            Exception? failure = null;
            CurrentComponent? current = null;
            var matches = false;

            try
            {
                read = await MySqlGraphNativeProtectionRead
                    .OpenAsync(
                        scope,
                        table,
                        projection,
                        Range.DetachedValues(),
                        index,
                        MySqlGraphWriterLock.Update,
                        cancellationToken,
                        comparison: comparison)
                    .ConfigureAwait(false);

                // WHY: A Host-returned wrapper owns cleanup, but cannot manufacture native
                // owner absence, token values or the result of the actual mapped comparison.
                var reader = read.RequireNativeReader();

                if (await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    scope.Execution.AcquireTransition();
                    current = CurrentOf(reader, table, runtime.Database);
                    matches = expected is not null && reader.GetBoolean(Range.Locator.Count + 1);

                    if (await reader
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Invariant("A current proof-owner domain is not a unique complete physical tuple.");
                    }
                }

                scope.Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
            finally
            {
                failure = await MySqlGraphMutationCleanup
                    .DisposeAsync(scope.Boundary, read, failure)
                    .ConfigureAwait(false);
            }

            GraphReadCleanup.Throw(failure);

            if (read is null)
            {
                throw Invariant("The proof owner has no completed actual native protection read.");
            }

            await read
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);

            scope.Validate(cancellationToken);

            return new CurrentComparison(current, matches);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private sealed record Expected(
            IProperty Property,
            object? Value
        );
    }
}
