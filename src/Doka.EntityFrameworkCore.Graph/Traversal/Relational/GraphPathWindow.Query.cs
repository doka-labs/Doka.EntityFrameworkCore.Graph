namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphPathWindow<TNodeKey, TEdgeKey, TCost>
{
    private IQueryable<Row> Query(
        TNodeKey node
    )
    {
        var row = Expression.Parameter(_edges.ElementType, "pathEdge");
        var origin = GraphRelationalProjection.Property(row, _edge.SourceKey!.Properties[0]);
        var destination = GraphRelationalProjection.Property(row, _edge.TargetKey!.Properties[0]);
        var forward = _direction is GraphTraversalDirection.Forward;
        var anchor = forward
            ? origin
            : destination;

        var neighbor = forward
            ? destination
            : origin;

        var boundary = GraphRelationalProjection.Parameter(node, typeof(TNodeKey));
        var range = _descending
            ? Expression.LessThanOrEqual(anchor, boundary)
            : Expression.GreaterThanOrEqual(anchor, boundary);

        var root = GraphRelationalSourceQuery.Where(_edges, Expression.Lambda(range, row));
        var ordered = Order(Order(root, row, anchor, false), row, neighbor, true);

        // WHY: The admitted anchor is an already inspected principal. The physical key proves
        // uniqueness of the other endpoint. A full cost proof already checked every endpoint.
        var principal = Expression.Parameter(_nodes.ElementType, "pathNode");
        var match = Expression.Equal(GraphRelationalProjection.Property(principal, _key), neighbor);
        var exists = _cost is null
            ? GraphRelationalSourceQuery.Any(_nodes, Expression.Lambda(match, principal))
            : Expression.Constant(true);

        var price = _cost is null
            ? Expression.Default(typeof(TCost))
            : GraphRelationalProjection.Property(row, _cost);

        var projection = Expression.New(
            typeof(Row)
                .GetConstructors()
                .Single(),
            anchor,
            neighbor,
            exists,
            price);

        return GraphRelationalSourceQuery.Select<Row>(ordered, Expression.Lambda(projection, row));
    }

    private IQueryable Order(
        IQueryable root,
        ParameterExpression row,
        Expression coordinate,
        bool secondary
    )
    {
        var operation = (secondary, _descending) switch
        {
            (false, false) => nameof(Queryable.OrderBy),
            (false, true) => nameof(Queryable.OrderByDescending),
            (true, false) => nameof(Queryable.ThenBy),
            (true, true) => nameof(Queryable.ThenByDescending),
        };

        return root.Provider.CreateQuery(
            Expression.Call(
                typeof(Queryable),
                operation,
                [root.ElementType, coordinate.Type],
                root.Expression,
                Expression.Quote(Expression.Lambda(coordinate, row))));
    }

    private readonly record struct Row(
        TNodeKey Anchor,
        TNodeKey Neighbor,
        bool Exists,
        TCost Cost
    );
}
