namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Builds the common directed and undirected target-endpoint selection for feature reads.</summary>
internal static class GraphFeatureTargetSelection
{
    /// <summary>Captures direction tests before the provider binds the current node's source identity.</summary>
    internal static (Expression Reversed, Expression Undirected) Orientation(
        Expression kind,
        GraphTraversalDirection direction
    )
    {
        Expression reversed = direction is GraphTraversalDirection.Reverse
            ? Expression.Equal(kind, Expression.Constant(EdgeKind.Directed))
            : Expression.Constant(false);

        // WHY: Build this test before native identity binding, preserving the original expression-construction order.
        var undirected = Expression.Equal(kind, Expression.Constant(EdgeKind.Undirected));

        return (reversed, undirected);
    }

    /// <summary>Chooses the target principal while preserving native key matching without a dispatcher.</summary>
    internal static Expression Match(
        GraphSourceDescriptor source,
        GraphSourceDescriptor nodes,
        Expression edge,
        Expression node,
        (Expression Reversed, Expression Undirected) orientation,
        Expression sourceMatchesCurrent
    )
    {
        var opposite = Expression.AndAlso(orientation.Undirected, Expression.Not(sourceMatchesCurrent));
        var reversed = Expression.OrElse(orientation.Reversed, opposite);
        var principal = Expression.Parameter(nodes.Metadata.ClrType, "targetPrincipal");
        var from = Endpoint(source.SourceKey!, nodes, edge, node, principal);
        var to = Endpoint(source.TargetKey!, nodes, edge, node, principal);

        return Expression.Condition(reversed, from, to);
    }

    /// <summary>Builds one endpoint match only for its declared logical principal population.</summary>
    private static Expression Endpoint(
        GraphKeyDescriptor endpoint,
        GraphSourceDescriptor nodes,
        Expression edge,
        Expression node,
        ParameterExpression principal
    ) => endpoint.PrincipalSourcePath is { } path
        && !StringComparer.Ordinal.Equals(path, nodes.Path)
            ? Expression.Constant(false)
            : GraphRelationalProjection.Replace(
                GraphRelationalEndpointMembership.Match(endpoint, nodes, edge, principal),
                principal,
                node);
}
