namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>
{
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
