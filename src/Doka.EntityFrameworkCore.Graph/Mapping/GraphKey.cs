namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Creates explicit decomposition and composition for canonical mapped key types.</summary>
[PublicAPI]
public static class GraphKey
{
    /// <summary>Retains a component projection and a matching reconstruction expression.</summary>
    /// <typeparam name="TKey">The complete graph, node, edge, or recurrence key.</typeparam>
    /// <typeparam name="TParts">The explicit component shape, with stable component order and types.</typeparam>
    /// <param name="split">A member projection from the canonical key to its components.</param>
    /// <param name="compose">Construction of the canonical key using every projected component exactly once.</param>
    /// <returns>The reusable typed shape used to select existing mapped components.</returns>
    /// <remarks>
    /// Shapes may use scalar parts, named member projections, explicit member initialization, record constructors
    /// whose parameter names match readable public members, or ValueTuple constructors with positional fields.
    /// Validation checks complete member and type consumption without invoking either expression. It does not
    /// prove arbitrary constructor behavior or that user-supplied expressions are mathematical inverses.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// A projection is empty or reconstruction does not consume its complete shape.
    /// </exception>
    public static GraphKeyShape<TKey, TParts> Components<TKey, TParts>(
        Expression<Func<TKey, TParts>> split,
        Expression<Func<TParts, TKey>> compose
    )
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(compose);
        GraphKeyExpressionShape.Validate(split, compose);

        return new GraphKeyShape<TKey, TParts>(split, compose);
    }
}

/// <summary>
/// Preserves explicit key expressions without serializing native components into an artificial identity.
/// </summary>
/// <typeparam name="TKey">The canonical key type reconstructed by this shape.</typeparam>
/// <typeparam name="TParts">The exact projected component shape.</typeparam>
[PublicAPI]
public sealed class GraphKeyShape<TKey, TParts>
    where TKey : notnull
{
    internal GraphKeyShape(
        Expression<Func<TKey, TParts>> split,
        Expression<Func<TParts, TKey>> compose
    )
    {
        Split = split;
        Compose = compose;
    }

    internal Expression<Func<TKey, TParts>> Split { get; }
    internal Expression<Func<TParts, TKey>> Compose { get; }
}

/// <summary>Shares strict key-shape and mapped source-property traversal without invoking user expressions.</summary>
internal static class GraphKeyExpressionShape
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

    private static void CollectPartPaths(
        Expression expression,
        string prefix,
        ICollection<string> paths
    )
    {
        switch (expression)
        {
            case NewExpression { Members: { } members } constructed:
                for (var index = 0; index < members.Count; index++)
                {
                    var path = prefix.Length == 0
                        ? members[index].Name
                        : prefix + "." + members[index].Name;

                    CollectPartPaths(constructed.Arguments[index], path, paths);
                }

                break;
            case NewExpression constructed:
                CollectConstructorPaths(constructed, prefix, paths);
                break;
            case MemberInitExpression initialized:
                if (initialized.NewExpression.Arguments.Count != 0)
                {
                    CollectConstructorPaths(initialized.NewExpression, prefix, paths);
                }

                // WHY: Keep ordered index access to collect expression bindings in their existing member order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < initialized.Bindings.Count; index++)
                {
                    var binding = initialized.Bindings[index];

                    if (binding is not MemberAssignment assignment)
                    {
                        throw new ArgumentException("Component shapes require explicit member assignments.");
                    }

                    var path = prefix.Length == 0
                        ? binding.Member.Name
                        : prefix + "." + binding.Member.Name;

                    CollectPartPaths(assignment.Expression, path, paths);
                }

                break;
            case MemberExpression:
            case ParameterExpression:
                paths.Add(prefix);
                break;
            default:
                throw new ArgumentException("The component shape must name each projected member explicitly.");
        }
    }

    private static void CollectConstructorPaths(
        NewExpression constructed,
        string prefix,
        ICollection<string> paths
    )
    {
        var constructor = constructed.Constructor
            ?? throw new ArgumentException("Component construction requires explicit constructor metadata.");

        var parameters = constructor.GetParameters();
        var members = constructed.Type.GetMembers(
            BindingFlags.Public | BindingFlags.Instance);

        var tuple = IsValueTuple(constructed.Type);

        for (var index = 0; index < parameters.Length; index++)
        {
            var memberName = ConstructorMemberName(members, parameters[index], index, tuple);
            var path = prefix.Length == 0
                ? memberName
                : prefix + "." + memberName;

            CollectPartPaths(constructed.Arguments[index], path, paths);
        }
    }

    private static string ConstructorMemberName(
        MemberInfo[] members,
        ParameterInfo parameter,
        int index,
        bool tuple
    )
    {
        var expectedName = tuple switch
        {
            true => index switch
            {
                7 => "Rest",
                _ => "Item" + (index + 1).ToString(CultureInfo.InvariantCulture),
            },
            _ => parameter.Name,
        };

        string? result = null;

        // WHY: Ordinary constructors use camelCase parameters for PascalCase members. Require a unique
        // ordinal case-insensitive, type-compatible member without running getters or inferring constructor
        // assignments; genuine tuple positions keep their fixed runtime member names.
        var comparer = tuple
            ? StringComparer.Ordinal
            : StringComparer.OrdinalIgnoreCase;

        foreach (var member in members)
        {
            if (!comparer.Equals(member.Name, expectedName))
            {
                continue;
            }

            var type = member switch
            {
                PropertyInfo { GetMethod.IsStatic: false } property when property.GetIndexParameters()
                        .Length
                    == 0 => property.PropertyType,
                FieldInfo { IsStatic: false } field => field.FieldType,
                _ => null,
            };

            if (type != parameter.ParameterType)
            {
                continue;
            }

            if (result is not null)
            {
                throw new ArgumentException(
                    "A component constructor parameter has ambiguous readable member metadata.");
            }

            result = member.Name;
        }

        return result
            ?? throw new ArgumentException(
                "Each component constructor parameter must name one readable member of its type.");
    }

    private static bool IsValueTuple(
        Type type
    )
    {
        if (!type.IsGenericType)
        {
            return false;
        }

        var definition = type.GetGenericTypeDefinition();

        return definition == typeof(ValueTuple<>)
            || definition == typeof(ValueTuple<,>)
            || definition == typeof(ValueTuple<,,>)
            || definition == typeof(ValueTuple<,,,>)
            || definition == typeof(ValueTuple<,,,,>)
            || definition == typeof(ValueTuple<,,,,,>)
            || definition == typeof(ValueTuple<,,,,,,>)
            || definition == typeof(ValueTuple<,,,,,,,>);
    }

    private static string MemberPath(
        Expression expression,
        ParameterExpression parameter
    )
    {
        List<string> members = [];

        while (expression is MemberExpression member)
        {
            members.Add(member.Member.Name);
            expression = member.Expression ?? throw new ArgumentException("Static members are not key components.");
        }

        if (expression != parameter)
        {
            throw new ArgumentException("Each key component must be rooted in its declared input parameter.");
        }

        members.Reverse();

        return string.Join(".", members);
    }
}
