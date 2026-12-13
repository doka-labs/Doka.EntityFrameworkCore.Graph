namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Reads stable bounded original pages, charges candidates, then evaluates native admission in batches.
/// </summary>
internal sealed partial class MySqlGraphEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey>, IGraphPrefetchEdgeCursor<TNodeKey, TEdgeKey>, IDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private const int MaximumBatchSize = 128;
    private readonly TNodeKey _current;
    private readonly GraphTraversalDirection _direction;
    private readonly IReadOnlyList<GraphSourceDescriptor> _edges;
    private readonly GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> _request;
    private readonly MySqlGraphSession _session;
    private readonly MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private MySqlGraphAddressQuery? _address;
    private bool _addressBound;
    private bool _disposed;
    private int _offset;
    private MySqlGraphRows<MySqlGraphCandidate>? _prefetched;
    private bool _preparing;
    private Func<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>>? _roles;
    private int _sourceIndex;

    internal MySqlGraphEdgeCursor(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        MySqlGraphSession session,
        TNodeKey current,
        GraphTraversalDirection direction,
        Func<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>>? roles = null
    )
    {
        _request = request;
        _source = source;
        _session = session;
        _current = current;
        _direction = direction;
        _edges = source.EdgeSources;
        _roles = roles;
    }

    /// <summary>Gets the feature page corresponding exactly to the most recently returned edge batch.</summary>
    private MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>.Page? CurrentFeatures { get; set; }

    public void Dispose()
    {
        var failure = GraphReadCleanup.Capture(_prefetched, null);
        _prefetched = null;
        failure = GraphReadCleanup.Capture(CurrentFeatures, failure);
        CurrentFeatures = null;
        failure = GraphReadCleanup.Capture(_address, failure);
        _disposed = true;
        GraphReadCleanup.Throw(failure);
    }

    IGraphFeaturePage<TNodeKey>? IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey>.CurrentFeatures => CurrentFeatures;

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    public async ValueTask<GraphEdgeBatch<TNodeKey, TEdgeKey>?> ReadAsync(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _session.Validate(cancellationToken);
        CurrentFeatures?.Dispose();
        CurrentFeatures = null;

        while (_sourceIndex < _edges.Count)
        {
            var edge = _edges[_sourceIndex];

            if (!_addressBound)
            {
                _address = MySqlGraphAddressQuery.Bind(_session, edge);
                _addressBound = true;
            }

            var row = Expression.Parameter(edge.Metadata.ClrType, "edge");
            var kind = Kind(edge, row);
            var forward = _source.Identity.Matches(edge.SourceKey!, row, _current);
            var reverse = _source.Identity.Matches(edge.TargetKey!, row, _current);
            var incident = MySqlGraphIncidence.Match(kind, forward, reverse, _direction);
            var adjacency = await _source
                .AdjacencyAsync(cancellationToken)
                .ConfigureAwait(false);

            var (candidatesQuery, locator) = CreateCandidatesQuery(edge, row, incident, adjacency);

            var capacity = Capacity();

            if (capacity == 0)
            {
                var hasCandidate = await candidatesQuery
                    .AnyAsync(cancellationToken)
                    .ConfigureAwait(false);

                _session.Validate(cancellationToken);
                RequireNoCandidate(hasCandidate);

                AdvanceSource();

                continue;
            }

            DiscardOversizedPrefetch(capacity);

            var candidates = _prefetched
                ?? await MySqlGraphRows<MySqlGraphCandidate>
                    .ReadAsync(
                        candidatesQuery,
                        _session.Execution,
                        capacity,
                        cancellationToken)
                    .ConfigureAwait(false);

            _prefetched = null;

            if (_preparing && candidates is { Count: > 0 })
            {
                _prefetched = candidates;
                _session.Validate(cancellationToken);

                return null;
            }

            using var candidatesOwner = candidates;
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

            using var read = await MySqlGraphRows<MySqlGraphEdgeRow<TNodeKey>>
                .ReadAsync(
                    CreateAdmissionQuery(edge, row, kind, locator, candidates.Rows),
                    _session.Execution,
                    candidates.Count,
                    cancellationToken)
                .ConfigureAwait(false);

            _session.Validate(cancellationToken);
            var admitted = Admitted(read, candidates.Count);

            var batch = new GraphEdgeBatch<TNodeKey, TEdgeKey>(_session.Execution, admitted.Count);

            try
            {
                AppendAdmittedRows(batch, admitted);

                // WHY: Take exhausted this source in the same read view. Only a full candidate page
                // needs a continuation, regardless of how many of those candidates were admitted.
                if (candidates.Count < candidates.Capacity)
                {
                    AdvanceSource();
                }
                else
                {
                    AdvancePosition(candidates);
                }

                if (_roles is not null)
                {
                    CurrentFeatures = await _source
                        .Features(_session.Execution, cancellationToken)
                        .ProjectEdgesAsync(edge, candidates.Rows, _roles(edge), cancellationToken)
                        .ConfigureAwait(false);
                }

                return batch;
            }
            catch
            {
                batch.Dispose();

                throw;
            }
        }

        return null;
    }

    public ValueTask DisposeAsync()
    {
        Dispose();

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public int PreparedCapacity => _prefetched?.BackingCapacity ?? 0;

    /// <summary>Retains only the next raw original-address page; normal demand charges its transitions.</summary>
    public async ValueTask PrepareAsync(
        CancellationToken cancellationToken
    )
    {
        _preparing = true;

        try
        {
            using var unused = await ReadAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _preparing = false;
        }
    }

    private void RequireNoCandidate(
        bool hasCandidate
    )
    {
        if (!hasCandidate)
        {
            return;
        }

        if (_session.Execution.RemainingTransitions is 0)
        {
            _session.Execution.AcquireTransition();
        }

        throw _session.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
    }

    private void DiscardOversizedPrefetch(
        int capacity
    )
    {
        if (_prefetched is { } cached
            && cached.Count > capacity)
        {
            // WHY: Earlier real work can reduce the next admissible page below a speculative page.
            // Discard that raw read and replay bounded demand; never charge unused prefetched rows.
            cached.Dispose();
            _prefetched = null;
        }
    }

    private static MySqlGraphRows<MySqlGraphEdgeRow<TNodeKey>> Admitted(
        MySqlGraphRows<MySqlGraphEdgeRow<TNodeKey>>? admitted,
        int count
    ) => admitted is not null && admitted.Count == count
        ? admitted
        : throw new GraphQueryException(
            GraphQueryFailureReason.SessionChanged,
            "The bounded original relation changed within one graph read view.");

    private void AdvancePosition(
        MySqlGraphRows<MySqlGraphCandidate> candidates
    )
    {
        if (_address is null)
        {
            _offset = checked(_offset + candidates.Count);
        }
        else
        {
            _address.MoveAfter(0, candidates[^1].Locator);
        }
    }
}
