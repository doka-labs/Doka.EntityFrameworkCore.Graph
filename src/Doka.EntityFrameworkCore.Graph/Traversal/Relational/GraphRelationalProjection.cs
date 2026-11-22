namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Composes ordinary EF expressions; it never translates expressions to SQL or evaluates row predicates.
/// </summary>
internal static class GraphRelationalProjection
{
    private static readonly ConditionalWeakTable<GraphKeyDescriptor, KeyParts> s_parts = new();
    private static readonly ConditionalWeakTable<Type, Func<object?, Expression>> s_parameterFactories = new();

    private static readonly MethodInfo s_captureMethod = typeof(GraphRelationalProjection)
        .GetMethod(nameof(Capture), BindingFlags.Static | BindingFlags.NonPublic)!;

    private static readonly MethodInfo s_parameterMarker =
        ((MethodCallExpression)((Expression<Func<int, int>>)(value => EF.Parameter(value))).Body)
        .Method.GetGenericMethodDefinition();

    /// <summary>Binds one operation-local value through the same captured-member shape as ordinary EF LINQ.</summary>
    internal static Expression Parameter(
        object? value,
        Type mappedType
    )
    {
        var factory = s_parameterFactories.GetValue(
            mappedType,
            static type => s_captureMethod
                .MakeGenericMethod(type)
                .CreateDelegate<Func<object?, Expression>>());

        return factory(value);
    }

    /// <summary>
    /// Binds complete reference ownership while leaving its instance key in the native expression tree.
    /// </summary>
    internal static Expression BoundGraphReference<TGraphKey>(
        GraphReference<TGraphKey> graph,
        Expression key
    )
        where TGraphKey : notnull
    {
        var domain = graph.Domain
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A native reference projection requires its actual bound graph domain.");

        var constructor = typeof(GraphReference<TGraphKey>)
            .GetConstructors(
                BindingFlags.Instance
                | BindingFlags.NonPublic)
            .Single(candidate => candidate.GetParameters()
                    .Length
                == 2);

        return Expression.New(constructor, Parameter(domain, typeof(GraphReferenceDomain)), key);
    }

    internal static Expression Property(
        Expression row,
        IProperty property
    ) => Expression.Call(
        typeof(EF),
        nameof(EF.Property),
        [property.ClrType],
        row,
        Expression.Constant(property.Name));

    internal static Expression Property(
        Expression row,
        GraphPropertyDescriptor property
    ) => Property(row, property.Metadata);

    internal static Expression Replace(
        Expression expression,
        Expression source,
        Expression target
    ) => new Substitution(source, target).Visit(expression)!;

    internal static Expression Apply(
        LambdaExpression expression,
        Expression argument
    ) => Replace(expression.Body, expression.Parameters[0], argument);

    internal static Expression ReadKey(
        GraphKeyDescriptor key,
        Expression row
    ) => key.Read is { } read
        ? Apply(read, row)
        : throw new GraphQueryException(
            GraphQueryFailureReason.UnsupportedCombination,
            "The mapped canonical key has no qualified scalar/component read expression.");

    internal static object?[] Split(
        GraphKeyDescriptor key,
        object value
    ) => s_parts
        .GetValue(key, static descriptor => new KeyParts(descriptor))
        .Split(value);

    /// <summary>Snapshots complete mapped coordinates and invokes their sole canonical key constructor.</summary>
    internal static object Compose(
        GraphKeyDescriptor key,
        IReadOnlyList<object?> values
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(values);

        if (key.Components.Count != values.Count)
        {
            throw new ArgumentException("A canonical key requires every declared coordinate.", nameof(values));
        }

        var components = new object?[values.Count];

        for (var index = 0; index < components.Length; index++)
        {
            var component = key.Components[index];
            components[index] = true switch
            {
                _ when component.Property is { } property => Snapshot(property.Metadata, values[index]),
                _ when component.NativeMapping is { } mapping => GraphHostProofValueSnapshots.Snapshot(mapping.Comparer,
                        values[index])
                    ?? throw Invariant("A virtual key coordinate has no qualified native snapshot value."),
                _ => throw Invariant("A virtual key coordinate has no qualified native snapshot mapping."),
            };
        }

        return key.Compose is null
            ? components[0]
            ?? throw Invariant("A required scalar canonical key cannot be null.")
            : KeyComposer
                .Cache
                .GetValue(key, static shape => new KeyComposer(shape))
                .Compose(components);
    }

