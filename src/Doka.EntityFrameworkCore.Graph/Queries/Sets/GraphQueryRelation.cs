namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphQueryOrder(
    LambdaExpression Key,
    bool Descending,
    bool AscendingNullsFirst = true,
    ValueConverter? PositionConverter = null
);

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record GraphQueryPageRow<T>(
    T Item,
    object?[] Keys
);

/// <summary>Keeps hidden native identity/order columns alongside an explicitly selected output shape.</summary>
internal abstract class GraphQueryRelation<TResult>
{
    internal abstract IQueryable Raw { get; }
    internal abstract bool HasStableIdentity { get; }
    internal virtual bool AscendingNullsFirst => true;
    internal abstract LambdaExpression Selector { get; }
    internal abstract IReadOnlyList<GraphQueryOrder> RawOrder { get; }
    internal abstract IReadOnlyList<GraphQueryOrder> IdentityOrder { get; }
    internal abstract IQueryable<TResult> Query { get; }

    internal abstract GraphQueryRelation<TResult> WithRaw(
        IQueryable raw,
        IReadOnlyList<GraphQueryOrder>? order = null
    );

    internal abstract GraphQueryRelation<TResult> Where(
        Expression<Func<TResult, bool>> predicate
    );

    internal abstract GraphQueryRelation<T> Select<T>(
        Expression<Func<TResult, T>> selector
    );

    internal abstract GraphQueryRelation<TResult> Order(
        LambdaExpression key,
        bool descending,
        bool append
    );

    internal abstract GraphQueryRelation<T> Join<TInner, TKey, T>(
        IQueryable<TInner> source,
        Expression<Func<TResult, TKey>> outerKey,
        Expression<Func<TInner, TKey>> innerKey,
        Expression<Func<TResult, TInner, T>> selector
    );

    internal abstract GraphQueryRelation<TResult> WhereExists<T>(
        GraphQueryRelation<T> inner,
        Expression<Func<TResult, T, bool>> predicate
    );

    internal abstract Expression Exists(
        Expression outer,
        ParameterExpression outerParameter,
        LambdaExpression predicate
    );

    internal abstract IAsyncEnumerable<GraphQueryPageRow<TResult>> ReadPageRowsAsync(
        IQueryable raw,
        IReadOnlyList<GraphQueryOrder> order,
        CancellationToken cancellationToken
    );
}

