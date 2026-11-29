namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Compiles native lexicographic order without allocating component buffers per comparison.</summary>
internal static partial class GraphNodeIndexKeyOrder
{
    /// <summary>Creates a typed comparer only after every mapped native scalar order has been proved.</summary>
    internal static IComparer<TKey> Create<TKey>(
        GraphKeyDescriptor key,
        bool descending,
        GraphNodeIndexNullOrder nullOrder,
        string providerName,
        string? sqliteEncoding = null
    )
    {
        if (key.CanonicalType != typeof(TKey))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The index comparer requires its complete declared canonical key type.");
        }

        var support = Inspect(key, nullOrder, providerName, sqliteEncoding);

        if (support.Status is not GraphSupportStatus.Supported)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                support.Requirements[0].Code);
        }

        return Compile<TKey>(key, descending, nullOrder, Describe(key, providerName, sqliteEncoding), true);
    }

    /// <summary>Orders resolved canonical node identities for stable ties independently of SQL collation.</summary>
    internal static IComparer<TKey> CreateIdentity<TKey>(
        GraphKeyDescriptor key
    )
    {
        if (key.CanonicalType != typeof(TKey))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Canonical identity ordering requires its declared complete key type.");
        }

        var recipe = new GraphNodeIndexOrderComponent[key.Components.Count];

        // WHY: Node aliases are already resolved; this is a deterministic canonical tie order, not native text order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < recipe.Length; index++)
        {
            var component = key.Components[index];
            var type = IsIdentityScalar(component.ClrType)
                ? component.ClrType
                : component.Converter?.ProviderClrType;

            if (type is null
                || !IsIdentityScalar(type))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "NodeIndexCanonicalIdentityOrderUnsupported");
            }

            type = Nullable.GetUnderlyingType(type) ?? type;
            var kind = type switch
            {
                _ when type == typeof(string) => GraphNodeIndexOrderKind.CanonicalText,
                _ when type == typeof(byte[]) => GraphNodeIndexOrderKind.Binary,
                _ when type == typeof(Guid) => GraphNodeIndexOrderKind.CanonicalGuid,
                _ => GraphNodeIndexOrderKind.Scalar,
            };

            recipe[index] = new GraphNodeIndexOrderComponent(kind, GraphSupport.Supported);
        }

        return Compile<TKey>(key, false, GraphNodeIndexNullOrder.Unspecified, recipe, false);
    }

    private static Comparer<TKey> Compile<TKey>(
        GraphKeyDescriptor key,
        bool descending,
        GraphNodeIndexNullOrder nullOrder,
        IReadOnlyList<GraphNodeIndexOrderComponent> recipe,
        bool nativeOrder
    )
    {
        var left = Expression.Parameter(typeof(TKey), "left");
        var right = Expression.Parameter(typeof(TKey), "right");
        var result = Expression.Variable(typeof(int), "result");
        var done = Expression.Label(typeof(int), "done");
        var body = new List<Expression>();

        // WHY: Emit the declared component order once so each comparison short-circuits without leaf arrays.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            var convert = nativeOrder || !IsIdentityScalar(component.ClrType);
            body.Add(
                Expression.Assign(
                    result,
                    CompareComponent(
                        Read(left, component, convert),
                        Read(right, component, convert),
                        recipe[index].Kind,
                        descending,
                        nullOrder)));

            body.Add(
                Expression.IfThen(
                    Expression.NotEqual(result, Expression.Constant(0)),
                    Expression.Return(done, result)));
        }

        body.Add(Expression.Label(done, Expression.Constant(0)));
        Expression comparison = Expression.Block([result], body);

        if (!typeof(TKey).IsValueType
            || Nullable.GetUnderlyingType(typeof(TKey)) is not null)
        {
            comparison = Nulls(left, right, comparison, nullOrder);
        }

        var compiled = Expression
            .Lambda<Comparison<TKey>>(comparison, left, right)
            .Compile();

        return Comparer<TKey>.Create(compiled);
    }

    private static Expression Read(
        Expression key,
        GraphKeyComponentDescriptor component,
        bool convert
    )
    {
        var value = GraphKeyExpressionShape.ReadComponent(key, component.Path);

        if (!convert
            || component.Converter is not { } converter)
        {
            return value;
        }

        var nullable = Nullable.GetUnderlyingType(value.Type);
        var modelValue = nullable is not null
            ? Expression.Property(value, "Value")
            : value;

        var converted = GraphRelationalProjection.Apply(converter.ConvertToProviderExpression, modelValue);

        if (value.Type.IsValueType
            && nullable is null)
        {
            return converted;
        }

        // WHY: EF bypasses value converters for database nulls; preserve that same null path in managed order.
        var providerType = converted.Type.IsValueType && Nullable.GetUnderlyingType(converted.Type) is null
            ? typeof(Nullable<>).MakeGenericType(converted.Type)
            : converted.Type;

        return Expression.Condition(
            Expression.Equal(value, Expression.Constant(null, value.Type)),
            Expression.Constant(null, providerType),
            Expression.Convert(converted, providerType));
    }

    private static BlockExpression CompareComponent(
        Expression left,
        Expression right,
        GraphNodeIndexOrderKind kind,
        bool descending,
        GraphNodeIndexNullOrder nullOrder
    )
    {
        var first = Expression.Variable(left.Type, "first");
        var second = Expression.Variable(right.Type, "second");
        var nullable = Nullable.GetUnderlyingType(left.Type);
        Expression firstValue = nullable is not null
            ? Expression.Property(first, "Value")
            : first;

        Expression secondValue = nullable is not null
            ? Expression.Property(second, "Value")
            : second;

        if (firstValue.Type.IsEnum)
        {
            var underlying = Enum.GetUnderlyingType(firstValue.Type);
            firstValue = Expression.Convert(firstValue, underlying);
            secondValue = Expression.Convert(secondValue, underlying);
        }

        var methodName = kind switch
        {
            GraphNodeIndexOrderKind.Binary => nameof(Binary),
            GraphNodeIndexOrderKind.SqlServerBinary => nameof(SqlServerBinary),
            GraphNodeIndexOrderKind.CanonicalText => nameof(OrdinalText),
            GraphNodeIndexOrderKind.CanonicalGuid => nameof(CanonicalGuid),
            GraphNodeIndexOrderKind.SqlServerGuid => nameof(SqlServerGuid),
            GraphNodeIndexOrderKind.PostgreSqlFloatingPoint => nameof(PostgreSqlFloatingPoint),
            GraphNodeIndexOrderKind.SqliteBinaryUtf8
                or GraphNodeIndexOrderKind.SqliteBinaryUtf16LittleEndian
                or GraphNodeIndexOrderKind.SqliteBinaryUtf16BigEndian
                or GraphNodeIndexOrderKind.SqliteNoCase
                or GraphNodeIndexOrderKind.SqliteRightTrim => nameof(SqliteText),
            _ => nameof(Scalar),
        };

        var method = typeof(GraphNodeIndexKeyOrder)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Single(candidate => candidate.Name == methodName);

        if (method.IsGenericMethodDefinition)
        {
            method = method.MakeGenericMethod(firstValue.Type);
        }

        Expression scalar = methodName is nameof(SqliteText)
            ? Expression.Call(method, firstValue, secondValue, Expression.Constant(kind))
            : Expression.Call(method, firstValue, secondValue);

        // WHY: Swap arguments instead of negating a comparer result, which may legally be int.MinValue.
        if (descending)
        {
            scalar = methodName is nameof(SqliteText)
                ? Expression.Call(method, secondValue, firstValue, Expression.Constant(kind))
                : Expression.Call(method, secondValue, firstValue);
        }

        if (!left.Type.IsValueType
            || nullable is not null)
        {
            scalar = Nulls(first, second, scalar, nullOrder);
        }

        return Expression.Block(
            [first, second],
            Expression.Assign(first, left),
            Expression.Assign(second, right),
            scalar);
    }

    private static ConditionalExpression Nulls(
        Expression left,
        Expression right,
        Expression comparison,
        GraphNodeIndexNullOrder nullOrder
    )
    {
        var leftNull = Expression.Equal(left, Expression.Constant(null, left.Type));
        var rightNull = Expression.Equal(right, Expression.Constant(null, right.Type));
        var nullResult = nullOrder is GraphNodeIndexNullOrder.First
            ? -1
            : 1;

        if (nullOrder is GraphNodeIndexNullOrder.Unspecified)
        {
            return Expression.Condition(
                Expression.OrElse(leftNull, rightNull),
                Expression.Throw(
                    Expression.New(
                        typeof(GraphQueryException)
                            .GetConstructor([typeof(GraphQueryFailureReason), typeof(string)])!,
                        Expression.Constant(GraphQueryFailureReason.InvalidRequest),
                        Expression.Constant("An index key has no declared null order.")),
                    typeof(int)),
                comparison);
        }

        // WHY: Explicit null placement stays independent of direction, matching SQL NULLS FIRST/LAST semantics.
        return Expression.Condition(
            leftNull,
            Expression.Condition(rightNull, Expression.Constant(0), Expression.Constant(nullResult)),
            Expression.Condition(rightNull, Expression.Constant(-nullResult), comparison));
    }
}
