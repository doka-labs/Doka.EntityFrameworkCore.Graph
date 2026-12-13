namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Reads stable bounded original pages, charges candidates, then evaluates native admission in batches.
/// </summary>
internal sealed partial class GraphRelationalEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>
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
    private readonly GraphRelationalReadSession _session;
    private readonly GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;

    private bool _disposed;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private object?[]? _last;
    private GraphRelationalRows<GraphRelationalCandidate>? _prefetched;
    private bool _preparing;
    private Func<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>>? _roles;
    private int _sourceIndex;

    internal GraphRelationalEdgeCursor(
        GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphRelationalReadSession session,
        TNodeKey current,
        GraphTraversalDirection direction,
        Func<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>>? roles = null
    )
    {
        _request = source.Request;
        _source = source;
        _session = session;
        _current = current;
        _direction = direction;
        _edges = source.EdgeSources;
        _roles = roles;
    }

    /// <summary>Gets the feature page corresponding exactly to the most recently returned edge batch.</summary>
    private GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>.Page? CurrentFeatures { get; set; }

    public void Dispose()
    {
        var failure = GraphReadCleanup.Capture(_prefetched, null);
        _prefetched = null;
        failure = GraphReadCleanup.Capture(CurrentFeatures, failure);
        CurrentFeatures = null;
        _disposed = true;

        if (_last is { } last)
        {
            _last = null;
            Array.Clear(last);
            failure = GraphReadCleanup.Release(_session.Execution, 1, failure);
        }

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
        _session.Validate(_session.Execution, cancellationToken);
        CurrentFeatures?.Dispose();
        CurrentFeatures = null;

        while (_sourceIndex < _edges.Count)
        {
            var edge = _edges[_sourceIndex];

            var row = Expression.Parameter(edge.Metadata.ClrType, "edge");
            var kind = Kind(edge, row);
            var root = IncidentRoot(edge, row, kind);
            var adjacency = await _source
                .AdjacencyAsync(cancellationToken)
                .ConfigureAwait(false);

            if (adjacency is not null)
            {
                root = adjacency.Candidates(root, edge, _current, _direction);
            }

            var locator = GraphRelationalSourceQuery.Locator(edge);
            var candidatesQuery = CandidatesQuery(edge, row, root, locator);

            var capacity = Capacity();

            if (capacity == 0)
            {
                var hasCandidate = await candidatesQuery
                    .AnyAsync(cancellationToken)
                    .ConfigureAwait(false);

                _session.Validate(_session.Execution, cancellationToken);
                RequireNoCandidate(hasCandidate);

                AdvanceSource();

                continue;
            }

            DiscardOversizedPrefetch(capacity);

            var candidates = _prefetched
                ?? await GraphRelationalRows<GraphRelationalCandidate>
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
                _session.Validate(_session.Execution, cancellationToken);

                return null;
            }

            using var candidatesOwner = candidates;
            _session.Validate(_session.Execution, cancellationToken);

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

            using var read = await GraphRelationalRows<GraphRelationalEdgeRow<TNodeKey>>
                .ReadAsync(
                    AdmissionQuery(edge, row, kind, locator, candidates.Rows),
                    _session.Execution,
                    candidates.Count,
                    cancellationToken)
                .ConfigureAwait(false);

            _session.Validate(_session.Execution, cancellationToken);
            var admitted = Admitted(read, candidates.Count);

            var batch = new GraphEdgeBatch<TNodeKey, TEdgeKey>(_session.Execution, admitted.Count);

            try
            {
                AppendAdmitted(batch, admitted);

                // WHY: Take exhausted this source in the same read view. Only a full candidate page
                // needs a continuation, regardless of how many of those candidates were admitted.
                if (candidates.Count < candidates.Capacity)
                {
                    AdvanceSource();
                }
                else
                {
                    AdvancePosition(candidates[^1]);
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

    private IQueryable IncidentRoot(
        GraphSourceDescriptor edge,
        ParameterExpression row,
        Expression kind
    )
    {
        var forward = _source.Identity.Matches(edge.SourceKey!, row, _current);
        var reverse = _source.Identity.Matches(edge.TargetKey!, row, _current);
        var undirected = Expression.Equal(kind, Expression.Constant(EdgeKind.Undirected));
        var incident = _direction is GraphTraversalDirection.Forward
            ? Expression.OrElse(forward, Expression.AndAlso(undirected, reverse))
            : Expression.OrElse(reverse, Expression.AndAlso(undirected, forward));

        return GraphRelationalSourceQuery.Where(_source.Identity.Root(edge), Expression.Lambda(incident, row));
    }

    /// <summary>Orders the incident candidates after the last returned locator and projects their locators.</summary>
    private IQueryable<GraphRelationalCandidate> CandidatesQuery(
        GraphSourceDescriptor edge,
        ParameterExpression row,
        IQueryable root,
        IReadOnlyList<IProperty> locator
    )
    {
        if (_last is not null)
        {
            root = _source.Platform.SeekAfter(_session.Context, root, edge, locator, _last);
        }

        root = GraphRelationalSourceQuery.Ordered(root, locator);
        var candidateProjection = Expression.New(
            typeof(GraphRelationalCandidate)
                .GetConstructors()
                .Single(),
            GraphRelationalProjection.Locator(row, locator));

        return GraphRelationalSourceQuery.Select<GraphRelationalCandidate>(
            root,
            Expression.Lambda(candidateProjection, row));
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

    private void AdvancePosition(
        GraphRelationalCandidate last
    )
    {
        _session.Execution.Retain(1);
        var previous = _last;
        _last = last.Locator;

        if (previous is not null)
        {
            Array.Clear(previous);
            _session.Execution.Release(1);
        }
    }
}
