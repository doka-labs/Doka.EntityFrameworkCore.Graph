namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Pages one actual source relation, including a bounded multi-owner native child join.</summary>
    internal sealed class Cursor : IGraphFeatureCursor<TNodeKey>
    {
        private readonly GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> _owner;
        private readonly Expression _ownerOrdinal;
        private readonly ParameterExpression _parameter;
        private readonly Page? _parents;
        private readonly IReadOnlyList<GraphRoleDescriptor> _roles;
        private readonly IQueryable _root;
        private readonly Expression _row;
        private readonly GraphSourceDescriptor _source;

        private bool _disposed;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private object?[]? _last;
        private IQueryable? _nativeRoot;
        private int _offset;

        internal Cursor(
            GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> owner,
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

            _last = null;
            _owner._session.Execution.Release(1);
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
            session.Validate(session.Execution, cancellationToken);
            await _owner
                .QualifyAsync(_source, _roles, cancellationToken)
                .ConfigureAwait(false);

            var nativeRoot = _nativeRoot ??= _owner._source.Identity.BindNativeDomains(_root);
            var query = CandidateQuery(session, nativeRoot);

            var capacity = Math.Min(maximum, 128);

            if (session.Execution.RemainingRetainedRecords is { } remaining)
            {
                capacity = (int)Math.Min(capacity, Math.Max(1, (remaining - 4) / 4));
            }

            using var candidates = await GraphRelationalRows<GraphRelationalCandidate>
                .ReadAsync(
                    query,
                    session.Execution,
                    capacity,
                    cancellationToken)
                .ConfigureAwait(false);

            session.Validate(session.Execution, cancellationToken);

            if (candidates is null
                || candidates.Count == 0)
            {
                return null;
            }

            var page = await _owner
                .ProjectAsync(
                    _source,
                    _roles,
                    nativeRoot,
                    _parameter,
                    _row,
                    _ownerOrdinal,
                    candidates.Rows,
                    cancellationToken,
                    _parents)
                .ConfigureAwait(false);

            Advance(candidates);

            return page;
        }

        /// <summary>Selects the next ordered candidate locators after the cursor position or parent offset.</summary>
        private IQueryable<GraphRelationalCandidate> CandidateQuery(
            GraphRelationalReadSession session,
            IQueryable nativeRoot
        )
        {
            var root = _parents is null && _last is not null
                ? _owner._source.Platform.SeekAfter(
                    session.Context,
                    nativeRoot,
                    _source,
                    GraphRelationalSourceQuery.Locator(_source),
                    _last)
                : nativeRoot;

            var locator = GraphRelationalSourceQuery.Locator(_source);

            // WHY: Ordering is shared with the final projection; candidate selection has no address filter yet.
            var ordered = Ordered(root, _parameter, _row, _ownerOrdinal, locator);

            var coordinates = locator
                .Select(property => Expression.Convert(
                    GraphRelationalProjection.Property(_row, property),
                    typeof(object)))
                .ToList();

            if (_parents is not null)
            {
                coordinates.Add(Expression.Convert(_ownerOrdinal, typeof(object)));
            }

            var candidate = Expression.New(
                typeof(GraphRelationalCandidate)
                    .GetConstructors()
                    .Single(),
                Expression.NewArrayInit(typeof(object), coordinates));

            var query = GraphRelationalSourceQuery.Select<GraphRelationalCandidate>(
                ordered,
                Expression.Lambda(candidate, _parameter));

            if (_parents is not null)
            {
                query = query.Skip(_offset);
            }

            return query;
        }

        private void Advance(
            GraphRelationalRows<GraphRelationalCandidate> candidates
        )
        {
            if (_parents is not null)
            {
                _offset = checked(_offset + candidates.Count);
            }
            else
            {
                _last = candidates[^1].Locator;
            }
        }
    }
}
