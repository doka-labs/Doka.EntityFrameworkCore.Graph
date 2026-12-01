namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Expands public reference projections back to native columns before EF translation.</summary>
internal sealed class GraphQueryExpression : ExpressionVisitor
{
    private readonly ParameterExpression _parameter;
    private readonly Expression _replacement;

    private GraphQueryExpression(
        ParameterExpression parameter,
        Expression replacement
    )
    {
        _parameter = parameter;
        _replacement = replacement;
    }

    internal static Expression Replace(
        Expression body,
        ParameterExpression parameter,
        Expression replacement
    ) => new GraphQueryExpression(parameter, replacement).Visit(body);

    protected override Expression VisitParameter(
        ParameterExpression node
    ) => node == _parameter
        ? _replacement
        : node;

    protected override Expression VisitMember(
        MemberExpression node
    )
    {
        var target = Visit(node.Expression);

        if (target is NewExpression { Type.IsGenericType: true } step
            && step.Type.GetGenericTypeDefinition() == typeof(GraphStep<,,>)
            && step.Arguments.Count == 2
            && node.Member.Name is "From" or "To")
        {
            // WHY: Core retains one edge and orientation bit. Expand its endpoint views
            // for SQL without adding duplicate endpoint fields to every materialized step.
            var edge = step.Arguments[0];
            var from = node.Member.Name == "From";
            var forward = Expression.Property(
                edge,
                from
                    ? "Source"
                    : "Target");

            var reverse = Expression.Property(
                edge,
                from
                    ? "Target"
                    : "Source");

            var key = Expression.Condition(step.Arguments[1], reverse, forward);
            var graph = Expression.Property(edge, "Graph");
            var reference = typeof(NodeReference<,>).MakeGenericType(
                step
                    .Type
                    .GetGenericArguments()
                    .Take(2)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());

            return Visit(
                Expression.New(
                    reference
                        .GetConstructors()[0],
                    graph,
                    key));
        }

        if (target is NewExpression construction)
        {
            if (construction.Members is { } members)
            {
                for (var index = 0; index < members.Count; index++)
                {
                    if (members[index].Name == node.Member.Name)
                    {
                        return construction.Arguments[index];
                    }
                }
            }

            // WHY: References and positional result records expose constructor-backed read-only properties.
            var parameters = construction.Constructor?.GetParameters();

            for (var index = 0; parameters is not null && index < parameters.Length; index++)
            {
                if (construction.Arguments[index].Type == node.Type
                    && string.Equals(parameters[index].Name, node.Member.Name, StringComparison.OrdinalIgnoreCase))
                {
                    return construction.Arguments[index];
                }
            }
        }

        if (target is MemberInitExpression initialized)
        {
            // WHY: Inspect the indexed initializer bindings in order and return the first matching assignment.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < initialized.Bindings.Count; index++)
            {
                if (initialized.Bindings[index] is MemberAssignment assignment
                    && assignment.Member.Name == node.Member.Name)
                {
                    return assignment.Expression;
                }
            }
        }

        return node.Update(target);
    }
}
