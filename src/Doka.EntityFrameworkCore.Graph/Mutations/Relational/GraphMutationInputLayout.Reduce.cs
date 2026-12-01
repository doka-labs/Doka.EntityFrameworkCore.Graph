namespace Doka.EntityFrameworkCore.Graph;

internal partial class GraphMutationInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
{
    /// <summary>Reduces only the declared input/value constructors before ordinary SQL translation.</summary>
    private sealed class Reduce : ExpressionVisitor
    {
        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            var owner = Visit(node.Expression);

            if (owner is NewExpression { Constructor: { } constructor } created)
            {
                var parameters = constructor.GetParameters();

                for (var index = 0; index < parameters.Length; index++)
                {
                    if (string.Equals(parameters[index].Name, node.Member.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        return Visit(created.Arguments[index]);
                    }
                }
            }

            if (owner is MemberInitExpression initialized)
            {
                // WHY: Use indexed traversal of the binding list to resolve the first exact assignment in the existing
                // expression-binding order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var bindingIndex = 0; bindingIndex < initialized.Bindings.Count; bindingIndex++)
                {
                    var binding = initialized.Bindings[bindingIndex];

                    if (binding is MemberAssignment assignment
                        && assignment.Member == node.Member)
                    {
                        return Visit(assignment.Expression);
                    }
                }
            }

            if (owner is MethodCallExpression call
                && call.Method.DeclaringType == typeof(GraphValue)
                && call.Method.IsGenericMethod
                && call.Method.GetGenericArguments()
                    .Length
                == 1
                && node.Member.DeclaringType == call.Method.ReturnType)
            {
                // WHY: Only the declared typed factories have presence semantics that SQL can inline;
                // an unrelated same-name method must retain its ordinary evaluation behavior.
                return (call.Method.Name, node.Member.Name) switch
                {
                    (nameof(GraphValue.Specified), nameof(GraphValue<>.IsSpecified)) => Expression.Constant(true),
                    (nameof(GraphValue.Specified), nameof(GraphValue<>.Value)) => Visit(call.Arguments[0]),
                    (nameof(GraphValue.Omitted), nameof(GraphValue<>.IsSpecified)) => Expression.Constant(false),
                    (nameof(GraphValue.Omitted), nameof(GraphValue<>.Value)) => Expression.Default(node.Type),
                    _ => node.Update(owner),
                };
            }

            return owner is DefaultExpression
                ? Expression.Default(node.Type)
                : node.Update(owner);
        }
    }
}
