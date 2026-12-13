namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    protected override async Task ScanAsync(
        GraphSourceDescriptor source,
        IQueryable original,
        LambdaExpression projection,
        bool transitions,
        Func<IReadOnlyList<object?[]>, CancellationToken, Task> consume,
        CancellationToken cancellationToken
    )
    {
        var session = _session ?? throw new InvalidOperationException("A bounded set scan needs its native session.");
        var payloadCount = ((NewArrayExpression)projection.Body).Expressions.Count;
        using var position = GraphRelationalSetScanPosition.TryCreate(
            source,
            projection,
            RowMetadata,
            Execution,
            _dialect.SupportsTextSeeks);

        projection = position?.Projection ?? projection;
        long offset = 0;

        while (true)
        {
            session.Validate(Execution, cancellationToken);
            var capacity = Capacity(transitions, out var budget);
            var query = PageQuery(original, projection, position, offset);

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

            offset = Advance(position, offset, rows, payloadCount);
        }
    }

    private int Capacity(
        bool transitions,
        out GraphBudgetKind budget
    )
    {
        var capacity = BatchSize;
        budget = GraphBudgetKind.ExaminedTransitions;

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

        return capacity;
    }

    private IQueryable<object?[]> PageQuery(
        IQueryable original,
        LambdaExpression projection,
        GraphRelationalSetScanPosition? position,
        long offset
    )
    {
        var root = position?.After(original) ?? original;
        var query = GraphRelationalSourceQuery.Select<object?[]>(root, projection);

        return position is null
            ? (IQueryable<object?[]>)GraphPagingQuery.ApplyOffset(
                query,
                offset,
                _dialect.SupportsLongOffsets(Request.Binding.Context))
            : query;
    }

    // WHY: Page cells carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    private static long Advance(
        GraphRelationalSetScanPosition? position,
        long offset,
        GraphRelationalRows<object?[]> rows,
        int payloadCount
    )
    {
        if (position is null)
        {
            return checked(offset + rows.Count);
        }

        position.MoveAfter(
            rows[^1]
                .AsSpan(payloadCount));

        return offset;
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
