namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphWorksetQuery
{
    /// <summary>Examines an entire stable Current portion through ordinary native EF source joins.</summary>
    private sealed partial class Cursor<TGraphKey, TNodeKey, TEdgeKey> : IGraphEdgeCursor<TNodeKey, TEdgeKey>,
        IDisposable
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private const int MaximumBatchSize = 128;
        private readonly GraphTraversalDirection _direction;
        private readonly GraphWorksetPortion<TNodeKey> _portion;
        private readonly GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
        private readonly IEntityType _rowMetadata;
        private readonly MySqlGraphSession _session;
        private readonly MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
        private readonly MySqlGraphWorkset<TNodeKey> _workset;
        private MySqlGraphAddressQuery? _address;
        private bool _addressBound;
        private bool _disposed;
        private int _offset;
        private int _sourceIndex;

        internal Cursor(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
            MySqlGraphSession session,
            MySqlGraphWorkset<TNodeKey> workset,
            GraphWorksetPortion<TNodeKey> portion,
            GraphTraversalDirection direction
        )
        {
            _request = request;
            _source = source;
            _session = session;
            _workset = workset;
            _portion = portion;
            _direction = direction;
            _rowMetadata = session.Descriptor.Workset.Model
                .FindEntityType(session.Descriptor.Workset.NodeEntityName)!;
        }

        public void Dispose()
        {
            _address?.Dispose();
            _disposed = true;
        }

        public async ValueTask<GraphEdgeBatch<TNodeKey, TEdgeKey>?> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _session.Validate(cancellationToken);

            while (_sourceIndex < _source.EdgeSources.Count)
            {
                var edge = _source.EdgeSources[_sourceIndex];

                if (!_addressBound)
                {
                    _address = MySqlGraphAddressQuery.Bind(_session, edge);
                    _addressBound = true;
                }

                var adjacency = await _source
                    .AdjacencyAsync(cancellationToken)
                    .ConfigureAwait(false);

                var joined = Join(edge, adjacency);
                var row = Expression.Parameter(joined.ElementType, "joined");
                var current = Expression.Property(row, "Current");
                var original = Expression.Property(row, "Original");
                var locator = MySqlGraphSourceQuery.Locator(edge);
                var sequence = MySqlGraphProjection.Property(current, _rowMetadata.FindProperty("Sequence")!);
                var candidatesQuery = CreateCandidateQuery(joined, row, original, locator, sequence);

                var capacity = Capacity();

                if (capacity == 0)
                {
                    var exists = await candidatesQuery
                        .AnyAsync(cancellationToken)
                        .ConfigureAwait(false);

                    _session.Validate(cancellationToken);
                    RequireNoCandidate(exists);

                    AdvanceSource();

                    continue;
                }

                using var candidates = await MySqlGraphRows<MySqlGraphWorksetCandidate>
                    .ReadAsync(
                        candidatesQuery,
                        _session.Execution,
                        capacity,
                        cancellationToken)
                    .ConfigureAwait(false);

                _session.Validate(cancellationToken);

                if (candidates is null
                    || candidates.Count == 0)
                {
                    AdvanceSource();

                    continue;
                }

                for (var index = 0; index < candidates.Count; index++)
                {
                    _session.Execution.AcquireTransition();
                }

                var selected = SelectCandidateAddresses(sequence, original, locator, candidates);

                var admissionRoot = MySqlGraphSourceQuery.Where(joined, Expression.Lambda(selected, row));
                var projection = Projection(edge, original, current);
                using var read = await MySqlGraphRows<MySqlGraphWorksetEdgeRow<TNodeKey>>
                    .ReadAsync(
                        MySqlGraphSourceQuery.Select<MySqlGraphWorksetEdgeRow<TNodeKey>>(
                            admissionRoot,
                            Expression.Lambda(projection, row)),
                        _session.Execution,
                        candidates.Count,
                        cancellationToken)
                    .ConfigureAwait(false);

                _session.Validate(cancellationToken);

                return Batch(read, candidates);
            }

            return null;
        }

        public ValueTask DisposeAsync()
        {
            Dispose();

            return ValueTask.CompletedTask;
        }

        /// <summary>Admits exactly the read candidates into a batch and advances past the last one.</summary>
        private GraphEdgeBatch<TNodeKey, TEdgeKey> Batch(
            MySqlGraphRows<MySqlGraphWorksetEdgeRow<TNodeKey>>? admitted,
            MySqlGraphRows<MySqlGraphWorksetCandidate> candidates
        )
        {
            if (admitted is null
                || admitted.Count != candidates.Count)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.SessionChanged,
                    "The frontier candidate relation changed inside its native read view.");
            }

            var batch = new GraphEdgeBatch<TNodeKey, TEdgeKey>(_session.Execution, admitted.Count);

            try
            {
                AppendAdmittedRows(batch, admitted);

                if (_address is null)
                {
                    _offset = checked(_offset + candidates.Count);
                }
                else
                {
                    var last = candidates[^1];
                    _address.MoveAfter(last.Sequence, last.Locator);
                }

                return batch;
            }
            catch (Exception primary)
            {
                try
                {
                    batch.Dispose();
                }
                catch (Exception cleanup)
                {
                    throw new AggregateException(primary, cleanup);
                }

                throw;
            }
        }

        private void AdvanceSource()
        {
            _address?.Dispose();
            _address = null;
            _addressBound = false;
            _sourceIndex++;
            _offset = 0;
        }
    }
}
