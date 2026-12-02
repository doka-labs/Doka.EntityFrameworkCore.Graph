namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Rejects conflicting repeated roles while allowing structurally equivalent expressions.</summary>
internal static class GraphDeclarationMerge
{
    internal static T Select<T>(
        T? current,
        T next,
        string role
    )
        where T : class
    {
        ArgumentNullException.ThrowIfNull(next);

        if (current is not null
            && !Equivalent(current, next))
        {
            throw new InvalidOperationException($"The graph role '{role}' is already configured differently.");
        }

        return current ?? next;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static bool Equivalent(
        object? left,
        object? right
    ) => (left, right) switch
    {
        (LambdaExpression first, LambdaExpression second) =>
            ExpressionEqualityComparer.Instance.Equals(first, second),
        (GraphSelection first, GraphSelection second) => first.EquivalentTo(second),
        _ => Equals(left, right),
    };
}
