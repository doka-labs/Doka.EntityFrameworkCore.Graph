namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds the shared set producer to bounded native EF projections and actual workspace ownership.</summary>
internal sealed class GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
    : GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private const int BatchSize = 128;
    private readonly GraphRelationalWorkspaceDialect _dialect;
    private readonly IdentityAdapter _identity;
    private readonly GraphRelationalReadSession? _session;
    private readonly GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> _source;
    private Dictionary<IProperty, string>? _defaultOrderCollations;

    private GraphRelationalSetRelation(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey> source,
        GraphRelationalWorkspaceDialect dialect,
        GraphRelationalReadSession? session,
        GraphRelationalSetStorage? table
    ) : base(request, table)
    {
        _source = source;
        _session = session;
        _dialect = dialect;
        _identity = new IdentityAdapter(source.Identity);
    }

    internal IReadOnlySet<Expression>? TemporalRoots => _source.TemporalRoots;

    internal IReadOnlySet<Expression>? NativeDomainRoots => _source.Identity.NativeDomainRoots;

    protected override bool AscendingNullsFirst => _dialect.AscendingNullsFirst;

    protected override GraphExecutionScope Execution => _session?.Execution
        ?? throw new InvalidOperationException("A result description has no executing native session.");

    protected override GraphRelationalSetIdentity<TGraphKey, TNodeKey, TEdgeKey> Identity => _identity;
    protected override IReadOnlyList<GraphSourceDescriptor> EdgeSources => _source.EdgeSources;

    internal static GraphQueryRelation<TResult> Describe<TResult>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadPlatform platform,
        GraphRelationalWorkspaceDialect dialect
    ) => new GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>(
            request,
            new GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>(request, platform),
            dialect,
            null,
            null)
        .Result<TResult>();

    internal static async ValueTask<GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>> OpenAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadPlatform platform,
        GraphRelationalWorkspaceDialect dialect,
        GraphRelationalReadSession session,
        CancellationToken cancellationToken
    )
    {
        var source = new GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>(request, platform);
        GraphRelationalSetTable? table = null;
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? relation = null;

        try
        {
            source.Borrow(session);
            table = new GraphRelationalSetTable(
                request.Binding.HostBinding,
                request.Binding.GraphInstance,
                session,
                session.Execution,
                dialect);

            relation = new GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>(
                request,
                source,
                dialect,
                session,
                table);

            await source
                .InitializeAsync(session.Execution, cancellationToken)
                .ConfigureAwait(false);

            await relation
                .PrepareDefaultOrderAsync(cancellationToken)
                .ConfigureAwait(false);

            await relation
                .InitializeAsync(cancellationToken)
                .ConfigureAwait(false);

            return relation;
        }
        catch (Exception primary)
        {
            // WHY: A failed constructor has no published relation owner. Retain the actual
            // partial resources here so source qualification cannot leak a workspace reservation.
            var failure = relation is not null
                ? await GraphReadCleanup
                    .CaptureAsync(relation, primary)
                    .ConfigureAwait(false)
                : await GraphReadCleanup
                    .CaptureAsync(table, primary)
                    .ConfigureAwait(false);

            if (relation is null)
            {
                failure = await GraphReadCleanup
                    .CaptureAsync(source, failure)
                    .ConfigureAwait(false);
            }

            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    /// <summary>Reconstructs a selected old relation without reopening changed original populations.</summary>
    internal static async ValueTask<GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>> FromSnapshotAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalReadPlatform platform,
        GraphRelationalWorkspaceDialect dialect,
        GraphRelationalReadSession session,
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey> nodes,
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey> steps,
        CancellationToken cancellationToken
    )
    {
        var source = new GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>(request, platform);
        GraphRelationalSetTable? table = null;
        GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>? relation = null;

        try
        {
            source.Borrow(session);
            table = new GraphRelationalSetTable(
                request.Binding.HostBinding,
                request.Binding.GraphInstance,
                session,
                session.Execution,
                dialect);

            relation = new GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>(
                request,
                source,
                dialect,
                session,
                table);

            await relation
                .InitializeSnapshotAsync(
                    nodes,
                    steps,
                    callbackCancellationToken => session.Validate(session.Execution, callbackCancellationToken),
                    dialect.SupportsLongOffsets(session.Context),
                    cancellationToken)
                .ConfigureAwait(false);

            return relation;
        }
        catch (Exception primary)
        {
            var failure = relation is not null
                ? await GraphReadCleanup
                    .CaptureAsync(relation, primary)
                    .ConfigureAwait(false)
                : await GraphReadCleanup
                    .CaptureAsync(table, primary)
                    .ConfigureAwait(false);

            if (relation is null)
            {
                failure = await GraphReadCleanup
                    .CaptureAsync(source, failure)
                    .ConfigureAwait(false);
            }

            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    protected override ValueTask<GraphNodeInspection<TNodeKey>> InspectNodeAsync(
        TNodeKey key,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => _source.InspectNodeAsync(key, execution, cancellationToken);

    protected override async ValueTask<GraphRelationalSetAdjacency?> AdjacencyAsync(
        CancellationToken cancellationToken
    ) => await _source
        .AdjacencyAsync(cancellationToken)
        .ConfigureAwait(false);

    protected override Expression NativeValue(
        Expression value,
        RelationalTypeMapping mapping
    ) => value;

    protected override Expression DefaultOrderValue(
        Expression value,
        GraphPropertyDescriptor property
    ) => _defaultOrderCollations?.TryGetValue(property.Metadata, out var collation) is true
        ? Expression.Call(
            typeof(RelationalDbFunctionsExtensions),
            nameof(RelationalDbFunctionsExtensions.Collate),
            [value.Type],
            Expression.Constant(EF.Functions),
            value,
            Expression.Constant(collation))
        : value;

    private async ValueTask PrepareDefaultOrderAsync(
        CancellationToken cancellationToken
    )
    {
        if (!_dialect.RequiresScalarOrderCollation
            || Request.Kind is GraphSetKind.Edges or GraphSetKind.OrientedEdges or GraphSetKind.Connections)
        {
            return;
        }

        var session = _session as GraphRelationalOwnedReadSession
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "Native default ordering requires its actual qualified column owner.");

        // WHY: Inspect the indexed node populations for the exact collation terms required by this relation.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < _identity.Nodes.Count; sourceIndex++)
        {
            var source = _identity.Nodes[sourceIndex];

            // WHY: Check indexed source order terms while preserving their coordinate and collation associations.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var orderIndex = 0; orderIndex < source.Order.Count; orderIndex++)
            {
                var property = source.Order[orderIndex].Property.Metadata;
                var mapping = property.GetRelationalTypeMapping();

                if ((mapping.Converter?.ProviderClrType ?? mapping.ClrType) != typeof(string)
                    || (_identity.Nodes.Count == 1
                        && source.Key!.Components.Any(component =>
                            ReferenceEquals(component.Property?.Metadata, property))))
                {
                    continue;
                }

                var facts = await session
                    .CapturePhysicalCoordinateAsync(Request.Binding.Descriptor, property, cancellationToken)
                    .ConfigureAwait(false);

                var collation = facts.Value.Collation
                    ?? throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "A native scalar text order has no observed column collation.");

                (_defaultOrderCollations ??= []).TryAdd(property, collation);
            }
        }
    }

    protected override Expression DifferentClaim(
        GraphSourceDescriptor source,
        Expression row
    ) => GraphRelationalOriginalIdentity.DifferentClaim(Request.Binding.Descriptor, source, row, Identity.Root);

    protected override Expression EqualEndpoint(
        GraphKeyDescriptor first,
        Expression firstRow,
        GraphKeyDescriptor second,
        Expression secondRow
    ) => GraphRelationalOriginalIdentity.EqualEndpoint(
        Request.Binding.Descriptor,
        first,
        firstRow,
        second,
        secondRow,
        Identity.Root);

    protected override (Expression Directed, Expression Undirected) Kinds(
        GraphSourceDescriptor source,
        Expression row
    ) => GraphRelationalOriginalIdentity.Kinds(Request.Binding.Descriptor, source, row);

    protected override ValueTask DisposeSourceAsync() => _source.DisposeAsync();

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    protected override async ValueTask ScanAsync(
        GraphSourceDescriptor source,
        IQueryable original,
        LambdaExpression projection,
        bool transitions,
        Func<IReadOnlyList<object?[]>, CancellationToken, ValueTask> consume,
        CancellationToken cancellationToken
    )
    {
        var session = _session ?? throw new InvalidOperationException("A bounded set scan needs its native session.");
        var payloadCount = ((NewArrayExpression)projection.Body).Expressions.Count;
        using var position = GraphRelationalSetScanPosition.TryCreate(source, projection, RowMetadata, Execution);
        projection = position?.Projection ?? projection;
        long offset = 0;

        while (true)
        {
            session.Validate(Execution, cancellationToken);
            var capacity = BatchSize;
            var budget = GraphBudgetKind.ExaminedTransitions;

            if (transitions && Execution.RemainingTransitions is { } remaining)
            {
                capacity = (int)Math.Min(capacity, remaining);
            }

            if (Execution.RemainingRetainedRecords is { } retained)
            {
                var available = (int)Math.Min(BatchSize, Math.Max(0, (retained - 3) / 2));

                if (available < capacity)
                {
                    capacity = available;
                    budget = GraphBudgetKind.RetainedSearchStates;
                }
            }

            var root = position?.After(original) ?? original;
            var query = GraphRelationalSourceQuery.Select<object?[]>(root, projection);

            if (position is null)
            {
                query = (IQueryable<object?[]>)GraphPagingQuery.ApplyOffset(
                    query,
                    offset,
                    _dialect.SupportsLongOffsets(Request.Binding.Context));
            }

            if (capacity == 0)
            {
                var hasCandidate = await query
                    .AnyAsync(cancellationToken)
                    .ConfigureAwait(false);

                session.Validate(Execution, cancellationToken);

                if (hasCandidate)
                {
                    throw Execution.CreateBudgetExceededException(budget);
                }

                if (position?.TryNextFrontier() is true)
                {
                    continue;
                }

                return;
            }

            using var rows = await GraphRelationalRows<object?[]>
                .ReadAsync(
                    query,
                    Execution,
                    capacity,
                    cancellationToken)
                .ConfigureAwait(false);

            session.Validate(Execution, cancellationToken);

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
                    Execution.AcquireTransition();
                }
            }

            // WHY: The consumer can append a second bounded native batch while this projection
            // remains live. Reserve its coordination owner before invoking that asynchronous step.
            Execution.Retain(1);

            try
            {
                await consume(rows.Rows, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                Execution.Release(1);
            }

            if (position is null)
            {
                offset = checked(offset + rows.Count);
            }
            else
            {
                position.MoveAfter(
                    rows[^1]
                        .AsSpan(payloadCount));
            }
        }
    }

    private sealed class IdentityAdapter
        : GraphRelationalSetIdentity<TGraphKey, TNodeKey, TEdgeKey>
    {
        private readonly GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey> _identity;

        public IdentityAdapter(
            GraphRelationalIdentityResolution<TGraphKey, TNodeKey, TEdgeKey> identity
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
        ) => _identity.GraphReference(source, row);

        internal override Expression NodeAdmission(
            GraphSourceDescriptor source,
            Expression row
        ) => _identity.NodeAdmission(source, row);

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
        ) => _identity.EdgeAdmission(source, row, from, to, key, kind);
    }
}
