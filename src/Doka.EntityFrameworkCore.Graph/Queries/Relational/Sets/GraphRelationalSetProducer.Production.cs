namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async Task ProduceAsync(
        CancellationToken cancellationToken
    )
    {
        if (Request.Kind is GraphSetKind.Nodes)
        {
            await SeedNodesAsync(false, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .CompactAsync(Next, _visited, Columns("K"), _nextCount, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(Next, _nextCount, cancellationToken)
                .ConfigureAwait(false);

            _nextCount = 0;

            return;
        }

        if (Request.Kind is GraphSetKind.Edges)
        {
            await ReadEdgesAsync(null, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .CompactAsync(Next, _visited, EdgeColumns(false), _nextCount, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(Next, _nextCount, cancellationToken)
                .ConfigureAwait(false);

            _nextCount = 0;

            return;
        }

        // WHY: Resolve indexed required anchors before result predicates or an empty page can hide them.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Request.Anchors.Count; index++)
        {
            var inspected = await InspectNodeAsync(
                    Request.Anchors[index],
                    Execution,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!inspected.Exists)
            {
                throw new GraphReferenceException(
                    GraphReferenceRole.Node,
                    "A required anchor is absent from its qualified node population.");
            }
        }

        await SeedNodesAsync(true, cancellationToken)
            .ConfigureAwait(false);

        var pairs = Columns("O")
            .Concat(Columns("K"))
            .ToArray();

        _currentCount = await Tables
            .CompactAsync(Next, CurrentAddress, pairs, _nextCount, cancellationToken)
            .ConfigureAwait(false);

        await Tables
            .ClearAsync(Next, _nextCount, cancellationToken)
            .ConfigureAwait(false);

        _nextCount = 0;

        if (Request.Kind is GraphSetKind.Neighbors or GraphSetKind.OrientedEdges)
        {
            await ReadEdgesAsync(Tables.Root(CurrentAddress), cancellationToken)
                .ConfigureAwait(false);

            var output = Request.Kind is GraphSetKind.OrientedEdges
                ? EdgeColumns(true)
                : Columns("K");

            await Tables
                .CompactAsync(Next, _visited, output, _nextCount, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(Next, _nextCount, cancellationToken)
                .ConfigureAwait(false);

            _nextCount = 0;

            return;
        }

        // WHY: For a non-reflexive reachable set, the result projection already excludes
        // the origin. A positive walk can therefore use the same closure as cyclic pairs.
        if (_currentCount != 0
            && Request is ({ Kind: GraphSetKind.Connections, CyclicSelfPairs: true }
                or { Kind: GraphSetKind.Reachable or GraphSetKind.ReachableConnections, IncludeAnchor: false })
                and
                {
                    CommonExistential: false,
                    NodePredicates.Count: 0, EdgePredicates.Count: 0,
                    NodeDataPredicates.Count: 0, EdgeDataPredicates.Count: 0,
                    Binding.Descriptor: { IsMultigraph: false, Adjacency: null },
                }
            && Execution is { RemainingTransitions: null, RemainingRetainedRecords: null, Observations: null }
            && HasDirectOrientation
            && NodeKey.Components.Count == 1
            && GraphKey?.Components.Count == Identity.Nodes[0].GraphKey?.Components.Count
            && await Tables
                .TryCloseSelectedAsync(
                    _currentCount,
                    Request.Anchors.Count == 1,
                    Request.AsOfUtc is not null,
                    CurrentAddress,
                    _visited,
                    Identity.Nodes[0],
                    EdgeSources[0],
                    Request.Direction,
                    cancellationToken)
                .ConfigureAwait(false))
        {
            return;
        }

        // WHY: Only a universal seed covers every possible intermediate node. Its validated first
        // expansion is the complete admitted transition relation. Metered walks keep per-hop accounting.
        if (Request is
            {
                Kind: GraphSetKind.Connections, CommonExistential: false,
                AnchorPredicate.Body: ConstantExpression { Value: true },
            }
            && Execution is { RemainingTransitions: null, RemainingRetainedRecords: null, Observations: null }
            && Tables is GraphRelationalSetTable { SupportsRecursiveClosure: true } recursive)
        {
            await ReadEdgesAsync(Tables.Root(CurrentAddress), cancellationToken)
                .ConfigureAwait(false);

            await recursive
                .CloseAsync(
                    Next,
                    _visited,
                    Request.CyclicSelfPairs
                        ? null
                        : CurrentAddress,
                    pairs,
                    cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(CurrentAddress, _currentCount, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(Next, _nextCount, cancellationToken)
                .ConfigureAwait(false);

            _currentCount = 0;
            _nextCount = 0;

            return;
        }

        // WHY: A cyclic self pair must come from an expansion. Seeds stay out of the visited pairs, so a path that
        // returns to its origin is admitted as a new pair instead of being absorbed by the seed row.
        if (!Request.CyclicSelfPairs)
        {
            await Tables
                .CopyAsync(CurrentAddress, _visited, pairs, _currentCount, cancellationToken)
                .ConfigureAwait(false);
        }

        var firstExpansion = true;

        while (_currentCount != 0)
        {
            await ReadEdgesAsync(Tables.Root(CurrentAddress), cancellationToken)
                .ConfigureAwait(false);

            if (firstExpansion)
            {
                await Tables
                    .MergeDirectAsync(Next, _visited, pairs, cancellationToken)
                    .ConfigureAwait(false);

                firstExpansion = false;
            }

            await Tables
                .ClearAsync(CurrentAddress, _currentCount, cancellationToken)
                .ConfigureAwait(false);

            _currentCount = 0;

            // WHY: _nextCount counts every appended candidate, so zero proves the next role empty and the expansion
            // finished: compacting, clearing and copying it would be empty commands. The cleared frontier has released
            // its charge; the checkpoint keeps the cancellation and elapsed-time check those commands began with. A
            // non-empty next role whose candidates were all visited still takes the transfers below.
            if (_nextCount == 0)
            {
                Execution.Checkpoint(cancellationToken);

                break;
            }

            _currentCount = await Tables
                .CompactAsync(
                    Next,
                    CurrentAddress,
                    pairs,
                    _nextCount,
                    cancellationToken,
                    _visited,
                    limitOrigins: Request.CommonExistential)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(Next, _nextCount, cancellationToken)
                .ConfigureAwait(false);

            _nextCount = 0;
            await Tables
                .CopyAsync(CurrentAddress, _visited, pairs, _currentCount, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async Task SeedNodesAsync(
        bool anchors,
        CancellationToken cancellationToken
    )
    {
        // WHY: Compose each indexed node population into the requested native result relation.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < Identity.Nodes.Count; sourceIndex++)
        {
            var source = Identity.Nodes[sourceIndex];
            var root = Identity.Root(source);
            var row = Expression.Parameter(root.ElementType, "node");
            var selected = anchors || (Request.Kind is GraphSetKind.Nodes && Request.AnchorPredicate is not null)
                ? SelectAnchor(source, row)
                : Expression.Constant(true);

            var conflict = GraphRelationalEndpointMembership.DifferentClaim(
                Identity.Nodes,
                source,
                row,
                Identity.Root);

            var values = source.Key!
                .Components
                .Select(component => NativeValue(
                    GraphRelationalProjection.Component(component, row),
                    component.NativeMapping!))
                .ToArray();

            var projected = values
                .Concat(
                    anchors
                        ? values
                        : [])
                .Concat(new[] { conflict, Identity.NodeAdmission(source, row) })
                .ToArray();

            root = GraphRelationalSourceQuery.Where(root, Expression.Lambda(selected, row));
            root = OrderOriginal(root, source, row);
            var projection = Expression.Lambda(
                Expression.NewArrayInit(
                    typeof(object),
                    projected.Select(value =>
                        Expression.Convert(value, typeof(object)))),
                row);

            var columns = anchors
                ? Columns("O")
                    .Concat(Columns("K"))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()
                : Columns("K");

            var arity = columns.Length;
            await ScanAsync(
                    source,
                    root,
                    projection,
                    false,

                    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF
                    // Core and ADO.NET exchange them as object.
                    async (rows, operationCancellationToken) =>
                    {
                        var accepted = new List<object?[]>(rows.Count);

                        // WHY: Validate indexed native rows in arrival order before accepting their identity
                        // coordinates.
                        // ReSharper disable once ForCanBeConvertedToForeach
                        for (var index = 0; index < rows.Count; index++)
                        {
                            var value = rows[index];

                            if ((bool)value[arity]!)
                            {
                                throw new GraphQueryException(
                                    GraphQueryFailureReason.SourceIdentityConflict,
                                    "Different original rows claim one complete node identity.");
                            }

                            if ((bool)value[arity + 1]!)
                            {
                                accepted.Add(value);
                            }
                        }

                        await Tables
                            .AppendAsync(Next, columns, accepted, operationCancellationToken)
                            .ConfigureAwait(false);

                        _nextCount = checked(_nextCount + accepted.Count);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Selects the complete explicit/predicate anchor population before traversal.</summary>
    private Expression SelectAnchor(
        GraphSourceDescriptor source,
        Expression row
    )
    {
        Expression selected = Expression.Constant(false);

        // WHY: Fold indexed request anchors into the native predicate in request order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < Request.Anchors.Count; index++)
        {
            selected = Expression.OrElse(
                selected,
                GraphRelationalProjection.EqualComponents(
                    source.Key!,
                    row,
                    GraphRelationalProjection.Split(source.Key!, Request.Anchors[index])));
        }

        if (Request.AnchorPredicate is { } predicate)
        {
            var graph = Identity.GraphReference(source, row);
            var reference = Node(graph, GraphRelationalProjection.ReadKey(source.Key!, row));
            selected = Expression.OrElse(
                selected,
                GraphQueryExpression.Replace(
                    predicate.Body,
                    predicate.Parameters[0],
                    reference));
        }

        return selected;
    }
}
