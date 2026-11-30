namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Reads stable bounded original pages, charges candidates, then evaluates native admission in batches.
/// </summary>
internal sealed class GraphRelationalEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>
    : IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey>, IGraphPrefetchEdgeCursor<TNodeKey, TEdgeKey>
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

    IGraphFeaturePage<TNodeKey>? IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey>.CurrentFeatures => CurrentFeatures;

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
            var forward = _source.Identity.Matches(edge.SourceKey!, row, _current);
            var reverse = _source.Identity.Matches(edge.TargetKey!, row, _current);
            var undirected = Expression.Equal(kind, Expression.Constant(EdgeKind.Undirected));
            var incident = _direction is GraphTraversalDirection.Forward
                ? Expression.OrElse(forward, Expression.AndAlso(undirected, reverse))
                : Expression.OrElse(reverse, Expression.AndAlso(undirected, forward));

            var root = GraphRelationalSourceQuery.Where(_source.Identity.Root(edge), Expression.Lambda(incident, row));
            var adjacency = await _source
                .AdjacencyAsync(cancellationToken)
                .ConfigureAwait(false);

            if (adjacency is not null)
            {
                root = adjacency.Candidates(root, edge, _current, _direction);
            }

            var locator = GraphRelationalSourceQuery.Locator(edge);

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

            var candidatesQuery = GraphRelationalSourceQuery.Select<GraphRelationalCandidate>(
                root,
                Expression.Lambda(candidateProjection, row));

            var capacity = Capacity();

            if (capacity == 0)
            {
                var hasCandidate = await candidatesQuery
                    .AnyAsync(cancellationToken)
                    .ConfigureAwait(false);

                _session.Validate(_session.Execution, cancellationToken);

                if (hasCandidate)
                {
                    if (_session.Execution.RemainingTransitions is 0)
                    {
                        _session.Execution.AcquireTransition();
                    }

                    throw _session.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
                }

                AdvanceSource();

                continue;
            }

            if (_prefetched is { } cached
                && cached.Count > capacity)
            {
                // WHY: Earlier real work can reduce the next admissible page below a speculative page.
                // Discard that raw read and replay bounded demand; never charge unused prefetched rows.
                cached.Dispose();
                _prefetched = null;
            }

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

            using var admitted = await GraphRelationalRows<GraphRelationalEdgeRow<TNodeKey>>
                .ReadAsync(
                    AdmissionQuery(edge, row, kind, locator, candidates.Rows),
                    _session.Execution,
                    candidates.Count,
                    cancellationToken)
                .ConfigureAwait(false);

            _session.Validate(_session.Execution, cancellationToken);

            if (admitted is null
                || admitted.Count != candidates.Count)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.SessionChanged,
                    "The bounded original relation changed within one graph read view.");
            }

            var batch = new GraphEdgeBatch<TNodeKey, TEdgeKey>(_session.Execution, admitted.Count);

            try
            {
                AppendAdmitted(batch, admitted);

                _session.Execution.Retain(1);
                var previous = _last;
                _last = candidates[^1].Locator;

                if (previous is not null)
                {
                    Array.Clear(previous);
                    _session.Execution.Release(1);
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

    /// <summary>Projects admission only for already charged physical original rows.</summary>
    private IQueryable<GraphRelationalEdgeRow<TNodeKey>> AdmissionQuery(
        GraphSourceDescriptor edge,
        ParameterExpression row,
        Expression kind,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<GraphRelationalCandidate> candidates
    )
    {
        // WHY: Admission is a second bounded query over already charged originals. Moving
        // its predicates into the candidate WHERE would hide rejected transition work.
        var admittedRoot = GraphRelationalSourceQuery.Addresses(
            _source.Identity.Root(edge),
            locator,
            candidates);

        admittedRoot = GraphRelationalSourceQuery.Ordered(admittedRoot, locator);
        var sourceEndpoint = _source.Identity.Endpoint(edge.SourceKey!, row);
        var targetEndpoint = _source.Identity.Endpoint(edge.TargetKey!, row);
        var key = EdgeKey(edge, row, kind, sourceEndpoint, targetEndpoint);
        var admission = _source.Identity.EdgeAdmission(
            edge,
            row,
            sourceEndpoint.Key,
            targetEndpoint.Key,
            key,
            kind);

        Expression projection = _request.Binding.Descriptor.IsMultigraph
            ? Expression.New(
                typeof(GraphRelationalEdgeRow<TNodeKey, TEdgeKey>)
                    .GetConstructors()
                    .Single(),
                sourceEndpoint.Key,
                targetEndpoint.Key,
                key,
                kind,
                sourceEndpoint.Exists,
                targetEndpoint.Exists,
                sourceEndpoint.Admitted,
                targetEndpoint.Admitted,
                admission,
                sourceEndpoint.Claims,
                targetEndpoint.Claims)
            : Expression.New(
                typeof(GraphRelationalEdgeRow<TNodeKey>)
                    .GetConstructors()
                    .Single(),
                sourceEndpoint.Key,
                targetEndpoint.Key,
                kind,
                sourceEndpoint.Exists,
                targetEndpoint.Exists,
                sourceEndpoint.Admitted,
                targetEndpoint.Admitted,
                admission,
                sourceEndpoint.Claims,
                targetEndpoint.Claims);

        if (projection.Type != typeof(GraphRelationalEdgeRow<TNodeKey>))
        {
            projection = Expression.Convert(projection, typeof(GraphRelationalEdgeRow<TNodeKey>));
        }

        return GraphRelationalSourceQuery.Select<GraphRelationalEdgeRow<TNodeKey>>(
            admittedRoot,
            Expression.Lambda(projection, row));
    }

    /// <summary>Validates native endpoint claims and writes the requested traversal orientation.</summary>
    private void AppendAdmitted(
        GraphEdgeBatch<TNodeKey, TEdgeKey> batch,
        GraphRelationalRows<GraphRelationalEdgeRow<TNodeKey>> admitted
    )
    {
        var simpleKey = _request.Binding.Descriptor.IsMultigraph
            ? null
            : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor;

        for (var index = 0; index < admitted.Count; index++)
        {
            var value = admitted[index];

            if (!value.SourceExists
                || !value.TargetExists)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.EndpointIntegrityViolation,
                    "A stored edge has no required scoped participating endpoint.");
            }

            if (value.SourceClaims != 1
                || value.TargetClaims != 1)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.SourceIdentityConflict,
                    "A stored endpoint resolves to multiple original graph node claims.");
            }

            var reversed = value.Kind is EdgeKind.Directed
                ? _direction is GraphTraversalDirection.Reverse
                : !_source.NodeComparer.Equals(_current, value.Source);

            var edgeKey = simpleKey is null
                ? ((GraphRelationalEdgeRow<TNodeKey, TEdgeKey>)value).Key
                : simpleKey(value.Source, value.Target, value.Kind);

            batch.Append(
                reversed
                    ? value.Source
                    : value.Target,
                edgeKey,
                value.Kind,
                reversed,
                reversed
                    ? value.SourceAdmitted
                    : value.TargetAdmitted,
                value.EdgeAdmitted,
                true);
        }
    }

    /// <summary>Selects feature facts only when this previously raw-prefetched source is demanded.</summary>
    internal void SelectFeatures(
        Func<GraphSourceDescriptor, IReadOnlyList<GraphRoleDescriptor>> roles
    ) => _roles = roles;

    private int Capacity()
    {
        var capacity = MaximumBatchSize;

        if (_session.Execution.RemainingTransitions is { } transitions)
        {
            capacity = (int)Math.Min(capacity, transitions);
        }

        if (_session.Execution.RemainingRetainedRecords is { } records)
        {
            capacity = (int)Math.Min(capacity, Math.Max(0, (records - 3) / 3));
        }

        return capacity;
    }

    private void AdvanceSource()
    {
        _sourceIndex++;

        if (_last is { } last)
        {
            _last = null;
            Array.Clear(last);
            _session.Execution.Release(1);
        }
    }

    private Expression Kind(
        GraphSourceDescriptor source,
        Expression row
    ) => GraphRelationalProjection.EdgeKind(source, row, _request.Binding.Descriptor.Kind);

    private Expression EdgeKey(
        GraphSourceDescriptor source,
        Expression row,
        Expression kind,
        GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>.EndpointProjection from,
        GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>.EndpointProjection to
    )
    {
        if (_request.Binding.Descriptor.IsMultigraph)
        {
            return GraphRelationalProjection.ReadKey(source.Key!, row);
        }

        // WHY: This expression is only a canonical predicate role. The actual simple
        // identity is constructed outside EF after endpoint integrity has been checked.
        return Expression.New(
            typeof(SimpleEdgeKey<TNodeKey>)
                .GetConstructors()
                .Single(),
            from.Key,
            to.Key,
            kind);
    }
}
