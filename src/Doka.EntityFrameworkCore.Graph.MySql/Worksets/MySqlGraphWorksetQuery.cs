namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Composes ordinary EF source roots with a closed typed frontier portion.</summary>
internal static class MySqlGraphWorksetQuery
{
    internal static IGraphEdgeCursor<TNodeKey, TEdgeKey> OpenEdges<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        MySqlGraphSession session,
        GraphWorkset<TNodeKey> workset,
        GraphWorksetPortion<TNodeKey> portion,
        GraphTraversalDirection direction
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => new Cursor<TGraphKey, TNodeKey, TEdgeKey>(
        request,
        source,
        session,
        Native(session, workset),
        portion,
        direction);

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private static IQueryable<Dictionary<string, object>> CurrentRoot<TNodeKey>(
        MySqlGraphSession session,
        GraphWorkset<TNodeKey> workset,
        GraphWorksetPortion<TNodeKey> portion
    )
        where TNodeKey : notnull
    {
        var native = Native(session, workset);
        var first = portion.FirstSequence;
        var last = portion.LastSequence;

        return native
            .Root(native.CurrentTable)
            .Where(row => EF.Property<long>(row, "Sequence") >= first
                && EF.Property<long>(row, "Sequence") <= last);
    }

    private static MySqlGraphWorkset<TNodeKey> Native<TNodeKey>(
        MySqlGraphSession session,
        GraphWorkset<TNodeKey> workset
    )
        where TNodeKey : notnull
    {
        if (workset is not MySqlGraphWorkset<TNodeKey> native
            || !ReferenceEquals(native.Session, session))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The frontier belongs to another native graph operation.");
        }

