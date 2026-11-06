namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Binds shared set production to actual MySql identity, protection and transport owners.</summary>
internal sealed class MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
    : GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private const int BatchSize = 128;
    private readonly List<MySqlGraphWriterSourceQuery.BoundRoot> _currentRoots = [];
    private readonly IdentityAdapter _identity;
    private readonly MySqlGraphSession _session;
    private readonly MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;

    private MySqlGraphSetRelation(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        MySqlGraphSession session
    )
        : base(request, new MySqlGraphSetTable(session, request.Binding.Graph.Key))
    {
        _source = source;
        _session = session;
        _identity = new IdentityAdapter(source.Identity);
    }

    private MySqlGraphSetRelation(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) : base(request, null)
    {
        _source = new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);
        _session = null!;
        _identity = new IdentityAdapter(_source.Identity);
    }

    private MySqlGraphSetTable Tables => (MySqlGraphSetTable)Storage;

    internal IReadOnlySet<Expression>? TemporalRoots => _source.TemporalRoots;
    protected override GraphExecutionScope Execution => _session.Execution;
    protected override GraphRelationalSetIdentity<TGraphKey, TNodeKey, TEdgeKey> Identity => _identity;
    protected override IReadOnlyList<GraphSourceDescriptor> EdgeSources => _source.EdgeSources;

    /// <summary>Builds the same projection/order description without opening a native read owner.</summary>
    internal static GraphQueryRelation<TResult> Describe<TResult>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) =>
        new MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>(request).Result<TResult>();

    protected override ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) =>
        _source.InspectNodeAsync(key, execution, cancellationToken);

    protected override Expression NativeValue(
        Expression value,
        RelationalTypeMapping mapping
    ) =>
        MySqlGraphBinaryProjection.Wrap(value, mapping);

    protected override Expression DifferentClaim(
        GraphSourceDescriptor source,
        Expression row
    ) =>
        MySqlGraphOriginalIdentity.DifferentClaim(Request.Binding.Descriptor, source, row, _source.Identity.Root);

    protected override Expression EqualEndpoint(
        GraphKeyDescriptor first,
        Expression firstRow,
        GraphKeyDescriptor second,
        Expression secondRow
    ) => MySqlGraphOriginalIdentity.EqualEndpoint(
        Request.Binding.Descriptor,
        first,
        firstRow,
        second,
        secondRow,
        _source.Identity.Root);

    protected override (Expression Directed, Expression Undirected) Kinds(
        GraphSourceDescriptor source,
        Expression row
    ) => MySqlGraphOriginalIdentity.Kinds(Request.Binding.Descriptor, source, row);

    protected override async ValueTask<GraphRelationalSetAdjacency?> AdjacencyAsync(
        CancellationToken cancellationToken
    )
    {
        var adjacency = await _source
            .AdjacencyAsync(cancellationToken)
            .ConfigureAwait(false);

        return adjacency is null
            ? null
            : new AdjacencyAdapter(adjacency);
    }

    internal static async ValueTask<MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>> CaptureAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphMutationScope frame,
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        var session = await MySqlGraphSession
            .BorrowAsync(frame, request.Binding.HostBinding, cancellationToken)
            .ConfigureAwait(false);

        return await OpenAsync(request, session, cancellationToken, protection)
            .ConfigureAwait(false);
    }

    /// <summary>Reconstructs old selected pairs from captured native facts under the same mutation owner.</summary>
    internal static async ValueTask<MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>> FromSnapshotAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphMutationScope frame,
        MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey> nodes,
        MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey> steps,
        CancellationToken cancellationToken
    )
    {
        var session = await MySqlGraphSession
            .BorrowAsync(frame, request.Binding.HostBinding, cancellationToken)
            .ConfigureAwait(false);

        var source = new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);
        source.Borrow(session);
        var relation = new MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>(request, source, session);

        try
        {
            var longOffsets = session.Context.GetService<IQueryCompilationContextFactory>()
                is MySqlGraphPagingCompilationContextFactory { IsQualified: true };

            await relation
                .InitializeSnapshotAsync(nodes, steps, session.Validate, longOffsets, cancellationToken)
                .ConfigureAwait(false);

            return relation;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(relation, primary)
                    .ConfigureAwait(false));

            throw;
        }
    }

    /// <summary>Publishes an empty final relation only after actual same-frame instance retirement proof.</summary>
    internal static async ValueTask<MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>> CaptureEmptyAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphMutationScope frame,
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationScope.EndedInstance evidence,
        CancellationToken cancellationToken
    )
    {
        await evidence
            .RequireCurrentAsync(
                frame,
                request.Binding.HostBinding,
                request.Binding.Graph.Key,
                cancellationToken)
            .ConfigureAwait(false);

        protection.ValidateSourceOperand(frame);
        var session = await MySqlGraphSession
            .BorrowAsync(frame, request.Binding.HostBinding, cancellationToken)
            .ConfigureAwait(false);

        var source = new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);
        source.Borrow(session);
        var relation = new MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>(request, source, session);

        try
        {
            await relation
                .InitializeEmptyAsync(cancellationToken)
                .ConfigureAwait(false);

            return relation;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup
                .CaptureAsync(relation, primary)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    internal static async ValueTask<MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>> OpenAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphSession session,
        CancellationToken cancellationToken,
        MySqlGraphWriteProtection? protection = null
    )
    {
        var source = new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);
        source.Borrow(session);
        var relation = new MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>(request, source, session);

        try
        {
            if (protection is not null)
            {
                var roots = new Dictionary<GraphSourceDescriptor, IQueryable>();

                foreach (var mapped in request.Binding.Descriptor.Sources.Where(mapped => mapped.Kind is
                        GraphSourceKind.Instance
                        or GraphSourceKind.Node
                        or GraphSourceKind.HostNode
                        or GraphSourceKind.Edge
                    || (request.AsOfUtc is not null
                        && mapped.Kind is GraphSourceKind.Window or GraphSourceKind.Recurrence)))
                {
                    var current = MySqlGraphWriterSourceQuery.BindScope(protection, mapped, MySqlGraphWriterLock.Share);
                    relation._currentRoots.Add(current);
                    using var prepared = await current
                        .ReadAsync(session.Execution, 1, cancellationToken)
                        .ConfigureAwait(false);

                    roots.Add(mapped, current.CurrentQuery());
                }

                source.Identity.UseCurrentRoots(mapped => roots[mapped]);
            }

            await source
                .InitializeAsync(session.Execution, cancellationToken)
                .ConfigureAwait(false);

            await relation
                .InitializeAsync(cancellationToken)
                .ConfigureAwait(false);

            return relation;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup
                .CaptureAsync(relation, primary)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    protected override async ValueTask ScanAsync(
        GraphSourceDescriptor source,
        IQueryable original,
        LambdaExpression projection,
        bool transitions,
        Func<IReadOnlyList<object?[]>, CancellationToken, ValueTask> consume,
        CancellationToken cancellationToken
    )
    {
        using var position = GraphRelationalSetScanPosition.TryCreate(
            source,
            projection,
            RowMetadata,
            _session.Execution);

        using var address = position is null
            ? MySqlGraphAddressQuery.Bind(
                _session,
                source,
                _currentRoots.FirstOrDefault(root => root.IsSource(source)))
            : null;

        var row = projection.Parameters[0];
        var joined = row.Type != source.Metadata.ClrType;
        var locator = MySqlGraphSourceQuery.Locator(source);
        var payload = ((NewArrayExpression)projection.Body).Expressions;
        var payloadCount = payload.Count;

        if (position is not null)
        {
            projection = position.Projection;
        }
        else if (address is not null)
        {
            var sourceRow = joined
                ? Expression.Property(row, "Original")
                : (Expression)row;

            var sequence = joined
                ? MySqlGraphProjection.Property(
                    Expression.Property(row, "Current"),
                    RowMetadata.FindProperty("Sequence")!)
                : Expression.Constant(0L);

            var nativePosition = new[] { sequence }
                .Concat(
                    locator.Select(property =>
                        MySqlGraphBinaryProjection.Wrap(
                            MySqlGraphProjection.Property(sourceRow, property),
                            property.GetRelationalTypeMapping())))
                .Select(value => Expression.Convert(value, typeof(object)));

            projection = Expression.Lambda(
                Expression.NewArrayInit(typeof(object), payload.Concat(nativePosition)),
                row);
        }

        long offset = 0;

        while (true)
        {
            _session.Validate(cancellationToken);
            var capacity = BatchSize;

            if (transitions && _session.Execution.RemainingTransitions is { } remaining)
            {
                capacity = (int)Math.Min(capacity, remaining);
            }

            var budget = GraphBudgetKind.ExaminedTransitions;

            if (_session.Execution.RemainingRetainedRecords is { } retained)
            {
                var available = (int)Math.Min(BatchSize, Math.Max(0, (retained - 3) / 2));

                if (available < capacity)
                {
                    capacity = available;
                    budget = GraphBudgetKind.RetainedSearchStates;
                }
            }

            var root = position is not null
                ? position.After(original)
                : address is null
                    ? original
                    : joined
                        ? address.Frontier(
                            original,
                            Tables.RelationSql(CurrentAddress),
                            Tables.ReadParameters(CurrentAddress, cancellationToken),
                            RowMetadata)
                        : address.Direct(original);

            var page = MySqlGraphSourceQuery.Select<object?[]>(root, projection);

            if (position is null
                && address is null)
            {
                var supportsLongOffset = _session.Context.GetService<IQueryCompilationContextFactory>()
                    is MySqlGraphPagingCompilationContextFactory { IsQualified: true };

                page = (IQueryable<object?[]>)GraphPagingQuery.ApplyOffset(page, offset, supportsLongOffset);
            }

            if (capacity == 0)
            {
                if (await page
                    .AnyAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw _session.Execution.CreateBudgetExceededException(budget);
                }

                if (position?.TryNextFrontier() is true)
                {
                    continue;
                }

                return;
            }

            using var rows = await MySqlGraphRows<object?[]>
                .ReadAsync(
                    page,
                    _session.Execution,
                    capacity,
                    cancellationToken)
                .ConfigureAwait(false);

            _session.Validate(cancellationToken);

            if (rows is null
                || rows.Count == 0)
            {
                if (position?.TryNextFrontier() is true)
                {
                    continue;
                }

                return;
            }

            if (transitions)
            {
                for (var index = 0; index < rows.Count; index++)
                {
                    _session.Execution.AcquireTransition();
                }
            }

            _session.Execution.Retain(1);

            try
            {
                await consume(rows.Rows, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                _session.Execution.Release(1);
            }

            if (position is not null)
            {
                position.MoveAfter(
                    rows[rows.Count - 1]
                        .AsSpan(payloadCount));
            }
            else if (address is null)
            {
                offset = checked(offset + rows.Count);
            }
            else
            {
                var last = rows[rows.Count - 1];
                address.MoveAfter((long)last[payloadCount]!, last.AsSpan(payloadCount + 1, locator.Count));
            }
        }
    }

    /// <summary>Reconstructs complete canonical result coordinates using the shared constructor expansion.</summary>
    internal static new Expression BuildResultKey(
        GraphKeyDescriptor key,
        string prefix,
        Expression row,
        IEntityType metadata
    ) => GraphSetResultKey.Build(
        key,
        prefix,
        row,
        metadata,
        static (value, property) => MySqlGraphBinaryProjection.Wrap(value, property.GetRelationalTypeMapping()));

    /// <summary>Retains bound provenance and the native binary projection of graph-instance coordinates.</summary>
    internal static new Expression BuildGraphReference(
        GraphReference<TGraphKey> graph,
        Expression row,
        IEntityType metadata,
        GraphKeyDescriptor? key
    ) => GraphSetResultKey.Graph(
        graph,
        row,
        metadata,
        key,
        static (value, property) => MySqlGraphBinaryProjection.Wrap(value, property.GetRelationalTypeMapping()));

    protected override async ValueTask DisposeSourceAsync()
    {
        var failure = await GraphReadCleanup
            .CaptureAsync(_source, null)
            .ConfigureAwait(false);

        for (var index = _currentRoots.Count - 1; index >= 0; index--)
        {
            failure = GraphReadCleanup.Capture(_currentRoots[index], failure);
        }

        _currentRoots.Clear();
        GraphReadCleanup.Throw(failure);
    }

    private sealed class IdentityAdapter
        : GraphRelationalSetIdentity<TGraphKey, TNodeKey, TEdgeKey>
    {
        private readonly MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey> _identity;

        public IdentityAdapter(
            MySqlGraphIdentityResolution<TGraphKey, TNodeKey, TEdgeKey> identity
        )
        {
            _identity = identity;
        }

        internal override IReadOnlyList<GraphSourceDescriptor> Nodes => _identity.Nodes;

        internal override IQueryable Root(
            GraphSourceDescriptor source
        ) => _identity.Root(source);

        internal override Expression GraphReference(
            GraphSourceDescriptor source,
            Expression row
        ) =>
            _identity.GraphReference(source, row);

        internal override Expression NodeAdmission(
            GraphSourceDescriptor source,
            Expression row
        ) =>
            _identity.NodeAdmission(source, row);

        internal override Expression? EndpointAdmissionMask(
            GraphSourceDescriptor source,
            Expression row
        ) =>
            _identity.EndpointAdmissionMask(source, row);

        internal override GraphRelationalSetEndpoint Endpoint(
            GraphKeyDescriptor endpoint,
            Expression row
        )
        {
            var projected = _identity.Endpoint(endpoint, row);

            return new GraphRelationalSetEndpoint(
                projected.Key,
                projected.Exists,
                projected.Admitted,
                projected.Claims);
        }

        internal override Expression EdgeAdmission(
            GraphSourceDescriptor source,
            Expression row,
            Expression from,
            Expression to,
            Expression key,
            Expression kind
        ) =>
            _identity.EdgeAdmission(source, row, from, to, key, kind);
    }

    private sealed class AdjacencyAdapter : GraphRelationalSetAdjacency
    {
        private readonly MySqlGraphAdjacencyRead _adjacency;

        public AdjacencyAdapter(
            MySqlGraphAdjacencyRead adjacency
        )
        {
            _adjacency = adjacency;
        }

        internal override Expression IncidentOriginal(
            GraphSourceDescriptor source,
            Expression edge,
            IReadOnlyList<Expression> anchor,
            GraphTraversalDirection direction
        ) =>
            _adjacency.IncidentOriginal(source, edge, anchor, direction);
    }
}
