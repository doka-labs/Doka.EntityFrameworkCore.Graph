namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
{
    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private async Task ReadEdgesAsync(
        IQueryable<Dictionary<string, object>>? current,
        CancellationToken cancellationToken
    )
    {
        var adjacency = await AdjacencyAsync(cancellationToken)
            .ConfigureAwait(false);

        if (current is null
            || _currentCount <= FrontierWindow)
        {
            await ReadEdgeWindowAsync(current, adjacency, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        // WHY: A page orders the joined rows by frontier sequence and edge key. The native planners evaluate
        // that join for every later frontier row before they apply the page limit, so one unbounded frontier
        // costs time quadratic in its size. A fixed sequence window bounds each page to that window.
        var sequence = RowMetadata.FindProperty("Sequence")!;
        var row = Expression.Parameter(current.ElementType, "frontier");
        var values = GraphRelationalSourceQuery.Select<long>(
            current,
            Expression.Lambda(GraphRelationalProjection.Property(row, sequence), row));

        var first = await values
            .MinAsync(cancellationToken)
            .ConfigureAwait(false);

        var last = await values
            .MaxAsync(cancellationToken)
            .ConfigureAwait(false);

        for (var after = first - 1; after < last; after = checked(after + FrontierWindow))
        {
            var bounds = Expression.AndAlso(
                Expression.GreaterThan(
                    GraphRelationalProjection.Property(row, sequence),
                    GraphRelationalProjection.Parameter(after, typeof(long))),
                Expression.LessThanOrEqual(
                    GraphRelationalProjection.Property(row, sequence),
                    GraphRelationalProjection.Parameter(Math.Min(last, after + FrontierWindow), typeof(long))));

            var window = (IQueryable<Dictionary<string, object>>)GraphRelationalSourceQuery.Where(
                current,
                Expression.Lambda(bounds, row));

            await ReadEdgeWindowAsync(window, adjacency, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private async Task ReadEdgeWindowAsync(
        IQueryable<Dictionary<string, object>>? current,
        GraphRelationalSetAdjacency? adjacency,
        CancellationToken cancellationToken
    )
    {
        // WHY: Compose indexed edge populations sequentially with their original identity and admission rules.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < EdgeSources.Count; sourceIndex++)
        {
            var source = EdgeSources[sourceIndex];
            var (root, projection, columns, identityCount, masked) = EdgeProjection(source, current, adjacency);

            await ScanAsync(
                    source,
                    root,
                    projection,
                    true,
                    (values, operationCancellationToken) => AppendAcceptedEdgesAsync(
                        values,
                        identityCount,
                        masked,
                        columns,
                        operationCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Composes one edge population's root and its identity, endpoint and admission projection.</summary>
    private (IQueryable Root, LambdaExpression Projection, IReadOnlyList<string> Columns, int IdentityCount, bool Masked
        ) EdgeProjection(
            GraphSourceDescriptor source,
            IQueryable<Dictionary<string, object>>? current,
            GraphRelationalSetAdjacency? adjacency
        )
    {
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
        var (columns, members) = IdentityMembers(
            source,
            current,
            from.Key,
            to.Key,
            edgeKey,
            kind,
            neighbor,
            anchor);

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
                members.Select(member => Expression.Convert(member, typeof(object)))),
            row);

        return (root, projection, columns, identityCount, admissionMask is not null);
    }

    /// <summary>Selects the result columns and identity members of an edge or oriented-neighbor row.</summary>
    private (IReadOnlyList<string> Columns, List<Expression> Members) IdentityMembers(
        GraphSourceDescriptor source,
        IQueryable<Dictionary<string, object>>? current,
        Expression from,
        Expression to,
        Expression edgeKey,
        Expression kind,
        Expression neighbor,
        Expression? anchor
    )
    {
        List<Expression> members = [];
        IReadOnlyList<string> columns;

        if (current is null
            && Request.Kind is GraphSetKind.Neighbors)
        {
            members.AddRange(
                KeyParts(
                    Request.Direction is GraphTraversalDirection.Forward
                        ? to
                        : from,
                    NodeKey));

            return (Columns("K"), members);
        }

        if (current is null
            || Request.Kind is GraphSetKind.OrientedEdges)
        {
            columns = EdgeColumns(current is not null);
            members.AddRange(KeyParts(from, NodeKey));
            members.AddRange(KeyParts(to, NodeKey));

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

        return (columns, members);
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
            if (Request.Kind is GraphSetKind.Neighbors)
            {
                var endpoint = IncidentKey(source);
                var parts = GraphRelationalProjection.Split(NodeKey, Request.Anchors[0]);
                var selected = GraphRelationalProjection.EqualComponents(endpoint, original, parts);
                root = GraphRelationalSourceQuery.Where(root, Expression.Lambda(selected, original));
            }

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
                typeof(Func<,>).MakeGenericType(frontier.Type, typeof(IEnumerable<>).MakeGenericType(original.Type)),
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
                                "K" + index.ToString(CultureInfo.InvariantCulture)))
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
    private async Task AppendAcceptedEdgesAsync(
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
            .AppendAsync(Next, columns, accepted, cancellationToken)
            .ConfigureAwait(false);

        _nextCount = checked(_nextCount + accepted.Count);
    }
}
