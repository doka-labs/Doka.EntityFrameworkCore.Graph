namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalEdgeCursor<TGraphKey, TNodeKey, TEdgeKey>
{
    private static GraphRelationalRows<GraphRelationalEdgeRow<TNodeKey>> Admitted(
        GraphRelationalRows<GraphRelationalEdgeRow<TNodeKey>>? admitted,
        int count
    ) => admitted is not null && admitted.Count == count
        ? admitted
        : throw new GraphQueryException(
            GraphQueryFailureReason.SessionChanged,
            "The bounded original relation changed within one graph read view.");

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