    /// <summary>Validates actual mapped scalar type/nullability before taking its shared detached snapshot.</summary>
    internal static object? Snapshot(
        IProperty property,
        object? value
    )
    {
        if ((value is null && !property.IsNullable)
            || (value is not null
                && !(Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType).IsInstanceOfType(value)))
        {
            throw new ArgumentException("A value differs from its actual mapped scalar type.");
        }

        return GraphHostProofValueSnapshots.Snapshot(property, value);
    }

    internal static Expression EqualComponents(
        GraphKeyDescriptor key,
        Expression row,
        IReadOnlyList<object?> values,
        Func<GraphKeyComponentDescriptor, Expression?>? virtualComparison = null
    )
    {
        if (key.Components.Count != values.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The complete key does not match its declared canonical coordinate count.");
        }

        Expression result = Expression.Constant(true);

        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            var expected = Parameter(values[index], component.ClrType);

            // WHY: A virtual coordinate is its declared constant even when the remaining key
            // reads through a principal join. Marking that row expression would violate EF.Parameter.
            var equal = component.Literal is { } literal
                ? virtualComparison?.Invoke(component)
                ?? EqualLiterals(Expression.Constant(literal.Value, component.ClrType), expected)
                : Equal(Component(key, index, row), expected);

            result = Expression.AndAlso(result, equal);
        }

