namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    internal IQueryable<Dictionary<string, object>> Query
    {
        get
        {
            if (_descriptionRoot is { } description)
            {
                return description;
            }

            if (_liveNodes is { } nodes)
            {
                return Tables.RootSql(nodes);
            }

            if (Request.Kind is not (GraphSetKind.Reachable or GraphSetKind.ReachableConnections)
                || Tables.HasUniqueDestinations)
            {
                return Pairs;
            }

            var graphKey = GraphKey;
            var graphColumns = graphKey?.Components.Select((_, index) => "G"
                    + index
                        .ToString(CultureInfo.InvariantCulture))
                ?? [];

            var keys = Columns("K")
                .Concat(graphColumns)
                .ToArray();

            var fields = RowMetadata
                .GetProperties()
                .Select(property =>
                    true switch
                    {
                        _ when keys.Contains(property.Name) => Tables.Quote(property.Name),
                        _ when property.Name == "Sequence" =>
                            $$"""MIN({{Tables.Quote("Sequence")}}) AS {{Tables.Quote("Sequence")}}""",
                        _ when property.Name == "Direct" =>
                            $$"""MAX({{Tables.Quote("Direct")}}) AS {{Tables.Quote("Direct")}}""",
                        _ => $$"""
                            {{(property.IsNullable ? "NULL" : "0")}} AS {{Tables.Quote(property.Name)}}
                            """,
                    });

            var self = string.Join(
                " AND ",
                NodeKey.Components.Select((_, index) =>
                    $$"""
                    {{Tables.Quote("O" + index.ToString(CultureInfo.InvariantCulture))}} = {{
                        Tables.Quote("K" + index.ToString(CultureInfo.InvariantCulture))
                    }}
                    """));

            return Tables.RootSql(
                $$"""
                SELECT {{string.Join(", ", fields)}}
                FROM ({{Tables.RelationSql(_visited)}}) AS {{Tables.Quote("results")}}{{
                    (Request.IncludeAnchor
                        ? ""
                        : $$""" WHERE NOT ({{self}})""")
                }}
                GROUP BY {{string.Join(", ", keys.Select(Tables.Quote))}}
                """);
        }
    }

    internal Expression BuildKey(
        string prefix,
        Expression row
    ) => BuildKey(NodeKey, prefix, row);

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    internal GraphQueryRelation<TResult> CreateRelation<TResult>(
        Expression<Func<Dictionary<string, object>, TResult>> selector,
        IReadOnlyList<string>? identity = null,
        IQueryable<Dictionary<string, object>>? input = null
    )
    {
        var query = input ?? Query;
        var row = selector.Parameters[0];
        var columns = identity ?? OutputIdentity();
        var order = columns
            .Select(column => new GraphQueryOrder(
                Expression.Lambda(Field(row, column), row),
                IdentityDescending(column),
                AscendingNullsFirst,
                PositionConverter:
                RowMetadata.FindProperty(column)!.GetRelationalTypeMapping()
                    .Converter))
            .ToArray();

        var defaults = DefaultOrder(row)
            .Concat(order)
            .ToArray();

        if (Request is { Kind: GraphSetKind.Connections, IncludeAnchor: false, CyclicSelfPairs: false })
        {
            query = query.Where(
                Expression.Lambda<Func<Dictionary<string, object>, bool>>(
                    Expression.Not(EqualKey(row, "O", row, "K")),
                    row));
        }

        return GraphQueryRelation.Create(query, selector, order, defaults, AscendingNullsFirst);
    }

    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    internal GraphQueryRelation<TResult> Result<TResult>()
    {
        var row = Expression.Parameter(typeof(Dictionary<string, object>), "result");
        var key = BuildKey("K", row);
        var origin = BuildKey("O", row);
        var graph = BuildGraphReference(
            Request.Binding.Graph,
            row,
            RowMetadata,
            GraphKey);

        var node = Node(graph, key);
        Expression output;

        if (Request.Kind is GraphSetKind.Edges or GraphSetKind.OrientedEdges)
        {
            var source = BuildKey("S", row);
            var target = BuildKey("T", row);
            var kind = Field(row, "Kind");
            var edgeKey = Request.Binding.Descriptor.IsMultigraph
                ? BuildKey(EdgeSources[0].Key!, "E", row)
                : Expression.New(
                    typeof(SimpleEdgeKey<TNodeKey>)
                        .GetConstructors()
                        .Single(),
                    source,
                    target,
                    kind);

            var edge = Expression.New(
                typeof(EdgeReference<TGraphKey, TNodeKey, TEdgeKey>)
                    .GetConstructors()
                    .Single(),
                graph,
                edgeKey,
                source,
                target,
                kind);

            var reversed = Expression.Condition(
                Expression.Equal(kind, Expression.Constant(EdgeKind.Directed)),
                Expression.Constant(Request.Direction is GraphTraversalDirection.Reverse),
                Expression.Not(EqualKey(row, "O", row, "S")));

            output = Request.Kind is GraphSetKind.Edges
                ? edge
                : Expression.New(
                    typeof(GraphStep<TGraphKey, TNodeKey, TEdgeKey>)
                        .GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                        .Single(constructor => constructor.GetParameters()
                                .Length
                            == 2),
                    edge,
                    reversed);
        }
        else if (Request.Kind is GraphSetKind.Connections)
        {
            var first = Request.Direction is GraphTraversalDirection.Forward
                ? origin
                : key;

            var second = Request.Direction is GraphTraversalDirection.Forward
                ? key
                : origin;

            output = Expression.New(
                typeof(GraphConnectionPair<TGraphKey, TNodeKey>)
                    .GetConstructors()
                    .Single(),
                Node(graph, first),
                Node(graph, second),
                Direct(row));
        }
        else if (Request.Kind is GraphSetKind.ReachableConnections)
        {
            output = Expression.New(
                typeof(GraphConnection<TGraphKey, TNodeKey>)
                    .GetConstructors()
                    .Single(),
                node,
                Direct(row));
        }
        else
        {
            output = node;
        }

        if (output.Type != typeof(TResult))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The requested set result does not match its actual native relation.");
        }

        return CreateRelation(Expression.Lambda<Func<Dictionary<string, object>, TResult>>(output, row));
    }
}
