namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphCompactReferences
{
    /// <summary>Retains native unsigned correlation and benign-duplicate cleanup at the SQL boundary.</summary>
    private readonly struct NativeCompactRows : IGraphAdjacencyCompactRows
    {
        private readonly MySqlGraphWriteProtection _protection;
        private readonly MySqlGraphMutationTable _table;
        private readonly Dictionary<IProperty, object?> _identity;
        private readonly Dictionary<IProperty, object?> _witness;
        private readonly string _generated;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        public NativeCompactRows(
            MySqlGraphWriteProtection protection,
            MySqlGraphMutationTable table,
            Dictionary<IProperty, object?> identity,
            Dictionary<IProperty, object?> witness,
            string generated
        )
        {
            _protection = protection;
            _table = table;
            _identity = identity;
            _witness = witness;
            _generated = generated;
        }

        public ValueTask<ulong?> ReadAsync(
            Exception? conflict,
            CancellationToken cancellationToken
        ) => FindAsync(
            _protection,
            _table,
            _identity,
            _witness,
            _generated,
            (MySqlException?)conflict,
            cancellationToken);

        public async ValueTask<GraphAdjacencyCompactAllocation> AllocateAsync(
            CancellationToken cancellationToken
        )
        {
            var values = new Dictionary<IProperty, object?>(_identity);

            foreach (var pair in _witness)
            {
                values.TryAdd(pair.Key, pair.Value);
            }

            MySqlException? duplicate = null;

            try
            {
                // WHY: Omit generated keys: signed LastInsertedId cannot correlate unsigned native identities.
                _ = await _table
                    .InsertAsync(_protection, values, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (MySqlException failure) when (failure.Number == 1062)
            {
                duplicate = failure;
            }

            return new GraphAdjacencyCompactAllocation(null, duplicate);
        }

        public Exception Failure(
            string message
        ) => Invariant(message);
    }

    /// <summary>Uses the selected current-source witness without decoding it into model equality values.</summary>
    private readonly struct CurrentCompactRows : IGraphAdjacencyCompactRows
    {
        private readonly MySqlGraphWriteProtection.MaintenanceScope _scope;
        private readonly ulong _generation;
        private readonly MySqlGraphWriteProtection.CurrentPage _page;
        private readonly object?[] _row;
        private readonly MapAddress _address;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public CurrentCompactRows(
            MySqlGraphWriteProtection.MaintenanceScope scope,
            ulong generation,
            MySqlGraphWriteProtection.CurrentPage page,
            object?[] row,
            MapAddress address
        )
        {
            _scope = scope;
            _generation = generation;
            _page = page;
            _row = row;
            _address = address;
        }

        public ValueTask<ulong?> ReadAsync(
            Exception? conflict,
            CancellationToken cancellationToken
        ) => FindCurrentAsync(_scope.Protection, _address, (MySqlException?)conflict, cancellationToken);

        public async ValueTask<GraphAdjacencyCompactAllocation> AllocateAsync(
            CancellationToken cancellationToken
        )
        {
            MySqlException? duplicate = null;

            try
            {
                _ = await _address
                    .Table
                    .InsertRebuildOriginalAsync(
                        _scope,
                        _generation,
                        _page,
                        _row,
                        _address.Identity,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (MySqlException failure) when (failure.Number == 1062)
            {
                duplicate = failure;
            }

            return new GraphAdjacencyCompactAllocation(null, duplicate);
        }

        public Exception Failure(
            string message
        ) => Invariant(message);
    }

    /// <summary>Resolves compact-map columns without carrying an unrelated source-row capability.</summary>
    private readonly struct CompactColumns : IGraphAdjacencyColumnValues
    {
        private readonly MySqlGraphMutationTable _table;

        public CompactColumns(
            MySqlGraphMutationTable table
        )
        {
            _table = table;
        }

        /// <inheritdoc />
        public IProperty Property(
            string name
        ) => _table.Property(name);
    }

    /// <summary>Reads the exact protected native witness without copying or converting its row.</summary>
    private readonly struct CompactWitness
        : IGraphAdjacencyWitnessValues
    {
        private readonly MySqlGraphWriterSourceQuery.BoundRoot _root;
        private readonly object?[] _row;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public CompactWitness(
            MySqlGraphWriterSourceQuery.BoundRoot root,
            object?[] row
        )
        {
            _root = root;
            _row = row;
        }

        /// <inheritdoc />
        public IProperty WitnessColumn(
            IProperty selected
        ) => selected;

        /// <inheritdoc />
        public object? PrincipalValue(
            IProperty property,
            StoreObjectIdentifier table
        ) => _root.Value(_row, property);
    }
}