        return result;
    }

    /// <summary>Reads one source coordinate; virtual values never masquerade as host columns.</summary>
    internal static Expression Component(
        GraphKeyComponentDescriptor component,
        Expression row
    ) => component.Property is { } property
        ? Property(row, property)
        : Expression.Constant(component.Literal!.Value, component.ClrType);

    internal static Expression Component(
        GraphKeyDescriptor key,
        int index,
        Expression row
    ) => key.BindingKind is GraphEndpointBindingKind.PrincipalJoin
        ? GraphKeyExpressionShape.ReadComponent(ReadKey(key, row), key.Components[index].Path)
        : Component(key.Components[index], row);

    internal static RelationalTypeMapping NativeMapping(
        GraphKeyComponentDescriptor component,
        IRelationalTypeMappingSource mappings
    ) => component.NativeMapping
        ?? (component.NativeValue is { } native
            ? mappings.FindMapping(component.ClrType, native.ColumnType)
            : null)
        ?? throw new GraphQueryException(
            GraphQueryFailureReason.UnsupportedCombination,
            "A virtual canonical coordinate has no qualified native representation.");

    internal static Expression EqualComponents(
        IReadOnlyList<GraphPropertyDescriptor> properties,
        Expression row,
        IReadOnlyList<object?> values
    )
    {
        if (properties.Count != values.Count)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The complete key does not match its mapped component count.");
        }

        Expression result = Expression.Constant(true);

        for (var index = 0; index < properties.Count; index++)
        {
            result = Expression.AndAlso(
                result,
                Equal(
                    Property(row, properties[index]),
                    Parameter(values[index], properties[index].ClrType)));
        }

        return result;
    }

    /// <summary>Compares two row-independent virtual operands using EF's native parameter translation.</summary>
    /// <remarks>Mapped row expressions must use <see cref="Equal" /> without parameter markers.</remarks>
    internal static Expression EqualLiterals(
        Expression left,
        Expression right
    )
    {
        // WHY: Both markers precede Equal so EF cannot fold its complete predicate using CLR
        // equality. Native type mapping and connection collation remain the provider's authority.
        return Equal(
            Expression.Call(s_parameterMarker.MakeGenericMethod(left.Type), left),
            Expression.Call(s_parameterMarker.MakeGenericMethod(right.Type), right));
    }

    internal static Expression Equal(
        Expression left,
        Expression right
    )
    {
        if (left.Type != right.Type)
        {
            if (Nullable.GetUnderlyingType(left.Type) == right.Type)
            {
                right = Expression.Convert(right, left.Type);
            }
            else if (Nullable.GetUnderlyingType(right.Type) == left.Type)
            {
                left = Expression.Convert(left, right.Type);
            }
            else
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The mapped relationship components have incompatible native model types.");
            }
        }

        return Expression.Equal(left, right);
    }

    /// <summary>Gets the explicitly mapped native value of one structural edge direction.</summary>
    internal static GraphConstantValue KindConstant(
        GraphSourceDescriptor source,
        EdgeKind kind
    ) => source.Roles.Single(role => role.Kind is GraphRoleKind.EdgeKind
                && role.Name == kind.ToString())
            .Constant
        ?? throw new GraphQueryException(
            GraphQueryFailureReason.QualificationUndetermined,
            "A mapped structural kind has no declared native constant.");

    /// <summary>Interprets a configured Host direction value through its actual native comparison.</summary>
    internal static Expression EdgeKind(
        GraphSourceDescriptor source,
        Expression row,
        GraphKind graphKind
    )
    {
        if (source.EdgeKind is not { } property)
        {
            return Expression.Constant(
                graphKind is GraphKind.Undirected
                    ? Doka.Graph.EdgeKind.Undirected
                    : Doka.Graph.EdgeKind.Directed);
        }

        var native = Property(row, property);
        var directed = Equal(
            native,
            Parameter(
                KindConstant(
                        source,
                        Doka.Graph.EdgeKind.Directed)
                    .Value,
                property.ClrType));

        var undirected = Equal(
            native,
            Parameter(
                KindConstant(
                        source,
                        Doka.Graph.EdgeKind.Undirected)
                    .Value,
                property.ClrType));

        var invalid = Expression.Constant((EdgeKind)(-1));

        // WHY: A Host string/number is not an enum cast. Keep both comparisons on the native
        // column, and preserve invalid/ambiguous kinds for the shared structural-rule rejection.
        return Expression.Condition(
            directed,
            Expression.Condition(undirected, invalid, Expression.Constant(Doka.Graph.EdgeKind.Directed)),
            Expression.Condition(undirected, Expression.Constant(Doka.Graph.EdgeKind.Undirected), invalid));
    }

    internal static NewArrayExpression Locator(
        Expression row,
        IReadOnlyList<IProperty> properties
    ) => Expression.NewArrayInit(
        typeof(object),
        properties.Select(property =>
            Expression.Convert(Property(row, property), typeof(object))));

    /// <summary>
    /// Reduces reference/key member paths to their declared component expressions before EF translation.
    /// </summary>
    internal static Expression ReferencePredicate(
        LambdaExpression predicate,
        Type referenceType,
        IReadOnlyDictionary<string, Expression> members
    ) => new ReferenceMembers(predicate.Parameters[0], referenceType, members).Visit(predicate.Body);

    [UsedImplicitly]
    private static Expression Capture<T>(
        object? value
    )
    {
        var parameter = (T?)value;
        Expression<Func<T?>> capture = () => parameter;

        // WHY: A new compiler-generated closure belongs to this parameter position, even
        // when another position has the same value. Only the typed factory is cached.
        return capture.Body;
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private sealed class KeyParts
    {
        internal KeyParts(
            GraphKeyDescriptor key
        )
        {
            var value = Expression.Parameter(typeof(object), "key");
            var typed = Expression.Convert(value, key.CanonicalType);
            var body = key.Split is { } split
                ? Apply(split, typed)
                : Expression.NewArrayInit(typeof(object), value);

            Split = Expression
                .Lambda<Func<object, object?[]>>(body, value)
                .Compile();
        }

        internal Func<object, object?[]> Split { get; }
    }

    private sealed class KeyComposer
    {
        // WHY: Composition owns its weak cache separately. Split-only read paths retain their
        // existing allocations and do not compile a canonical constructor they never consume.
        internal static readonly ConditionalWeakTable<GraphKeyDescriptor, KeyComposer> Cache = new();

        internal KeyComposer(
            GraphKeyDescriptor key
        )
        {
            var compose = key.Compose
                ?? throw Invariant("A composite canonical key has no qualified constructor.");

            var values = Expression.Parameter(typeof(object[]), "components");
            var body = Apply(compose, values);
            Compose = Expression
                .Lambda<Func<object?[], object>>(Expression.Convert(body, typeof(object)), values)
                .Compile();
        }

        internal Func<object?[], object> Compose { get; }
    }

    private sealed class Substitution : ExpressionVisitor
    {
        private readonly Expression _source;
        private readonly Expression _target;

        public Substitution(
            Expression source,
            Expression target
        )
        {
            _source = source;
            _target = target;
        }

        public override Expression? Visit(
            Expression? node
        ) => ReferenceEquals(node, _source)
            ? _target
            : base.Visit(node);
    }

    private sealed class ReferenceMembers : ExpressionVisitor
    {
        private readonly IReadOnlyDictionary<string, Expression> _members;
        private readonly ParameterExpression _parameter;
        private readonly Type _referenceType;

        public ReferenceMembers(
            ParameterExpression parameter,
            Type referenceType,
            IReadOnlyDictionary<string, Expression> members
        )
        {
            _parameter = parameter;
            _referenceType = referenceType;
            _members = members;
        }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            var names = new List<string>();
            Expression? current = node;

            while (current is MemberExpression member)
            {
                names.Add(member.Member.Name);
                current = member.Expression;
            }

            if (ReferenceEquals(current, _parameter)
                && _parameter.Type == _referenceType)
            {
                names.Reverse();
                var path = string.Join(".", names);

                if (_members.TryGetValue(path, out var value))
                {
                    return value;
                }
            }

            return base.VisitMember(node);
        }
    }
}
