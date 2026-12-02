namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphQueryRelation
{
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
