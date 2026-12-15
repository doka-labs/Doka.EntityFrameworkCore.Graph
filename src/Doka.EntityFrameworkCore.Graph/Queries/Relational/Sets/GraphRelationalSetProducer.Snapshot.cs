namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Reconstructs initial pairs from captured admitted nodes and oriented one-hop facts.</summary>
    /// <remarks>
    /// The old facts retain native complete key domains and admission at the group beginning. No live
    /// original, current Host attribute, new incarnation or current adjacency is consulted here.
    /// </remarks>
    protected async Task InitializeSnapshotAsync(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> nodes,
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> steps,
        Action<CancellationToken> validate,
        bool supportsLongOffset,
        CancellationToken cancellationToken,
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>? finalFacts = null
    )
    {
        // WHY: The portable recursive engines deduplicate complete pairs without a session depth limit.
        // Only unrestricted comparisons pass both snapshots. Other requests keep their accounting path.
        if (finalFacts is not null
            && Tables is GraphRelationalSetTable { SupportsRecursiveClosure: true })
        {
            await CloseDeltaAsync(nodes, finalFacts, validate, cancellationToken)
                .ConfigureAwait(false);

            PublishPairedDelta(_visited);

            return;
        }

        var recursive = nodes.Request.Kind is GraphSetKind.OrientedEdges
            && NodeKey.Components.Count is 1
            && await steps
                .Tables
                .CanCloseSnapshotAsync(steps._visited, cancellationToken)
                .ConfigureAwait(false);

        // WHY: Only private scalar snapshots omit the candidate role. A paired result needs both
        // depth proofs before allocating any output. Other captures keep independent lifetimes.
        if (recursive
            && nodes._privatePairs
            && finalFacts is { _privatePairs: true }
            && await finalFacts
                .Tables
                .CanCloseSnapshotAsync(finalFacts._visited, cancellationToken)
                .ConfigureAwait(false))
        {
            await CloseDeltaAsync(nodes, finalFacts, validate, cancellationToken)
                .ConfigureAwait(false);

            PublishPairedDelta(_visited);

            return;
        }

        // WHY: Only the old owner needs a reverse frontier. A private endpoint capture
        // does not allocate the otherwise unused candidate role on the final owner.
        if (finalFacts is not null
            && nodes._next is null)
        {
            nodes._next = await nodes
                .Tables
                .CreateLookupAsync([Columns("K")], cancellationToken)
                .ConfigureAwait(false);
        }

        if (recursive)
        {
            await CloseSnapshotAsync(nodes, steps, finalFacts, validate, cancellationToken)
                .ConfigureAwait(false);

            Tables.Publish();

            return;
        }

        await CreateProductionRolesAsync(cancellationToken)
            .ConfigureAwait(false);

        var pairs = Columns("O")
            .Concat(Columns("K"))
            .ToArray();

        if (nodes.Request.Kind is GraphSetKind.OrientedEdges)
        {
            if (finalFacts is not null)
            {
                await PrepareOriginsAsync(nodes, finalFacts, validate, cancellationToken)
                    .ConfigureAwait(false);

                if (nodes._restrictedOrigins is 0
                    && Tables is GraphRelationalSetTable)
                {
                    // WHY: Equal one-hop sets imply equal positive closures. Both directions can
                    // borrow the same empty result, including after a parallel edge was removed.
                    PublishPairedDelta(_visited);

                    return;
                }
            }

            await ExpandOriginsAsync(nodes, steps, pairs, validate, cancellationToken)
                .ConfigureAwait(false);

            Tables.Publish();

            return;
        }

        var seeded = await AppendSnapshotAsync(
                SeedQuery(nodes),
                Next,
                pairs,
                false,
                validate,
                supportsLongOffset,
                cancellationToken)
            .ConfigureAwait(false);

        _currentCount = await Tables
            .CompactAsync(Next, CurrentAddress, pairs, seeded, cancellationToken)
            .ConfigureAwait(false);

        await Tables
            .ClearAsync(Next, seeded, cancellationToken)
            .ConfigureAwait(false);

        // WHY: A cyclic self pair must come from an expansion. Seeds stay out of the visited pairs, so a path that
        // returns to its origin is admitted as a new pair instead of being absorbed by the seed row.
        if (!Request.CyclicSelfPairs)
        {
            await Tables
                .CopyAsync(CurrentAddress, _visited, pairs, _currentCount, cancellationToken)
                .ConfigureAwait(false);
        }

        var first = true;

        while (_currentCount != 0)
        {
            validate(cancellationToken);
            var count = await AppendSnapshotAsync(
                    StepQuery(steps),
                    Next,
                    pairs
                        .Append("Direct")
                        .ToArray(),
                    true,
                    validate,
                    supportsLongOffset,
                    cancellationToken)
                .ConfigureAwait(false);

            if (first)
            {
                await Tables
                    .MergeDirectAsync(Next, _visited, pairs, cancellationToken)
                    .ConfigureAwait(false);

                first = false;
            }

            await Tables
                .ClearAsync(CurrentAddress, _currentCount, cancellationToken)
                .ConfigureAwait(false);

            if (count == 0)
            {
                _currentCount = 0;
                Execution.Checkpoint(cancellationToken);

                break;
            }

            _currentCount = await Tables
                .CompactAsync(Next, CurrentAddress, pairs, count, cancellationToken, _visited)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(Next, count, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .CopyAsync(CurrentAddress, _visited, pairs, _currentCount, cancellationToken)
                .ConfigureAwait(false);
        }

        Tables.Publish();
    }

    /// <summary>
    /// Projects every captured old origin, in sequence order, as its own initial old and current key.
    /// </summary>
    private IQueryable<object?[]> SeedQuery(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> nodes
    )
    {
        var row = Expression.Parameter(typeof(Dictionary<string, object>), "oldNode");

        // WHY: The selected old origins were already materialized before the Host callback.
        // Reapplying their predicate here could consume changed Host attributes or a volatile SQL value.
        var originals = (IQueryable<Dictionary<string, object>>)Order(nodes.Query, row, Field(row, "Sequence"), false);
        var seeds = Columns("K")
            .Select(column => Field(row, column));

        var seedProjection = Expression.Lambda(
            Expression.NewArrayInit(
                typeof(object),

                // WHY: This field projection reads a private column array and builds the old-key half.
                // ReSharper disable once PossibleMultipleEnumeration
                seeds

                    // WHY: The same repeatable field projection also builds the current-key half.
                    // ReSharper disable once PossibleMultipleEnumeration
                    .Concat(seeds)
                    .Select(value => Expression.Convert(value, typeof(object)))),
            row);

        return GraphRelationalSourceQuery.Select<object?[]>(originals, seedProjection);
    }

    /// <summary>Joins the current frontier with the captured one-hop facts and projects each reached pair.</summary>
    private IQueryable<object?[]> StepQuery(
        GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey> steps
    )
    {
        var current = Tables.Root(CurrentAddress);
        var frontier = Expression.Parameter(typeof(Dictionary<string, object>), "oldFrontier");
        var step = Expression.Parameter(typeof(Dictionary<string, object>), "oldStep");
        var carrier = typeof(GraphRelationalSetJoin<Dictionary<string, object>>);
        var joined = Expression.New(
            carrier
                .GetConstructors()
                .Single(),
            [frontier, step],
            carrier.GetProperty("Current")!,
            carrier.GetProperty("Original")!);

        var collection =
            Expression.Lambda<Func<Dictionary<string, object>, IEnumerable<Dictionary<string, object>>>>(
                steps.Query.Expression,
                frontier);

        var selector =
            Expression
                .Lambda<Func<Dictionary<string, object>, Dictionary<string, object>,
                    GraphRelationalSetJoin<Dictionary<string, object>>>>(joined, frontier, step);

        var root = current.SelectMany(collection, selector);
        var pair = Expression.Parameter(carrier, "oldPair");
        var anchor = Expression.Property(pair, "Current");
        var edge = Expression.Property(pair, "Original");
        root = root.Where(
            Expression.Lambda<Func<GraphRelationalSetJoin<Dictionary<string, object>>, bool>>(
                EqualKey(anchor, "K", edge, "O"),
                pair));

        root = (IQueryable<GraphRelationalSetJoin<Dictionary<string, object>>>)Order(
            root,
            pair,
            Field(anchor, "Sequence"),
            false);

        root = (IQueryable<GraphRelationalSetJoin<Dictionary<string, object>>>)Order(
            root,
            pair,
            Field(edge, "Sequence"),
            true);

        var cells = Columns("O")
            .Select(column => Field(anchor, column))
            .Concat(
                Columns("K")
                    .Select(column => Field(edge, column)))
            .Append(
                Expression.Condition(
                    EqualKey(anchor, "O", anchor, "K"),
                    Expression.Constant(1),
                    Expression.Constant(0)));

        var projection = Expression.Lambda(
            Expression.NewArrayInit(typeof(object), cells.Select(value => Expression.Convert(value, typeof(object)))),
            pair);

        return GraphRelationalSourceQuery.Select<object?[]>(root, projection);
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Reads captured facts in bounded closed-reader batches under the original native owner.</summary>
    private async ValueTask<long> AppendSnapshotAsync(
        IQueryable<object?[]> query,
        string destination,
        IReadOnlyList<string> columns,
        bool transitions,
        Action<CancellationToken> validate,
        bool supportsLongOffset,
        CancellationToken cancellationToken
    )
    {
        // WHY: This stable non-payload label distinguishes reconstructed old-fact reads in native
        // command traces without exposing identities or requiring another diagnostic query.
        query = query.TagWith("doka-graph-old-view");
        long offset = 0;

        while (true)
        {
            validate(cancellationToken);
            var capacity = 128;

            if (transitions && Execution.RemainingTransitions is { } remaining)
            {
                capacity = (int)Math.Min(capacity, remaining);
            }

            if (Execution.RemainingRetainedRecords is { } retained)
            {
                capacity = (int)Math.Min(capacity, Math.Max(0, (retained - 3) / 2));
            }

            var page = (IQueryable<object?[]>)GraphPagingQuery.ApplyOffset(query, offset, supportsLongOffset);

            if (capacity == 0)
            {
                if (await page
                    .AnyAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Execution.CreateBudgetExceededException(
                        transitions && Execution.RemainingTransitions is 0
                            ? GraphBudgetKind.ExaminedTransitions
                            : GraphBudgetKind.RetainedSearchStates);
                }

                return offset;
            }

            using var rows = await GraphRelationalRows<object?[]>
                .ReadAsync(page, Execution, capacity, cancellationToken)
                .ConfigureAwait(false);

            validate(cancellationToken);

            if (rows is null
                || rows.Count == 0)
            {
                return offset;
            }

            if (transitions)
            {
                for (var index = 0; index < rows.Count; index++)
                {
                    Execution.AcquireTransition();
                }
            }

            Execution.Retain(1);

            try
            {
                await Tables
                    .AppendAsync(destination, columns, rows.Rows, cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                Execution.Release(1);
            }

            offset = checked(offset + rows.Count);
        }
    }
}
