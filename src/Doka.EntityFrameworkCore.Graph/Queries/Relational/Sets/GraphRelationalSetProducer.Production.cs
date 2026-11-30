namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private async ValueTask ProduceAsync(
        CancellationToken cancellationToken
    )
    {
        if (Request.Kind is GraphSetKind.Nodes)
        {
            await SeedNodesAsync(false, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .CompactAsync(_next, _visited, Columns("K"), _nextCount, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(_next, _nextCount, cancellationToken)
                .ConfigureAwait(false);

            _nextCount = 0;

            return;
        }

        if (Request.Kind is GraphSetKind.Edges)
        {
            await ReadEdgesAsync(null, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .CompactAsync(_next, _visited, EdgeColumns(false), _nextCount, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(_next, _nextCount, cancellationToken)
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
            .CompactAsync(_next, CurrentAddress, pairs, _nextCount, cancellationToken)
            .ConfigureAwait(false);

        await Tables
            .ClearAsync(_next, _nextCount, cancellationToken)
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
                .CompactAsync(_next, _visited, output, _nextCount, cancellationToken)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(_next, _nextCount, cancellationToken)
                .ConfigureAwait(false);

            _nextCount = 0;

            return;
        }

        await Tables
            .CopyAsync(CurrentAddress, _visited, pairs, _currentCount, cancellationToken)
            .ConfigureAwait(false);

        var firstExpansion = true;

        while (_currentCount != 0)
        {
            await ReadEdgesAsync(Tables.Root(CurrentAddress), cancellationToken)
                .ConfigureAwait(false);

            if (firstExpansion)
            {
                await Tables
                    .MergeDirectAsync(_next, _visited, pairs, cancellationToken)
                    .ConfigureAwait(false);

                firstExpansion = false;
            }

            await Tables
                .ClearAsync(CurrentAddress, _currentCount, cancellationToken)
                .ConfigureAwait(false);

            _currentCount = await Tables
                .CompactAsync(
                    _next,
                    CurrentAddress,
                    pairs,
                    _nextCount,
                    cancellationToken,
                    _visited,
                    limitOrigins: Request.CommonExistential)
                .ConfigureAwait(false);

            await Tables
                .ClearAsync(_next, _nextCount, cancellationToken)
                .ConfigureAwait(false);

            _nextCount = 0;
            await Tables
                .CopyAsync(CurrentAddress, _visited, pairs, _currentCount, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async ValueTask SeedNodesAsync(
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
                            .AppendAsync(_next, columns, accepted, operationCancellationToken)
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

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private async ValueTask ReadEdgesAsync(
        IQueryable<Dictionary<string, object>>? current,
        CancellationToken cancellationToken
    )
    {
        var adjacency = await AdjacencyAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: Compose indexed edge populations sequentially with their original identity and admission rules.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < EdgeSources.Count; sourceIndex++)
        {
            var source = EdgeSources[sourceIndex];
            var original = Expression.Parameter(source.Metadata.ClrType, "original");
            var root = EdgeSourceQuery(
                source,
                original,
                current,
                adjacency,
                out var row,
                out var edge,
                out var anchor);

            var from = Identity.Endpoint(source.SourceKey!, edge);
            var to = Identity.Endpoint(source.TargetKey!, edge);
            var kind = GraphRelationalProjection.EdgeKind(source, edge, Request.Binding.Descriptor.Kind);
            var edgeKey = Request.Binding.Descriptor.IsMultigraph
                ? GraphRelationalProjection.ReadKey(source.Key!, edge)
                : Expression.New(
                    typeof(SimpleEdgeKey<TNodeKey>)
                        .GetConstructors()
                        .Single(),
                    from.Key,
                    to.Key,
                    kind);

            var edgeAdmission = Identity.EdgeAdmission(source, edge, from.Key, to.Key, edgeKey, kind);
            Expression reversed = anchor is null
                ? Expression.Constant(false)
                : Expression.Not(EndpointEquals(source.SourceKey!, edge, anchor, "K"));

            var neighbor = Expression.Condition(reversed, from.Key, to.Key);
            List<Expression> members = [];
            IReadOnlyList<string> columns;

            if (current is null
                || Request.Kind is GraphSetKind.OrientedEdges)
            {
                columns = EdgeColumns(current is not null);
                members.AddRange(KeyParts(from.Key, NodeKey));
                members.AddRange(KeyParts(to.Key, NodeKey));

                if (Request.Binding.Descriptor.IsMultigraph)
                {
                    members.AddRange(KeyParts(edgeKey, source.Key!));
                }

                members.Add(kind);

                if (current is not null)
                {
                    members.AddRange(
                        Columns("O")
                            .Select(column => Field(anchor!, column)));

                    members.AddRange(KeyParts(neighbor, NodeKey));
                }
            }
            else
            {
                columns = Columns("O")
                    .Concat(Columns("K"))
                    .Append("Direct")
                    .ToArray();

                members.AddRange(
                    Columns("O")
                        .Select(column => Field(anchor!, column)));

                members.AddRange(KeyParts(neighbor, NodeKey));
                members.Add(
                    Expression.Condition(
                        EqualKey(anchor!, "O", anchor!, "K"),
                        Expression.Constant(1),
                        Expression.Constant(0)));
            }

            var identityCount = members.Count;
            var admissionMask = Identity.EndpointAdmissionMask(source, edge);
            members.AddRange(
                new[]
                {
                    from.Exists,
                    to.Exists,
                    from.Claims,
                    to.Claims,
                    admissionMask ?? from.Admitted,
                    admissionMask is null
                        ? to.Admitted
                        : Expression.Constant(false),
                    edgeAdmission,
                    kind,
                    DifferentClaim(source, edge),
                    EqualEndpoint(source.SourceKey!, edge, source.TargetKey!, edge),
                });

            var projection = Expression.Lambda(
                Expression.NewArrayInit(
                    typeof(object),
                    members.Select(member =>
                        Expression.Convert(member, typeof(object)))),
                row);

            await ScanAsync(
                    source,
                    root,
                    projection,
                    true,
                    (values, operationCancellationToken) => AppendAcceptedEdgesAsync(
                        values,
                        identityCount,
                        admissionMask is not null,
                        columns,
                        operationCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    /// <summary>Builds one original edge population or its ordered join to the current native frontier.</summary>
    private IQueryable EdgeSourceQuery(
        GraphSourceDescriptor source,
        ParameterExpression original,
        IQueryable<Dictionary<string, object>>? current,
        GraphRelationalSetAdjacency? adjacency,
        out ParameterExpression row,
        out Expression edge,
        out Expression? anchor
    )
    {
        var root = Identity.Root(source);
        anchor = null;

        if (current is null)
        {
            row = original;
            edge = original;
            root = OrderOriginal(root, source, original);
        }
        else
        {
            var joined = typeof(GraphRelationalSetJoin<>).MakeGenericType(original.Type);
            var frontier = Expression.Parameter(current.ElementType, "current");
            var selection = Expression.New(
                joined
                    .GetConstructors()
                    .Single(),
                [frontier, original],
                joined.GetProperty("Current")!,
                joined.GetProperty("Original")!);

            var collection = Expression.Lambda(
                typeof(Func<,>).MakeGenericType(
                    frontier.Type,
                    typeof(IEnumerable<>).MakeGenericType(original.Type)),
                root.Expression,
                frontier);

            var call = Expression.Call(
                typeof(Queryable),
                nameof(Queryable.SelectMany),
                [frontier.Type, original.Type, joined],
                current.Expression,
                Expression.Quote(collection),
                Expression.Quote(Expression.Lambda(selection, frontier, original)));

            root = current.Provider.CreateQuery(call);
            row = Expression.Parameter(joined, "joined");
            edge = Expression.Property(row, "Original");
            var currentAnchor = Expression.Property(row, "Current");
            anchor = currentAnchor;
            var incident = Incident(source, edge, currentAnchor);

            if (adjacency is not null)
            {
                incident = Expression.AndAlso(
                    incident,
                    adjacency.IncidentOriginal(
                        source,
                        edge,
                        NodeKey
                            .Components
                            .Select((_, index) => Field(
                                currentAnchor,
                                "K"
                                + index
                                    .ToString(CultureInfo.InvariantCulture)))
                            .ToArray(),
                        Request.Direction));
            }

            root = GraphRelationalSourceQuery.Where(root, Expression.Lambda(incident, row));
            root = Order(root, row, Field(currentAnchor, "Sequence"), false);

            var locators = GraphRelationalSourceQuery.Locator(source);

            // WHY: Extend the native query ordering with each indexed physical locator term.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var locatorIndex = 0; locatorIndex < locators.Count; locatorIndex++)
            {
                root = Order(root, row, GraphRelationalProjection.Property(edge, locators[locatorIndex]), true);
            }
        }

        return root;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Validates already charged endpoint claims before appending admitted native edge results.</summary>
    private async ValueTask AppendAcceptedEdgesAsync(
        IReadOnlyList<object?[]> values,
        int identityCount,
        bool hasAdmissionMask,
        IReadOnlyList<string> columns,
        CancellationToken cancellationToken
    )
    {
        var accepted = new List<object?[]>(values.Count);

        // WHY: Validate indexed native edge rows before consuming their endpoint admission flags.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < values.Count; index++)
        {
            var value = values[index];
            ValidateEdge(value, identityCount);

            var sourceAdmitted = !hasAdmissionMask
                ? (bool)value[identityCount + 4]!
                : GraphEndpointAdmissionMask.Source((int)value[identityCount + 4]!);

            var targetAdmitted = !hasAdmissionMask
                ? (bool)value[identityCount + 5]!
                : GraphEndpointAdmissionMask.Target((int)value[identityCount + 4]!);

            if (sourceAdmitted
                && targetAdmitted
                && (bool)value[identityCount + 6]!)
            {
                accepted.Add(value);
            }
        }

        await Tables
            .AppendAsync(_next, columns, accepted, cancellationToken)
            .ConfigureAwait(false);

        _nextCount = checked(_nextCount + accepted.Count);
    }
}
