namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Reads stable bounded original pages, charges candidates, then evaluates native admission in batches.
/// </summary>
internal sealed class MySqlGraphEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>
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
    internal MySqlGraphFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>.Page? CurrentFeatures { get; private set; }

    IGraphFeaturePage<TNodeKey>? IGraphFeatureEdgeCursor<TNodeKey, TEdgeKey>.CurrentFeatures => CurrentFeatures;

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

            using var admitted = await MySqlGraphRows<MySqlGraphEdgeRow<TNodeKey>>
                .ReadAsync(
                    CreateAdmissionQuery(edge, row, kind, locator, candidates.Rows),
                    _session.Execution,
                    candidates.Count,
                    cancellationToken)
                .ConfigureAwait(false);

            _session.Validate(cancellationToken);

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
                AppendAdmittedRows(batch, admitted);

                if (_address is null)
                {
                    _offset = checked(_offset + candidates.Count);
                }
                else
                {
                    _address.MoveAfter(0, candidates[^1].Locator);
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
        failure = GraphReadCleanup.Capture(_address, failure);
        _disposed = true;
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

    /// <summary>Builds the bounded original relation before any admission predicates can hide search work.</summary>
    private (IQueryable<MySqlGraphCandidate> Query, IReadOnlyList<IProperty> Locator) CreateCandidatesQuery(
        GraphSourceDescriptor edge,
        ParameterExpression row,
        Expression incident,
        MySqlGraphAdjacencyRead? adjacency
    )
    {
        if (adjacency is not null)
        {
            var canonicalKey = _source.Identity.Nodes[0].Key!;
            var values = MySqlGraphProjection.Split(canonicalKey, _current);
            var anchor = new Expression[values.Length];

            for (var index = 0; index < values.Length; index++)
            {
                anchor[index] = MySqlGraphProjection.Parameter(
                    values[index],
                    canonicalKey.Components[index].ClrType);
            }

            incident = Expression.AndAlso(
                incident,
                adjacency.IncidentOriginal(edge, row, anchor, _direction));
        }

        var root = MySqlGraphSourceQuery.Where(_source.Identity.Root(edge), Expression.Lambda(incident, row));
        var locator = MySqlGraphSourceQuery.Locator(edge);

        if (_address is not null)
        {
            root = _address.Direct(root);
        }

        root = MySqlGraphSourceQuery.Ordered(root, locator);
        var candidateProjection = Expression.New(
            typeof(MySqlGraphCandidate)
                .GetConstructors()
                .Single(),
            MySqlGraphProjection.Locator(row, locator));

        var candidatesQuery = MySqlGraphSourceQuery.Select<MySqlGraphCandidate>(
            root,
            Expression.Lambda(candidateProjection, row));

        if (_address is null)
        {
            candidatesQuery = candidatesQuery.Skip(_offset);
        }

        return (candidatesQuery, locator);
    }

    /// <summary>Projects admission only over originals whose transition work was already charged.</summary>
    private IQueryable<MySqlGraphEdgeRow<TNodeKey>> CreateAdmissionQuery(
        GraphSourceDescriptor edge,
        ParameterExpression row,
        Expression kind,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<MySqlGraphCandidate> candidates
    )
    {
        // WHY: Admission is a second bounded query over already charged originals. Moving
        // its predicates into the candidate WHERE would hide rejected transition work.
        var admittedRoot = MySqlGraphSourceQuery.Addresses(_source.Identity.Root(edge), locator, candidates);
        admittedRoot = MySqlGraphSourceQuery.Ordered(admittedRoot, locator);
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

        var projection = MySqlGraphEdgeRowProjection<TGraphKey, TNodeKey, TEdgeKey>.Build(
            _request.Binding.Descriptor.IsMultigraph,
            sourceEndpoint,
            targetEndpoint,
            key,
            kind,
            admission,
            _source.Identity.EndpointAdmissionMask(edge, row));

        if (projection.Type != typeof(MySqlGraphEdgeRow<TNodeKey>))
        {
            projection = Expression.Convert(projection, typeof(MySqlGraphEdgeRow<TNodeKey>));
        }

        return MySqlGraphSourceQuery.Select<MySqlGraphEdgeRow<TNodeKey>>(
            admittedRoot,
            Expression.Lambda(projection, row));
    }

    /// <summary>Validates endpoint claims and appends the corresponding directed traversal results.</summary>
    private void AppendAdmittedRows(
        GraphEdgeBatch<TNodeKey, TEdgeKey> batch,
        MySqlGraphRows<MySqlGraphEdgeRow<TNodeKey>> admitted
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
                ? ((MySqlGraphEdgeRow<TNodeKey, TEdgeKey>)value).Key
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
            capacity = (int)Math.Min(
                capacity,
                Math.Max(
                    0,
                    (records
                        - (_address is null
                            ? 3
                            : 4))
                    / 3));
        }

        return capacity;
    }

    private void AdvanceSource()
    {
        _address?.Dispose();
        _address = null;
        _addressBound = false;
        _sourceIndex++;
        _offset = 0;
    }

    private Expression Kind(
        GraphSourceDescriptor source,
        Expression row
    ) => MySqlGraphProjection.EdgeKind(source, row, _request.Binding.Descriptor.Kind);

    private Expression EdgeKey(
        GraphSourceDescriptor source,
        Expression row,
        Expression kind,
        MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>.EndpointProjection from,
        MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey>.EndpointProjection to
    )
    {
        if (_request.Binding.Descriptor.IsMultigraph)
        {
            return MySqlGraphProjection.ReadKey(source.Key!, row);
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
