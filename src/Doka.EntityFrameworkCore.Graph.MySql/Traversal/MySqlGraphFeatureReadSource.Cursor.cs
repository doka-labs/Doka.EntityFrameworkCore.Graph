namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Pages one actual source relation, including a bounded multi-owner native child join.</summary>
    internal sealed class Cursor : IGraphFeatureCursor<TNodeKey>
    {
        private readonly MySqlGraphAddressQuery? _address;
        private readonly MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> _owner;
        private readonly Expression _ownerOrdinal;
        private readonly ParameterExpression _parameter;
        private readonly Page? _parents;
        private readonly IReadOnlyList<GraphRoleDescriptor> _roles;
        private readonly IQueryable _root;
        private readonly Expression _row;
        private readonly GraphSourceDescriptor _source;
        private bool _disposed;
        private int _offset;

        internal Cursor(
            MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> owner,
            GraphSourceDescriptor source,
            IReadOnlyList<GraphRoleDescriptor> roles,
            IQueryable root,
            ParameterExpression parameter,
            Expression row,
            Expression ownerOrdinal,
            Page? parents
        )
        {
            _owner = owner;
            _source = source;
            _roles = roles;
            _root = root;
            _parameter = parameter;
            _row = row;
            _ownerOrdinal = ownerOrdinal;
            _parents = parents;
            owner._session.Execution.Retain(1);

            try
            {
                _address = parents is null
                    ? MySqlGraphAddressQuery.Bind(owner._session, source)
                    : null;
            }
            catch
            {
                owner._session.Execution.Release(1);

                throw;
            }
        }

        async ValueTask<IGraphFeaturePage<TNodeKey>?> IGraphFeatureCursor<TNodeKey>.ReadAsync(
            int maximum,
            CancellationToken cancellationToken
        ) => await ReadAsync(maximum, cancellationToken)
            .ConfigureAwait(false);

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            try
            {
                _address?.Dispose();
            }
            finally
            {
                _owner._session.Execution.Release(1);
            }
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Reads one bounded page; its parent page must remain owned while this cursor is used.</summary>
        internal async ValueTask<Page?> ReadAsync(
            int maximum,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
            _parents?.RequireCurrent(_owner);
            var session = _owner._session;
            session.Validate(cancellationToken);
            await _owner
                .QualifyAsync(_source, _roles, cancellationToken)
                .ConfigureAwait(false);

            var root = _address is null
                ? _root
                : _address.Direct(_root);

            var locator = MySqlGraphSourceQuery.Locator(_source);

            // WHY: Ordering is shared with the final projection; candidate selection has no address filter yet.
            var ordered = Ordered(root, _parameter, _row, _ownerOrdinal, locator);

            var coordinates = locator
                .Select(property => Expression.Convert(
                    MySqlGraphProjection.Property(_row, property),
                    typeof(object)))
                .ToList();

            if (_parents is not null)
            {
                coordinates.Add(Expression.Convert(_ownerOrdinal, typeof(object)));
            }

            var candidate = Expression.New(
                typeof(MySqlGraphCandidate)
                    .GetConstructors()
                    .Single(),
                Expression.NewArrayInit(typeof(object), coordinates));

            var query = MySqlGraphSourceQuery.Select<MySqlGraphCandidate>(
                ordered,
                Expression.Lambda(candidate, _parameter));

            if (_address is null)
            {
                query = query.Skip(_offset);
            }

            var capacity = Math.Min(maximum, 128);

            if (session.Execution.RemainingRetainedRecords is { } remaining)
            {
                capacity = (int)Math.Min(capacity, Math.Max(1, (remaining - 4) / 4));
            }

            using var candidates = await MySqlGraphRows<MySqlGraphCandidate>
                .ReadAsync(
                    query,
                    session.Execution,
                    capacity,
                    cancellationToken)
                .ConfigureAwait(false);

            session.Validate(cancellationToken);

            if (candidates is null
                || candidates.Count == 0)
            {
                return null;
            }

            var page = await _owner
                .ProjectAsync(
                    _source,
                    _roles,
                    _root,
                    _parameter,
                    _row,
                    _ownerOrdinal,
                    candidates.Rows,
                    cancellationToken,
                    _parents)
                .ConfigureAwait(false);

            if (_address is null)
            {
                _offset = checked(_offset + candidates.Count);
            }
            else
            {
                _address.MoveAfter(0, candidates[^1].Locator);
            }

            return page;
        }
    }
}