internal static class GraphQueryRelation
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

    private sealed class Relation<TRaw, TResult> : GraphQueryRelation<TResult>
    {
        private readonly bool _hasExplicitOrder;
        private readonly IQueryable<TRaw> _raw;
        private readonly Expression<Func<TRaw, TResult>> _selector;

        internal Relation(
            IQueryable<TRaw> raw,
            Expression<Func<TRaw, TResult>> selector,
            IReadOnlyList<GraphQueryOrder> identityOrder,
            IReadOnlyList<GraphQueryOrder> customOrder,
            bool? stableIdentity = null,
            bool hasExplicitOrder = false,
            bool ascendingNullsFirst = true
        )
        {
            _raw = raw;
            _selector = selector;
            IdentityOrder = identityOrder;
            RawOrder = customOrder;
            HasStableIdentity = stableIdentity ?? identityOrder.Count > 0;
            _hasExplicitOrder = hasExplicitOrder;
            AscendingNullsFirst = ascendingNullsFirst;
        }

        internal override IQueryable Raw => _raw;
        internal override bool HasStableIdentity { get; }

        internal override bool AscendingNullsFirst { get; }

        internal override LambdaExpression Selector => _selector;
        internal override IReadOnlyList<GraphQueryOrder> RawOrder { get; }

        internal override IReadOnlyList<GraphQueryOrder> IdentityOrder { get; }

        internal override IQueryable<TResult> Query => ((IQueryable<TRaw>)ApplyOrder(_raw, RawOrder))
            .Select(_selector)
            .TagWith(NativeOutputTag);

        internal override GraphQueryRelation<TResult> WithRaw(
            IQueryable raw,
            IReadOnlyList<GraphQueryOrder>? order = null
        ) => new Relation<TRaw, TResult>(
            (IQueryable<TRaw>)raw,
            _selector,
            IdentityOrder,
            order ?? RawOrder,
            HasStableIdentity,
            _hasExplicitOrder,
            AscendingNullsFirst);

        internal override GraphQueryRelation<TResult> Where(
            Expression<Func<TResult, bool>> predicate
        )
        {
            var body = GraphQueryExpression.Replace(predicate.Body, predicate.Parameters[0], _selector.Body);
            var filter = Expression.Lambda<Func<TRaw, bool>>(body, _selector.Parameters);

            return WithRaw(_raw.Where(filter));
        }

        internal override GraphQueryRelation<T> Select<T>(
            Expression<Func<TResult, T>> selector
        )
        {
            var body = GraphQueryExpression.Replace(selector.Body, selector.Parameters[0], _selector.Body);

            return new Relation<TRaw, T>(
                _raw,
                Expression.Lambda<Func<TRaw, T>>(body, _selector.Parameters),
                IdentityOrder,
                RawOrder,
                HasStableIdentity,
                _hasExplicitOrder,
                AscendingNullsFirst);
        }

        internal override GraphQueryRelation<TResult> Order(
            LambdaExpression key,
            bool descending,
            bool append
        )
        {
            var body = GraphQueryExpression.Replace(key.Body, key.Parameters[0], _selector.Body);
            var keyExpression = Expression.Lambda(body, _selector.Parameters);
            var matching = IdentityOrder
                .Concat(RawOrder)
                .FirstOrDefault(term =>
                    ExpressionEqualityComparer.Instance.Equals(
                        GraphQueryExpression.Replace(term.Key.Body, term.Key.Parameters[0], _selector.Parameters[0]),
                        body));

            var converter = matching?.PositionConverter ?? FindOrderConverter(body, _raw.Expression);
            var term = new GraphQueryOrder(
                keyExpression,
                descending,
                matching?.AscendingNullsFirst ?? AscendingNullsFirst,
                converter);

            var customCount = Math.Max(0, RawOrder.Count - IdentityOrder.Count);
            var order = append
                ? RawOrder
                    .Take(customCount)
                    .Append(term)
                    .Concat(IdentityOrder)
                    .ToArray()
                : new[] { term }
                    .Concat(IdentityOrder)
                    .ToArray();

            return new Relation<TRaw, TResult>(
                (IQueryable<TRaw>)ApplyOrder(_raw, order),
                _selector,
                IdentityOrder,
                order,
                HasStableIdentity,
                true,
                AscendingNullsFirst);
        }

        internal override GraphQueryRelation<T> Join<TInner, TKey, T>(
            IQueryable<TInner> source,
            Expression<Func<TResult, TKey>> outerKey,
            Expression<Func<TInner, TKey>> innerKey,
            Expression<Func<TResult, TInner, T>> selector
        )
        {
            var inner = Host(source, AscendingNullsFirst);
            var method = typeof(Relation<TRaw, TResult>).GetMethod(
                nameof(JoinTyped),
                BindingFlags.Instance | BindingFlags.NonPublic)!.MakeGenericMethod(
                inner.Raw.ElementType,
                typeof(TInner),
                typeof(TKey),
                typeof(T));

            return (GraphQueryRelation<T>)Invoke(method, this, [inner, outerKey, innerKey, selector]);
        }

        [UsedImplicitly]
        private GraphQueryRelation<T> JoinTyped<TInnerRaw, TInner, TKey, T>(
            GraphQueryRelation<TInner> inner,
            Expression<Func<TResult, TKey>> outerKey,
            Expression<Func<TInner, TKey>> innerKey,
            Expression<Func<TResult, TInner, T>> selector
        )
        {
            var outer = Expression.Lambda<Func<TRaw, TKey>>(
                GraphQueryExpression.Replace(outerKey.Body, outerKey.Parameters[0], _selector.Body),
                _selector.Parameters);

            var innerNativeKey = Expression.Lambda<Func<TInnerRaw, TKey>>(
                GraphQueryExpression.Replace(innerKey.Body, innerKey.Parameters[0], inner.Selector.Body),
                inner.Selector.Parameters);

            Expression<Func<TRaw, TInnerRaw, GraphQueryJoinRow<TRaw, TInnerRaw>>> pair =
                (row, innerRaw) => new GraphQueryJoinRow<TRaw, TInnerRaw>
                {
                    Outer = row,
                    Inner = innerRaw,
                };

            var parameter = Expression.Parameter(typeof(GraphQueryJoinRow<TRaw, TInnerRaw>), "join");
            var leftKey = GraphQueryExpression.Replace(
                outer.Body,
                outer.Parameters[0],
                Expression.Property(parameter, nameof(GraphQueryJoinRow<,>.Outer)));

            var rightKey = GraphQueryExpression.Replace(
                innerNativeKey.Body,
                innerNativeKey.Parameters[0],
                Expression.Property(parameter, nameof(GraphQueryJoinRow<,>.Inner)));

            IQueryable<GraphQueryJoinRow<TRaw, TInnerRaw>> joined;

            if (ConstructedKeyPredicate(leftKey, rightKey) is { } predicate)
            {
                // WHY: EF may box reference constructor keys before its composite-join recognition.
                // Keep every declared coordinate as an ordinary native scalar comparison instead.
                var collection = Expression.Lambda<Func<TRaw, IEnumerable<TInnerRaw>>>(
                    inner.Raw.Expression,
                    outer.Parameters);

                joined = _raw
                    .SelectMany(collection, pair)
                    .Where(Expression.Lambda<Func<GraphQueryJoinRow<TRaw, TInnerRaw>, bool>>(predicate, parameter));
            }
            else
            {
                joined = _raw.Join((IQueryable<TInnerRaw>)inner.Raw, outer, innerNativeKey, pair);
            }

            var outerBody = GraphQueryExpression.Replace(
                _selector.Body,
                _selector.Parameters[0],
                Expression.Property(parameter, nameof(GraphQueryJoinRow<,>.Outer)));

            var innerBody = GraphQueryExpression.Replace(
                inner.Selector.Body,
                inner.Selector.Parameters[0],
                Expression.Property(parameter, nameof(GraphQueryJoinRow<,>.Inner)));

            var body = GraphQueryExpression.Replace(selector.Body, selector.Parameters[0], outerBody);
            body = GraphQueryExpression.Replace(body, selector.Parameters[1], innerBody);
            var innerIdentities = inner
                .IdentityOrder
                .Select(term => term with
                {
                    Key = Expression.Lambda(
                        GraphQueryExpression.Replace(
                            term.Key.Body,
                            term.Key.Parameters[0],
                            Expression.Property(parameter, nameof(GraphQueryJoinRow<,>.Inner))),
                        parameter),
                })
                .ToArray();

            var identities = Rebase(IdentityOrder, parameter)
                .Concat(innerIdentities)
                .ToArray();

            var ordering = Rebase(RawOrder, parameter)
                .Concat(innerIdentities)
                .ToArray();

            return new Relation<GraphQueryJoinRow<TRaw, TInnerRaw>, T>(
                _hasExplicitOrder
                    ? (IQueryable<GraphQueryJoinRow<TRaw, TInnerRaw>>)ApplyOrder(joined, ordering)
                    : joined,
                Expression.Lambda<Func<GraphQueryJoinRow<TRaw, TInnerRaw>, T>>(body, parameter),
                identities,
                ordering,
                HasStableIdentity && inner.HasStableIdentity,
                _hasExplicitOrder,
                AscendingNullsFirst);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private static Expression? ConstructedKeyPredicate(
            Expression left,
            Expression right
        )
        {
            while (left is UnaryExpression { NodeType: ExpressionType.Convert, Method: null } leftConversion
                && leftConversion.Type == typeof(object))
            {
                left = leftConversion.Operand;
            }

            while (right is UnaryExpression { NodeType: ExpressionType.Convert, Method: null } rightConversion
                && rightConversion.Type == typeof(object))
            {
                right = rightConversion.Operand;
            }

            if (left is not NewExpression first
                || right is not NewExpression second
                || first.Constructor != second.Constructor
                || first.Arguments.Count == 0
                || first.Arguments.Count != second.Arguments.Count)
            {
                return null;
            }

            Expression? predicate = null;

            // WHY: Fold paired constructor arguments into the key predicate in their original positional order.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < first.Arguments.Count; index++)
            {
                var comparison = ConstructedKeyPredicate(first.Arguments[index], second.Arguments[index])
                    ?? Expression.Equal(first.Arguments[index], second.Arguments[index]);

                predicate = predicate is null
                    ? comparison
                    : Expression.AndAlso(predicate, comparison);
            }

            return predicate;
        }

        private static GraphQueryOrder[] Rebase(
            IReadOnlyList<GraphQueryOrder> terms,
            ParameterExpression parameter
        ) => terms
            .Select(term => term with
            {
                Key = Expression.Lambda(
                    GraphQueryExpression.Replace(
                        term.Key.Body,
                        term.Key.Parameters[0],
                        Expression.Property(parameter, nameof(GraphQueryJoinRow<,>.Outer))),
                    parameter),
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        internal override GraphQueryRelation<TResult> WhereExists<T>(
            GraphQueryRelation<T> inner,
            Expression<Func<TResult, T, bool>> predicate
        )
        {
            var body = inner.Exists(_selector.Body, predicate.Parameters[0], predicate);

            return WithRaw(_raw.Where(Expression.Lambda<Func<TRaw, bool>>(body, _selector.Parameters)));
        }

        internal override Expression Exists(
            Expression outer,
            ParameterExpression outerParameter,
            LambdaExpression predicate
        )
        {
            var body = GraphQueryExpression.Replace(predicate.Body, outerParameter, outer);
            body = GraphQueryExpression.Replace(body, predicate.Parameters[1], _selector.Body);
            var filter = Expression.Lambda<Func<TRaw, bool>>(body, _selector.Parameters);

            return Expression.Call(
                typeof(Queryable),
                nameof(Queryable.Any),
                [typeof(TRaw)],
                _raw.Expression,
                Expression.Quote(filter));
        }

        internal override async IAsyncEnumerable<GraphQueryPageRow<TResult>> ReadPageRowsAsync(
            IQueryable raw,
            IReadOnlyList<GraphQueryOrder> order,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            var parameter = _selector.Parameters[0];
            var keys = Expression.NewArrayInit(
                typeof(object),
                order.Select(term =>
                    Expression.Convert(
                        GraphQueryExpression.Replace(term.Key.Body, term.Key.Parameters[0], parameter),
                        typeof(object))));

            var row = Expression.New(
                typeof(GraphQueryPageRow<TResult>)
                    .GetConstructors()[0],
                _selector.Body,
                keys);

            var projection = Expression.Lambda<Func<TRaw, GraphQueryPageRow<TResult>>>(row, parameter);

            await foreach (var value in ((IQueryable<TRaw>)raw)
                .Select(projection)
                .TagWith(NativeOutputTag)
                .AsAsyncEnumerable()
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                yield return value;
            }
        }
    }
}

internal sealed class GraphQueryJoinRow<TOuter, TInner>
{
    [UsedImplicitly]
    public TOuter Outer { get; init; } = default!;

    [UsedImplicitly]
    public TInner Inner { get; init; } = default!;
}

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