        return native;
    }

    /// <summary>Examines an entire stable Current portion through ordinary native EF source joins.</summary>
    private sealed class Cursor<TGraphKey, TNodeKey, TEdgeKey> : IGraphEdgeCursor<TNodeKey, TEdgeKey>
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

                    if (exists)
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
                using var admitted = await MySqlGraphRows<MySqlGraphWorksetEdgeRow<TNodeKey>>
                    .ReadAsync(
                        MySqlGraphSourceQuery.Select<MySqlGraphWorksetEdgeRow<TNodeKey>>(
                            admissionRoot,
                            Expression.Lambda(projection, row)),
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

            return null;
        }

        public ValueTask DisposeAsync()
        {
            _address?.Dispose();
            _disposed = true;

            return ValueTask.CompletedTask;
        }

        /// <summary>Projects only stable Current anchors and original physical locators for bounded demand.</summary>
        private IQueryable<MySqlGraphWorksetCandidate> CreateCandidateQuery(
            IQueryable joined,
            ParameterExpression row,
            Expression original,
            IReadOnlyList<IProperty> locator,
            Expression sequence
        )
        {
            var candidate = Expression.New(
                typeof(MySqlGraphWorksetCandidate)
                    .GetConstructors()
                    .Single(),
                sequence,
                MySqlGraphProjection.Locator(original, locator));

            var candidatesQuery = MySqlGraphSourceQuery.Select<MySqlGraphWorksetCandidate>(
                joined,
                Expression.Lambda(candidate, row));

            if (_address is null)
            {
                candidatesQuery = candidatesQuery.Skip(_offset);
            }

            return candidatesQuery;
        }

        /// <summary>Selects the charged original addresses without moving admission ahead of candidate work.</summary>
        private static Expression SelectCandidateAddresses(
            Expression sequence,
            Expression original,
            IReadOnlyList<IProperty> locator,
            MySqlGraphRows<MySqlGraphWorksetCandidate> candidates
        )
        {
            Expression selected = Expression.Constant(false);

            for (var index = 0; index < candidates.Count; index++)
            {
                var address = candidates[index];
                Expression match = Expression.Equal(
                    sequence,
                    MySqlGraphProjection.Parameter(address.Sequence, typeof(long)));

                for (var component = 0; component < locator.Count; component++)
                {
                    match = Expression.AndAlso(
                        match,
                        MySqlGraphProjection.Equal(
                            MySqlGraphProjection.Property(original, locator[component]),
                            MySqlGraphProjection.Parameter(
                                address.Locator[component],
                                locator[component].ClrType)));
                }

                selected = Expression.OrElse(selected, match);
            }

            return selected;
        }

        /// <summary>Validates physical endpoint claims and Current anchors before exposing traversal arcs.</summary>
        private void AppendAdmittedRows(
            GraphEdgeBatch<TNodeKey, TEdgeKey> batch,
            MySqlGraphRows<MySqlGraphWorksetEdgeRow<TNodeKey>> admitted
        )
        {
            for (var index = 0; index < admitted.Count; index++)
            {
                var value = admitted[index];
                var arc = value.Edge;

                if (!arc.SourceExists
                    || !arc.TargetExists)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.EndpointIntegrityViolation,
                        "A candidate edge has no scoped participating endpoint.");
                }

                if (arc.SourceClaims != 1
                    || arc.TargetClaims != 1)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.SourceIdentityConflict,
                        "A candidate endpoint resolves to conflicting original node claims.");
                }

                var anchor = _workset.Compose(value.Anchor);
                var key = arc is MySqlGraphEdgeRow<TNodeKey, TEdgeKey> multi
                    ? multi.Key
                    : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(
                        arc.Source,
                        arc.Target,
                        arc.Kind);

                var reversed = arc.Kind is EdgeKind.Directed
                    ? _direction is GraphTraversalDirection.Reverse
                    : !_source.NodeComparer.Equals(anchor, arc.Source);

                batch.Append(
                    reversed
                        ? arc.Source
                        : arc.Target,
                    key,
                    arc.Kind,
                    reversed,
                    reversed
                        ? arc.SourceAdmitted
                        : arc.TargetAdmitted,
                    arc.EdgeAdmitted,
                    true);

                // WHY: GraphArc has no anchor field; validate the real Current identity before returning it.
                GraphArcRules.Admit(
                    _source.Rules,
                    _source.NodeComparer,
                    anchor,
                    _direction,
                    in batch[^1],
                    _session.Execution);
            }
        }

        // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
        // that type.
        // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
        private IQueryable Join(
            GraphSourceDescriptor edge,
            MySqlGraphAdjacencyRead? adjacency
        )
        {
            var currentRoot = CurrentRoot(_session, _workset, _portion);
            var current = Expression.Parameter(typeof(Dictionary<string, object>), "current");
            var original = Expression.Parameter(edge.Metadata.ClrType, "original");
            var sourceRoot = _source.Identity.Root(edge);
            var joinedType = typeof(MySqlGraphWorksetJoin<>).MakeGenericType(edge.Metadata.ClrType);
            var result = Expression.New(
                joinedType
                    .GetConstructors()
                    .Single(),
                [current, original],
                joinedType.GetProperty("Current")!,
                joinedType.GetProperty("Original")!);

            var collection = Expression.Lambda(
                typeof(Func<,>).MakeGenericType(
                    current.Type,
                    typeof(IEnumerable<>).MakeGenericType(original.Type)),
                sourceRoot.Expression,
                current);

            var expression = Expression.Call(
                typeof(Queryable),
                nameof(Queryable.SelectMany),
                [current.Type, original.Type, joinedType],
                currentRoot.Expression,
                Expression.Quote(collection),
                Expression.Quote(Expression.Lambda(result, current, original)));

            var joined = currentRoot.Provider.CreateQuery(expression);
            var row = Expression.Parameter(joinedType, "joined");
            var anchor = Expression.Property(row, "Current");
            var host = Expression.Property(row, "Original");
            var kind = Kind(edge, host);
            var forward = Matches(edge.SourceKey!, host, anchor);
            var reverse = Matches(edge.TargetKey!, host, anchor);
            var incident = MySqlGraphIncidence.Match(kind, forward, reverse, _direction);

            if (adjacency is not null)
            {
                var components = new Expression[_workset.Key.Components.Count];

                for (var index = 0; index < components.Length; index++)
                {
                    components[index] = MySqlGraphProjection.Property(
                        anchor,
                        _rowMetadata.FindProperty("K" + index.ToString(CultureInfo.InvariantCulture))!);
                }

                incident = Expression.AndAlso(
                    incident,
                    adjacency.IncidentOriginal(edge, host, components, _direction));
            }

            joined = MySqlGraphSourceQuery.Where(joined, Expression.Lambda(incident, row));

            if (_address is not null)
            {
                joined = _address.Frontier(joined, _workset, _portion, _rowMetadata);
            }

            joined = Order(
                joined,
                row,
                MySqlGraphProjection.Property(anchor, _rowMetadata.FindProperty("Sequence")!),
                false);

            var locator = MySqlGraphSourceQuery.Locator(edge);

            // WHY: Append physical locator ordering columns in declared key order to stabilize the observed-row
            // join output.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < locator.Count; index++)
            {
                joined = Order(joined, row, MySqlGraphProjection.Property(host, locator[index]), true);
            }

            return joined;
        }

        private Expression Matches(
            GraphKeyDescriptor endpoint,
            Expression edge,
            Expression current
        )
        {
            if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
            {
                return EqualKeys(endpoint, edge, current);
            }

            Expression present = Expression.Constant(false);

            // WHY: Matches folds _source.Identity.Nodes operands into the native expression tree in their current
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _source.Identity.Nodes.Count; index++)
            {
                var source = _source.Identity.Nodes[index];

                if (endpoint.PrincipalSourcePath is { } selected
                    && selected != source.Path)
                {
                    continue;
                }

                var principal = Expression.Parameter(source.Metadata.ClrType, "principal");
                var match = EqualKeys(source.Key!, principal, current);

                for (var component = 0; component < endpoint.DependentForeignKey.Count; component++)
                {
                    match = Expression.AndAlso(
                        match,
                        MySqlGraphProjection.Equal(
                            MySqlGraphProjection.Property(edge, endpoint.DependentForeignKey[component]),
                            MySqlGraphProjection.Property(principal, endpoint.PrincipalKey[component])));
                }

                present = Expression.OrElse(
                    present,
                    MySqlGraphSourceQuery.Any(
                        _source.Identity.Root(source),
                        Expression.Lambda(match, principal)));
            }

            return present;
        }

        private Expression EqualKeys(
            GraphKeyDescriptor key,
            Expression source,
            Expression current
        )
        {
            Expression match = Expression.Constant(true);

            for (var index = 0; index < key.Components.Count; index++)
            {
                match = Expression.AndAlso(
                    match,
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Component(key.Components[index], source),
                        MySqlGraphProjection.Property(
                            current,
                            _rowMetadata.FindProperty("K" + index.ToString(CultureInfo.InvariantCulture))!)));
            }

            return match;
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private NewExpression Projection(
            GraphSourceDescriptor source,
            Expression edge,
            Expression current
        )
        {
            var from = _source.Identity.Endpoint(source.SourceKey!, edge);
            var to = _source.Identity.Endpoint(source.TargetKey!, edge);
            var kind = Kind(source, edge);
            var key = _request.Binding.Descriptor.IsMultigraph
                ? MySqlGraphProjection.ReadKey(source.Key!, edge)
                : Expression.New(
                    typeof(SimpleEdgeKey<TNodeKey>)
                        .GetConstructors()
                        .Single(),
                    from.Key,
                    to.Key,
                    kind);

            var admission = _source.Identity.EdgeAdmission(source, edge, from.Key, to.Key, key, kind);
            var native = MySqlGraphEdgeRowProjection<TGraphKey, TNodeKey, TEdgeKey>.Build(
                _request.Binding.Descriptor.IsMultigraph,
                from,
                to,
                key,
                kind,
                admission,
                _source.Identity.EndpointAdmissionMask(source, edge));

            var anchor = Expression.NewArrayInit(
                typeof(object),
                _workset.Key.Components.Select((_, index) =>
                    Expression.Convert(
                        MySqlGraphProjection.Property(
                            current,
                            _rowMetadata.FindProperty("K" + index.ToString(CultureInfo.InvariantCulture))!),
                        typeof(object))));

            return Expression.New(
                typeof(MySqlGraphWorksetEdgeRow<TNodeKey>)
                    .GetConstructors()
                    .Single(),
                anchor,
                native);
        }

        private Expression Kind(
            GraphSourceDescriptor source,
            Expression row
        ) => MySqlGraphProjection.EdgeKind(source, row, _request.Binding.Descriptor.Kind);

        private static IQueryable Order(
            IQueryable source,
            ParameterExpression row,
            Expression value,
            bool then
        ) => source.Provider.CreateQuery(
            Expression.Call(
                typeof(Queryable),
                then
                    ? nameof(Queryable.ThenBy)
                    : nameof(Queryable.OrderBy),
                [row.Type, value.Type],
                source.Expression,
                Expression.Quote(Expression.Lambda(value, row))));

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
    }
}
