namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares strict key-shape and mapped source-property traversal without invoking user expressions.</summary>
internal static partial class GraphKeyExpressionShape
{
    private static readonly MethodInfo s_efPropertyMethod = EfPropertyMethod();

    internal static void Validate(
        LambdaExpression split,
        LambdaExpression compose
    )
    {
        var leaves = Projection(split.Body, split.Parameters[0]);
        var consumed = Projection(compose.Body, compose.Parameters[0]);

        if (leaves.Count != consumed.Count)
        {
            throw new ArgumentException("Key composition must consume every component exactly once.", nameof(compose));
        }

        var expectedPaths = new HashSet<string>(StringComparer.Ordinal);
        CollectPartPaths(split.Body, string.Empty, expectedPaths);
        var splitPaths = new HashSet<string>(StringComparer.Ordinal);
        var remaining = new List<Type>(leaves.Count);
        var paths = new HashSet<string>(StringComparer.Ordinal);

        // WHY: Keep ordered index access to validate selected coordinates in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < leaves.Count; index++)
        {
            var leaf = leaves[index];

            if (!splitPaths.Add(MemberPath(leaf, split.Parameters[0])))
            {
                throw new ArgumentException("Key decomposition cannot repeat the same component.", nameof(split));
            }

            remaining.Add(leaf.Type);
        }

        // WHY: Keep ordered index access to validate selected coordinates in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < consumed.Count; componentIndex++)
        {
            var component = consumed[componentIndex];
            var path = MemberPath(component, compose.Parameters[0]);
            var index = remaining.IndexOf(component.Type);

            if (!paths.Add(path)
                || !expectedPaths.Remove(path)
                || index < 0)
            {
                throw new ArgumentException(
                    "Key composition must preserve all component types without duplicates.",
                    nameof(compose));
            }

            remaining.RemoveAt(index);
        }
    }

    internal static ReadOnlyCollection<Expression> Projection(
        Expression expression,
        ParameterExpression parameter
    ) => Projection(expression, parameter, false);

    /// <summary>Retains mapped or closed immutable scalar coordinates without evaluating expressions.</summary>
    internal static IReadOnlyList<Expression> ProjectionMapped(
        Expression expression,
        ParameterExpression parameter
    ) => Projection(expression, parameter, true);

    private static ReadOnlyCollection<Expression> Projection(
        Expression expression,
        ParameterExpression parameter,
        bool mappedProperties
    )
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(parameter);
        List<Expression> leaves = [];
        Collect(expression, parameter, leaves, mappedProperties);

