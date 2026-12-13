namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
{
    internal static async ValueTask<MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>> OpenAsync(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphSession session,
        CancellationToken cancellationToken,
        MySqlGraphWriteProtection? protection = null,
        GraphPairSnapshot snapshotPairs = GraphPairSnapshot.None
    )
    {
        var source = new MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>(request);
        source.Borrow(session);
        var relation = new MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>(request, source, session);

        try
        {
            if (protection is not null)
            {
                relation.Tables.CapturingForWrite = true;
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
                    if (snapshotPairs is not GraphPairSnapshot.None
                        && session.Execution is
                        {
                            RemainingTransitions: null, RemainingRetainedRecords: null, Observations: null,
                        }
                        && protection.TryRequireSourceScope(mapped) is not null
                        && MySqlGraphWriteProtection.IsPlainHostSource(mapped)
                        && mapped
                            .Metadata
                            .GetProperties()
                            .All(IsPlainScalar))
                    {
                        // WHY: The native range is already held. A private endpoint projection
                        // needs current SQL and its column proofs, not a cursor loan of the first row.
                        await session
                            .RuntimeFacts
                            .EnsureTransactionalAsync(session, [mapped.Metadata], cancellationToken)
                            .ConfigureAwait(false);

                        roots.Add(
                            mapped,
                            await current
                                .PrepareCurrentQueryAsync(cancellationToken)
                                .ConfigureAwait(false));

                        continue;
                    }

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

            if (request.AsOfUtc is not null
                && protection is null
                && request.Anchors.Count == 1)
            {
                relation.Tables.EdgeInterval = source.SingleEdgeInterval;
            }

            await relation
                .InitializeAsync(cancellationToken, snapshotPairs)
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

    private static bool IsPlainScalar(
        IProperty property
    ) => property.GetRelationalTypeMapping()
            .Converter is null
        && (property.ClrType == typeof(int) || property.ClrType == typeof(long) || property.ClrType == typeof(string));

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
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
            projection = AddressProjection(row, joined, locator, payload);
        }

        long offset = 0;

        while (true)
        {
            _session.Validate(cancellationToken);
            var (capacity, budget) = Capacity(transitions);

            var page = PageQuery(
                original,
                projection,
                position,
                address,
                joined,
                offset,
                cancellationToken);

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
                AcquireTransitions(rows.Count);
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

            offset = Advance(position, address, rows, payloadCount, locator.Count, offset);
        }
    }

    private void AcquireTransitions(
        int count
    )
    {
        for (var index = 0; index < count; index++)
        {
            _session.Execution.AcquireTransition();
        }
    }

    // WHY: Column values of one row carry different CLR types; EF Core and ADO.NET exchange them as object.
    /// <summary>Moves the scan past the consumed batch; returns the offset used by unpositioned scans.</summary>
    private static long Advance(
        GraphRelationalSetScanPosition? position,
        MySqlGraphAddressQuery? address,
        MySqlGraphRows<object?[]> rows,
        int payloadCount,
        int locatorCount,
        long offset
    )
    {
        if (position is not null)
        {
            position.MoveAfter(
                rows[^1]
                    .AsSpan(payloadCount));

            return offset;
        }

        if (address is null)
        {
            return checked(offset + rows.Count);
        }

        var last = rows[^1];
        address.MoveAfter((long)last[payloadCount]!, last.AsSpan(payloadCount + 1, locatorCount));

        return offset;
    }

    private LambdaExpression AddressProjection(
        ParameterExpression row,
        bool joined,
        IReadOnlyList<IProperty> locator,
        ReadOnlyCollection<Expression> payload
    )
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

        return Expression.Lambda(
            Expression.NewArrayInit(typeof(object), payload.Concat(nativePosition)),
            row);
    }

    /// <summary>Bounds the next batch by the remaining transition and retained-record budgets.</summary>
    private (int Capacity, GraphBudgetKind Budget) Capacity(
        bool transitions
    )
    {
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

        return (capacity, budget);
    }

    private IQueryable<object?[]> PageQuery(
        IQueryable original,
        LambdaExpression projection,
        GraphRelationalSetScanPosition? position,
        MySqlGraphAddressQuery? address,
        bool joined,
        long offset,
        CancellationToken cancellationToken
    )
    {
        var root = true switch
        {
            _ when position is not null => position.After(original),
            _ when address is null => original,
            _ when joined => address.Frontier(
                original,
                Tables.RelationSql(CurrentAddress),
                Tables.ReadParameters(CurrentAddress, cancellationToken),
                RowMetadata),
            _ => address.Direct(original),
        };

        var page = MySqlGraphSourceQuery.Select<object?[]>(root, projection);

        if (position is null
            && address is null)
        {
            var supportsLongOffset = _session.Context.GetService<IQueryCompilationContextFactory>()
                is MySqlGraphPagingCompilationContextFactory { IsQualified: true };

            page = (IQueryable<object?[]>)GraphPagingQuery.ApplyOffset(page, offset, supportsLongOffset);
        }

        return page;
    }
}
