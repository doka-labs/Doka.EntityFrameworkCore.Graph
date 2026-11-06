namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Composes directional incidence after the native identity owner supplies endpoint equality.</summary>
internal static class MySqlGraphIncidence
{
    /// <summary>Admits opposite incidence only for undirected originals, retaining self-edge deduplication.</summary>
    internal static Expression Match(
        Expression kind,
        Expression forward,
        Expression reverse,
        GraphTraversalDirection direction
    )
    {
        var undirected = Expression.Equal(kind, Expression.Constant(EdgeKind.Undirected));

        return direction is GraphTraversalDirection.Forward
            ? Expression.OrElse(forward, Expression.AndAlso(undirected, reverse))
            : Expression.OrElse(reverse, Expression.AndAlso(undirected, forward));
    }
}
