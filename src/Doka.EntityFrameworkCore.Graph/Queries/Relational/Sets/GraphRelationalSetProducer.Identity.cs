namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private Expression Incident(
        GraphSourceDescriptor source,
        Expression edge,
        Expression anchor
    )
    {
        if (HasDirectOrientation)
        {
            var endpoint = IncidentKey(source);
            Expression match = Expression.Constant(true);

            // WHY: The frontier already proves the principal exists. Expose the complete endpoint tuple
            // to the optimizer so the edge index can be sought instead of probing a principal per pair.
            for (var index = 0; index < endpoint.Components.Count; index++)
            {
                match = Expression.AndAlso(
                    match,
                    GraphRelationalProjection.Equal(
                        GraphRelationalProjection.Component(endpoint.Components[index], edge),
                        Field(anchor, "K" + index.ToString(CultureInfo.InvariantCulture))));
            }

            return match;
        }

        var forward = EndpointEquals(source.SourceKey!, edge, anchor, "K");
        var reverse = EndpointEquals(source.TargetKey!, edge, anchor, "K");
        var kinds = Kinds(source, edge);

        return Request.Direction is GraphTraversalDirection.Forward
            ? Expression.OrElse(forward, Expression.AndAlso(kinds.Undirected, reverse))
            : Expression.OrElse(reverse, Expression.AndAlso(kinds.Undirected, forward));
    }

    private Expression EndpointEquals(
        GraphKeyDescriptor endpoint,
        Expression edge,
        Expression row,
        string prefix
    ) => EndpointEquals(
        endpoint,
        edge,
        index => Field(
            row,
            prefix
            + index
                .ToString(CultureInfo.InvariantCulture)));

    private Expression EndpointEquals(
        GraphKeyDescriptor endpoint,
        Expression edge,
        Func<int, Expression> coordinate
    )
    {
        Expression match = Expression.Constant(false);

        // WHY: Build principal identity alternatives from the indexed node-source description.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < Identity.Nodes.Count; sourceIndex++)
        {
            var source = Identity.Nodes[sourceIndex];
            if (endpoint.PrincipalSourcePath is { } selected
                && selected != source.Path)
            {
                continue;
            }

            var principal = Expression.Parameter(source.Metadata.ClrType, "principal");
            var condition = GraphRelationalEndpointMembership.Match(endpoint, source, edge, principal);

            for (var index = 0; index < source.Key!.Components.Count; index++)
            {
                condition = Expression.AndAlso(
                    condition,
                    GraphRelationalProjection.Equal(
                        GraphRelationalProjection.Component(source.Key.Components[index], principal),
                        coordinate(index)));
            }

            match = Expression.OrElse(
                match,
                GraphRelationalSourceQuery.Any(Identity.Root(source), Expression.Lambda(condition, principal)));
        }

        return match;
    }

    /// <summary>Reads the native first-step flag retained through pair and reachable-union aggregation.</summary>
    private BinaryExpression Direct(
        Expression row
    ) => Expression.NotEqual(Field(row, "Direct"), Expression.Constant(0));

    private bool IdentityDescending(
        string column
    )
    {
        if (column.Length < 2
            || !int.TryParse(column.AsSpan(1), out var index))
        {
            return false;
        }

        var source = true switch
        {
            _ when column[0] == 'E' => true switch
            {
                _ when EdgeSources.Count == 0 => null,
                _ => EdgeSources[0],
            },
            _ => Identity.Nodes[0],
        };

        var component = source?.Key?.Components[index].Property;

        return component is not null
            && source!.Order.FirstOrDefault(order =>
                    ReferenceEquals(order.Property.Metadata, component.Metadata))
                ?.Descending is true;
    }

    private IEnumerable<GraphQueryOrder> DefaultOrder(
        ParameterExpression result
    )
    {
        if (Request.Kind is GraphSetKind.Edges or GraphSetKind.OrientedEdges or GraphSetKind.Connections)
        {
            yield break;
        }

        // WHY: Build effective ordering from the indexed node-source description and its declared terms.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < Identity.Nodes.Count; sourceIndex++)
        {
            var source = Identity.Nodes[sourceIndex];

            // WHY: Inspect indexed source order terms while tracking which keys already supply result coordinates.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var orderIndex = 0; orderIndex < source.Order.Count; orderIndex++)
            {
                var order = source.Order[orderIndex];
                var keyComponent = Identity.Nodes.Count == 1
                    ? source.Key!.Components.FirstOrDefault(component =>
                        ReferenceEquals(component.Property?.Metadata, order.Property.Metadata))
                    : null;

                if (keyComponent is not null)
                {
                    // WHY: The complete admitted key already has its qualified native column
                    // collation. A scalar Host subquery/COALESCE can erase that collation on SQLite.
                    var copied = Field(result, "K" + keyComponent.Index.ToString(CultureInfo.InvariantCulture));
                    var type = order.Property.Metadata.ClrType;
                    var keyValue = copied.Type == type
                        ? copied
                        : Expression.Convert(copied, type);

                    yield return new GraphQueryOrder(
                        Expression.Lambda(keyValue, result),
                        order.Descending,
                        AscendingNullsFirst,
                        PositionConverter:
                        RowMetadata.FindProperty("K" + keyComponent.Index.ToString(CultureInfo.InvariantCulture))!
                            .GetRelationalTypeMapping()
                            .Converter);

                    continue;
                }

                var original = Expression.Parameter(source.Metadata.ClrType, "orderSource");
                Expression match = Expression.Constant(true);

                for (var index = 0; index < source.Key!.Components.Count; index++)
                {
                    match = Expression.AndAlso(
                        match,
                        GraphRelationalProjection.Equal(
                            GraphRelationalProjection.Component(source.Key.Components[index], original),
                            Field(result, "K" + index.ToString(CultureInfo.InvariantCulture))));
                }

                var root = GraphRelationalSourceQuery.Where(
                    Identity.Root(source),
                    Expression.Lambda(match, original));

                var value = NativeValue(
                    GraphRelationalSourceQuery.First(
                        root,
                        Expression.Lambda(
                            GraphRelationalProjection.Property(original, order.Property),
                            original)),
                    order.Property.Metadata.GetRelationalTypeMapping());

                yield return new GraphQueryOrder(
                    Expression.Lambda(DefaultOrderValue(value, order.Property), result),
                    order.Descending,
                    AscendingNullsFirst,
                    PositionConverter: order.Property.Metadata.GetRelationalTypeMapping()
                        .Converter);
            }
        }
    }

    private string[] Columns(
        string prefix
    ) => NodeKey
        .Components
        .Select((_, index) =>
            prefix + index.ToString(CultureInfo.InvariantCulture))

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private string[] EdgeColumns(
        bool oriented
    )
    {
        var columns = Columns("S")
            .Concat(Columns("T"));

        if (Request.Binding.Descriptor.IsMultigraph)
        {
            columns = columns.Concat(
                EdgeSources[0].Key!.Components.Select((_, index) =>
                    "E" + index.ToString(CultureInfo.InvariantCulture)));
        }

        columns = columns.Append("Kind");

        return (oriented
            ? columns
                .Concat(Columns("O"))
                .Concat(Columns("K"))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            : columns).ToArray();
    }

    private string[] OutputIdentity() => true switch
    {
        _ when Request.Kind is GraphSetKind.Connections => Columns("O")
            .Concat(Columns("K"))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray(),
        _ when Request.Kind is GraphSetKind.Edges or GraphSetKind.OrientedEdges => EdgeColumns(
            Request.Kind is GraphSetKind.OrientedEdges),
        _ => Columns("K"),
    };

    private Expression Field(
        Expression row,
        string name
    )
    {
        var property = RowMetadata.FindProperty(name)!;

        return NativeValue(
            GraphRelationalProjection.Property(row, property),
            property.GetRelationalTypeMapping());
    }

    private Expression EqualKey(
        Expression left,
        string leftPrefix,
        Expression right,
        string rightPrefix
    )
    {
        Expression equal = Expression.Constant(true);

        for (var index = 0; index < NodeKey.Components.Count; index++)
        {
            equal = Expression.AndAlso(
                equal,
                GraphRelationalProjection.Equal(
                    Field(left, leftPrefix + index.ToString(CultureInfo.InvariantCulture)),
                    Field(right, rightPrefix + index.ToString(CultureInfo.InvariantCulture))));
        }

        return equal;
    }

    private Expression BuildKey(
        GraphKeyDescriptor key,
        string prefix,
        Expression row
    ) => BuildResultKey(key, prefix, row, RowMetadata);

    /// <summary>Reconstructs complete canonical result coordinates, including stored literal components.</summary>
    private Expression BuildResultKey(
        GraphKeyDescriptor key,
        string prefix,
        Expression row,
        IEntityType rowMetadata
    ) => GraphSetResultKey.Build(
        key,
        prefix,
        row,
        rowMetadata,
        (value, property) => NativeValue(value, property.GetRelationalTypeMapping()));

    private Expression BuildGraphReference(
        GraphReference<TGraphKey> graph,
        Expression row,
        IEntityType rowMetadata,
        GraphKeyDescriptor? graphKey
    ) => GraphSetResultKey.Graph(
        graph,
        row,
        rowMetadata,
        graphKey,
        (value, property) => NativeValue(value, property.GetRelationalTypeMapping()));

    private IEnumerable<Expression> KeyParts(
        Expression value,
        GraphKeyDescriptor key
    ) => key.Components.Select(component => NativeValue(
        GraphKeyExpressionShape.ReadComponent(value, component.Path),
        component.NativeMapping!));

    private static NewExpression Node(
        Expression graph,
        Expression key
    ) => Expression.New(
        typeof(NodeReference<TGraphKey, TNodeKey>)
            .GetConstructors()
            .Single(),
        graph,
        key);

    private static IQueryable OrderOriginal(
        IQueryable root,
        GraphSourceDescriptor source,
        ParameterExpression row
    )
    {
        var then = false;
        var locators = GraphRelationalSourceQuery.Locator(source);

        // WHY: Apply indexed locator ordering sequentially so each term extends the preceding native order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < locators.Count; index++)
        {
            root = Order(root, row, GraphRelationalProjection.Property(row, locators[index]), then);
            then = true;
        }

        return root;
    }

    private static IQueryable Order(
        IQueryable root,
        ParameterExpression row,
        Expression key,
        bool then
    ) => root.Provider.CreateQuery(
        Expression.Call(
            typeof(Queryable),
            then
                ? nameof(Queryable.ThenBy)
                : nameof(Queryable.OrderBy),
            [root.ElementType, key.Type],
            root.Expression,
            Expression.Quote(Expression.Lambda(key, row))));

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private void ValidateEdge(
        object?[] row,
        int offset
    )
    {
        if (!(bool)row[offset]!
            || !(bool)row[offset + 1]!)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.EndpointIntegrityViolation,
                "An original edge has no participating scoped endpoint.");
        }

        if ((int)row[offset + 2]! != 1
            || (int)row[offset + 3]! != 1
            || (bool)row[offset + 8]!)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SourceIdentityConflict,
                "An original edge or endpoint has conflicting native identity claims.");
        }

        Request.Binding.Descriptor.Rules.ValidateEdge((EdgeKind)row[offset + 7]!, (bool)row[offset + 9]!);
    }
}
