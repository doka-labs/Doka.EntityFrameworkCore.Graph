namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphQueryRelation
{
    internal const string NativeOutputTag = "doka-graph-native-output-1";

    internal static GraphQueryRelation<TResult> Create<TRaw, TResult>(
        IQueryable<TRaw> query,
        Expression<Func<TRaw, TResult>> selector,
        IReadOnlyList<GraphQueryOrder>? identityOrder = null,
        IReadOnlyList<GraphQueryOrder>? defaultOrder = null,
        bool ascendingNullsFirst = true
    ) => new Relation<TRaw, TResult>(
        query,
        selector,
        identityOrder ?? [],
        defaultOrder ?? identityOrder ?? [],
        ascendingNullsFirst: ascendingNullsFirst);

    internal static GraphQueryRelation<T> Host<T>(
        IQueryable<T> source,
        bool ascendingNullsFirst = true
    )
    {
        if (source.Expression is MethodCallExpression tag
            && tag.Method.DeclaringType == typeof(EntityFrameworkQueryableExtensions)
            && tag.Method.Name is nameof(EntityFrameworkQueryableExtensions.TagWith)
                or nameof(EntityFrameworkQueryableExtensions.TagWithCallSite))
        {
            var input = Host(source.Provider.CreateQuery<T>(tag.Arguments[0]), ascendingNullsFirst);
            var arguments = tag.Arguments.ToArray();
            arguments[0] = input.Raw.Expression;
            var method = tag
                .Method
                .GetGenericMethodDefinition()
                .MakeGenericMethod(input.Raw.ElementType);

            // WHY: Tags change metadata, not the projected row. Retain the source selector so
            // GraphValue and other client constructors are reduced before native scalar translation.
            var tagged = input.Raw.Provider.CreateQuery(Expression.Call(method, arguments));

            return input.WithRaw(tagged);
        }

        if (source.Expression is MethodCallExpression call
            && call.Method.DeclaringType == typeof(Queryable))
        {
            if (call.Method.Name == nameof(Queryable.Select)
                && call.Arguments[1] is UnaryExpression { Operand: LambdaExpression { Parameters.Count: 1 } select })
            {
                var method = typeof(GraphQueryRelation).GetMethod(
                    nameof(HostSelect),
                    BindingFlags.Static | BindingFlags.NonPublic)!.MakeGenericMethod(
                    select.Parameters[0].Type,
                    typeof(T));

                return (GraphQueryRelation<T>)Invoke(
                    method,
                    null,
                    [source.Provider.CreateQuery(call.Arguments[0]), select, ascendingNullsFirst]);
            }

            if (call.Arguments is
                [
                    _, UnaryExpression
                    {
                        Operand: LambdaExpression { Parameters.Count: 1 } lambda,
                    },
                ])
            {
                if (call.Method.Name == nameof(Queryable.Where))
                {
                    var input = source.Provider.CreateQuery<T>(call.Arguments[0]);

                    return Host(input, ascendingNullsFirst)
                        .Where((Expression<Func<T, bool>>)lambda);
                }

                if (call.Method.Name is nameof(Queryable.OrderBy)
                    or nameof(Queryable.OrderByDescending)
                    or nameof(Queryable.ThenBy)
                    or nameof(Queryable.ThenByDescending))
                {
                    var input = source.Provider.CreateQuery<T>(call.Arguments[0]);

                    return Host(input, ascendingNullsFirst)
                        .Order(
                            lambda,
                            call.Method.Name.EndsWith("Descending", StringComparison.Ordinal),
                            call.Method.Name.StartsWith("Then", StringComparison.Ordinal));
                }
            }
        }

        if (source.Expression is MethodCallExpression slice
            && slice.Method.DeclaringType == typeof(Queryable)
            && slice.Method.Name is nameof(Queryable.Skip) or nameof(Queryable.Take)
            && slice.Arguments[1].Type == typeof(int))
        {
            var input = Host(source.Provider.CreateQuery<T>(slice.Arguments[0]), ascendingNullsFirst);
            var expression = Expression.Call(
                typeof(Queryable),
                slice.Method.Name,
                [input.Raw.ElementType],
                input.Raw.Expression,
                slice.Arguments[1]);

            return input.WithRaw(input.Raw.Provider.CreateQuery(expression));
        }

        Expression<Func<T, T>> identity = row => row;

        return Create(
            source,
            identity,
            HostIdentity(source, ascendingNullsFirst),
            ascendingNullsFirst: ascendingNullsFirst);
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private static object Invoke(
        MethodInfo method,
        object? target,
        object?[] arguments
    )
    {
        try
        {
            return method.Invoke(target, arguments)
                ?? throw new InvalidOperationException("A relational composition produced no description.");
        }
        catch (TargetInvocationException failure) when (failure.InnerException is { } primary)
        {
            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    [UsedImplicitly]
    private static GraphQueryRelation<TResult> HostSelect<TSource, TResult>(
        IQueryable source,
        LambdaExpression selector,
        bool ascendingNullsFirst
    ) => Host((IQueryable<TSource>)source, ascendingNullsFirst)
        .Select((Expression<Func<TSource, TResult>>)selector);

    private static GraphQueryOrder[] HostIdentity<T>(
        IQueryable<T> source,
        bool ascendingNullsFirst
    )
    {
        if (!PreservesEntityMultiplicity(source.Expression))
        {
            return [];
        }

        var visitor = new HostRootVisitor(typeof(T));
        visitor.Visit(source.Expression);
        var properties = visitor.EntityType?.FindPrimaryKey()
            ?.Properties;

        if (properties is null)
        {
            return [];
        }

        var parameter = Expression.Parameter(typeof(T), "host");

        return properties
            .Select(property => new GraphQueryOrder(
                Expression.Lambda(
                    Expression.Call(
                        typeof(EF),
                        nameof(EF.Property),
                        [property.ClrType],
                        parameter,
                        Expression.Constant(property.Name)),
                    parameter),
                false,
                ascendingNullsFirst,
                property.GetRelationalTypeMapping()
                    .Converter))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static ValueConverter? FindOrderConverter(
        Expression key,
        Expression source
    )
    {
        var modelType = Nullable.GetUnderlyingType(key.Type) ?? key.Type;

        while (key is UnaryExpression { NodeType: ExpressionType.Convert } converted
            && (Nullable.GetUnderlyingType(converted.Operand.Type) ?? converted.Operand.Type) == modelType)
        {
            key = converted.Operand;
        }

        var (propertyName, entityType) = key switch
        {
            MethodCallExpression { Method.Name: nameof(EF.Property), Arguments.Count: 2 } call
                when call.Method.DeclaringType == typeof(EF)
                && call.Arguments[1] is ConstantExpression { Value: string name }
                => (name, call.Arguments[0].Type),
            MemberExpression { Expression: { } entity } member => (member.Member.Name, entity.Type),
            _ => (null, null),
        };

        if (propertyName is null
            || entityType is null)
        {
            return null;
        }

        var roots = new HostRootVisitor(entityType);
        roots.Visit(source);
        var converter = roots
            .EntityType
            ?.FindProperty(propertyName)
            ?.GetRelationalTypeMapping()
            .Converter;

        return converter?.ModelClrType == modelType
            ? converter
            : null;
    }

    private static bool PreservesEntityMultiplicity(
        Expression expression
    )
    {
        if (expression is EntityQueryRootExpression root)
        {
            return root.GetType() == typeof(EntityQueryRootExpression);
        }

        if (expression is not MethodCallExpression call
            || call.Arguments.Count == 0)
        {
            return false;
        }

        var safe = (call.Method.DeclaringType == typeof(Queryable)
                && call.Method.Name is nameof(Queryable.Where)
                    or nameof(Queryable.OrderBy)
                    or nameof(Queryable.OrderByDescending)
                    or nameof(Queryable.ThenBy)
                    or nameof(Queryable.ThenByDescending)
                    or nameof(Queryable.Skip)
                    or nameof(Queryable.Take)
                    or nameof(Queryable.Distinct))
            || (call.Method.DeclaringType == typeof(EntityFrameworkQueryableExtensions)
                && call.Method.Name is nameof(EntityFrameworkQueryableExtensions.AsNoTracking)
                    or nameof(EntityFrameworkQueryableExtensions.AsTracking)
                    or nameof(EntityFrameworkQueryableExtensions.AsNoTrackingWithIdentityResolution)
                    or nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters)
                    or nameof(EntityFrameworkQueryableExtensions.TagWith)
                    or nameof(EntityFrameworkQueryableExtensions.TagWithCallSite));

        return safe && PreservesEntityMultiplicity(call.Arguments[0]);
    }

    internal static IQueryable ApplyOrder(
        IQueryable query,
        IReadOnlyList<GraphQueryOrder> order
    )
    {
        for (var index = 0; index < order.Count; index++)
        {
            var term = order[index];
            var method = true switch
            {
                _ when index == 0 => true switch
                {
                    _ when term.Descending => nameof(Queryable.OrderByDescending),
                    _ => nameof(Queryable.OrderBy),
                },
                _ when term.Descending => nameof(Queryable.ThenByDescending),
                _ => nameof(Queryable.ThenBy),
            };

            query = query.Provider.CreateQuery(
                Expression.Call(
                    typeof(Queryable),
                    method,
                    [query.ElementType, term.Key.ReturnType],
                    query.Expression,
                    Expression.Quote(term.Key)));
        }

        return query;
    }

    private sealed class HostRootVisitor : ExpressionVisitor
    {
        private readonly Type _itemType;

        internal HostRootVisitor(
            Type itemType
        )
        {
            _itemType = itemType;
        }

        internal IEntityType? EntityType { get; private set; }

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (node is EntityQueryRootExpression root
                && root.EntityType.ClrType == _itemType)
            {
                EntityType ??= root.EntityType;
            }

            return base.VisitExtension(node);
        }
    }
}
