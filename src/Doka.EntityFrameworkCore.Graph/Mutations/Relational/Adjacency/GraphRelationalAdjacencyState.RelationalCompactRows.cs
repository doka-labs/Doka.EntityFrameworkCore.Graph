namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>Keeps mapped conversion and complete row equality in the portable provider boundary.</summary>
    private readonly struct RelationalCompactRows : IGraphAdjacencyCompactRows
    {
        private readonly GraphRelationalMutationStore _store;
        private readonly GraphSourceDescriptor _table;
        private readonly IReadOnlyDictionary<IProperty, object?> _identity;
        private readonly IReadOnlyDictionary<IProperty, object?> _values;
        private readonly string _generated;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        public RelationalCompactRows(
            GraphRelationalMutationStore store,
            GraphSourceDescriptor table,
            IReadOnlyDictionary<IProperty, object?> identity,
            IReadOnlyDictionary<IProperty, object?> values,
            string generated
        )
        {
            _store = store;
            _table = table;
            _identity = identity;
            _values = values;
            _generated = generated;
        }

        public async ValueTask<ulong?> ReadAsync(
            Exception? conflict,
            CancellationToken cancellationToken
        )
        {
            using var found = await FindAsync(_store, _table, _identity, cancellationToken)
                .ConfigureAwait(false);

            if (found is null)
            {
                return null;
            }

            if (!await _store
                .MatchAsync(found, _values, cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("A compact reference has a different complete native physical witness.");
            }

            return Number(found, _generated);
        }

        public async ValueTask<GraphAdjacencyCompactAllocation> AllocateAsync(
            CancellationToken cancellationToken
        )
        {
            var property = Property(_table, _generated);
            var result = await _store
                .InsertAsync(_table, _values, [property], cancellationToken)
                .ConfigureAwait(false);

            if (!result.TryGetValue(property, out var value)
                || value is not ulong number)
            {
                throw Invalid("A native compact allocator did not return a mapped unsigned identifier.");
            }

            return new GraphAdjacencyCompactAllocation(number, null);
        }

        public Exception Failure(
            string message
        ) => Invalid(message);
    }
}