        return leaves.Count == 0
            ? throw new ArgumentException("A key component projection cannot be empty.")
            : leaves.AsReadOnly();
    }

    /// <summary>Preserves declared leaf order for one-time reconstruction of closed component bindings.</summary>
    internal static IReadOnlyList<string> ComponentPaths(
        Expression output
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        List<string> paths = [];
        CollectPartPaths(output, string.Empty, paths);

        return paths.AsReadOnly();
    }

    private static void Collect(
        Expression expression,
        ParameterExpression parameter,
        List<Expression> leaves,
        bool mappedProperties
    )
    {
        switch (expression)
        {
            case NewExpression constructed:
                // WHY: Keep ordered index access to collect projection arguments and member bindings in their stored
                // expression order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < constructed.Arguments.Count; index++)
                {
                    Collect(constructed.Arguments[index], parameter, leaves, mappedProperties);
                }

                break;
            case MemberInitExpression initialized:
                // WHY: Keep ordered index access to collect projection arguments and member bindings in their stored
                // expression order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < initialized.NewExpression.Arguments.Count; index++)
                {
                    Collect(initialized.NewExpression.Arguments[index], parameter, leaves, mappedProperties);
                }

                // WHY: Keep ordered index access to collect projection arguments and member bindings in their stored
                // expression order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < initialized.Bindings.Count; index++)
                {
                    var binding = initialized.Bindings[index];

                    if (binding is not MemberAssignment assignment)
                    {
                        throw new ArgumentException("Key shapes support explicit member assignments only.");
                    }

                    Collect(assignment.Expression, parameter, leaves, mappedProperties);
                }

                break;
            case ParameterExpression input when input == parameter:
                leaves.Add(expression);
                break;
            case MemberExpression:
                _ = MemberPath(expression, parameter);
                leaves.Add(expression);
                break;
            case MethodCallExpression call when mappedProperties && IsMappedProperty(call, parameter):
                leaves.Add(call);
                break;
            case ConstantExpression constant when mappedProperties && IsLiteral(constant):
                leaves.Add(constant);
                break;
            default:
                throw new ArgumentException("Key shapes require explicit member projections and construction.");
        }
    }

    /// <summary>Limits virtual source coordinates to the existing closed scalar manifest domain.</summary>
    internal static bool IsLiteral(
        ConstantExpression expression
    ) => expression.Value is not null
        && expression.Type == expression.Value.GetType()
        && (expression.Type.IsEnum
            || expression.Value is bool
                or byte
                or sbyte
                or short
                or ushort
                or int
                or uint
                or long
                or ulong
                or float
                or double
                or decimal
                or char
                or string
                or Guid
                or DateTime
                or DateTimeOffset
                or TimeSpan);

    /// <summary>Reduces declared construction coordinates without invoking constructors or member getters.</summary>
    internal static Expression ReadComponent(
        Expression value,
        IReadOnlyList<string> path
    )
    {
        if (path.Count > 0
            && value is ConditionalExpression conditional)
        {
            return Expression.Condition(
                conditional.Test,
                ReadComponent(conditional.IfTrue, path),
                ReadComponent(conditional.IfFalse, path));
        }

        // WHY: Use indexed traversal of the name list to resolve each member in canonical path order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var pathIndex = 0; pathIndex < path.Count; pathIndex++)
        {
            var name = path[pathIndex];

            if (value is MemberInitExpression initialized
                && initialized
                        .Bindings
                        .OfType<MemberAssignment>()
                        .SingleOrDefault(binding => binding.Member.Name == name)
                    is { } assigned)
            {
                value = assigned.Expression;
            }
            else if (value is NewExpression constructed)
            {
                var parameters = constructed.Constructor?.GetParameters() ?? [];
                var members = constructed.Type.GetMembers(
                    BindingFlags.Public | BindingFlags.Instance);

                var found = -1;

                for (var index = 0; index < constructed.Arguments.Count; index++)
                {
                    var memberName = constructed.Members is { } declared
                        ? declared[index].Name
                        : ConstructorMemberName(members, parameters[index], index, IsValueTuple(constructed.Type));

                    if (memberName == name)
                    {
                        found = index;
                        break;
                    }
                }

                value = found >= 0
                    ? constructed.Arguments[found]
                    : Expression.PropertyOrField(value, name);
            }
            else
            {
                value = Expression.PropertyOrField(value, name);
            }
        }

        return value;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static bool IsMappedProperty(
        MethodCallExpression call,
        ParameterExpression parameter
    )
    {
        if (!call.Method.IsGenericMethod
            || call.Method.GetGenericMethodDefinition() != s_efPropertyMethod
            || call.Arguments is not [_, ConstantExpression { Value: string name }]
            || string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var entity = call.Arguments[0];

        if (entity is UnaryExpression { NodeType: ExpressionType.Convert, Method: null } conversion
            && conversion.Type == typeof(object))
        {
            entity = conversion.Operand;
        }

        return entity == parameter;
    }

    private static MethodInfo EfPropertyMethod()
    {
        // WHY: An expression supplies the actual framework method identity without accepting
        // similarly named host helpers or invoking EF.Property outside an EF query.
        Expression<Func<object, string, object>> property = (entity, name) => EF.Property<object>(entity, name);

        return ((MethodCallExpression)property.Body).Method.GetGenericMethodDefinition();
    }
}
