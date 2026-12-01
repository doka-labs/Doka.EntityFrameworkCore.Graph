namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Owns one selected original page and its exact native row correspondence.</summary>
    internal sealed class Page : IGraphFeaturePage<TNodeKey>
    {
        private readonly MySqlGraphCandidate[] _candidates;
        private readonly Expression _ordinal;
        private readonly bool _original;
        private readonly MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> _owner;
        private readonly ParameterExpression _parameter;
        private readonly Page? _parents;
        private readonly Expression _row;
        private MySqlGraphRows<GraphRelationalFeatureRow<TNodeKey>>? _rows;

        internal Page(
            MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> owner,
            GraphSourceDescriptor source,
            IQueryable query,
            ParameterExpression parameter,
            Expression row,
            Expression ownerOrdinal,
            MySqlGraphCandidate[] candidates,
            MySqlGraphRows<GraphRelationalFeatureRow<TNodeKey>> rows,
            Page? parents
        )
        {
            _owner = owner;
            Source = source;
            _candidates = candidates;
            _rows = rows;
            _parents = parents;
            _original = ReferenceEquals(parameter, row);
            Query = query;
            _parameter = parameter;
            _row = row;
            _ordinal = MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>.Ordinal(
                row,
                ownerOrdinal,
                MySqlGraphSourceQuery.Locator(source),
                candidates);
        }

        internal IQueryable Query { get; }
        private bool IsDisposed => _rows is null;

        public GraphSourceDescriptor Source { get; }
        public int Count => Rows.Count;

        public IReadOnlyList<GraphRelationalFeatureRow<TNodeKey>> Rows => (_rows
            ?? throw new ObjectDisposedException(nameof(Page))).Rows;

        public void Dispose()
        {
            if (_rows is not { } rows)
            {
                return;
            }

            _rows = null;
            var failure = GraphReadCleanup.Capture(rows, null);
            failure = GraphReadCleanup.Release(_owner._session.Execution, _candidates.Length + 1L, failure);
            Array.Clear(_candidates);
            GraphReadCleanup.Throw(failure);
        }

        internal Expression Row(
            Expression parameter
        ) => MySqlGraphProjection.Replace(_row, _parameter, parameter);

        internal Expression Ordinal(
            Expression parameter
        )
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            _parents?.RequireCurrent(_owner);

            return MySqlGraphProjection.Replace(_ordinal, _parameter, parameter);
        }

        internal Expression OrdinalForOriginal(
            Expression row
        )
        {
            if (!_original)
            {
                throw Invalid("An opaque structural owner requires its actual original source page.");
            }

            return MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>.Ordinal(
                row,
                Expression.Constant(-1),
                MySqlGraphSourceQuery.Locator(Source),
                _candidates);
        }

        internal void RequireCurrent(
            MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey> owner
        )
        {
            ObjectDisposedException.ThrowIf(IsDisposed, this);
            _parents?.RequireCurrent(owner);

            if (!ReferenceEquals(_owner._session, owner._session))
            {
                throw Invalid("Feature pages cannot cross their actual native read session.");
            }
        }
    }
}
