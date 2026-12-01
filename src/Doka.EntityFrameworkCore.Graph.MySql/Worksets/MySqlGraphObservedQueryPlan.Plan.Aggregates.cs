namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphObservedQueryPlan
{
    private sealed partial class Plan
    {
        private MethodCallExpression Count(
            Sequence sequence
        )
        {
            if (sequence.Root.Relation is not { } relation)
            {
                throw Invalid("A physical observed count requires its actual immutable sequence owner.");
            }

            var carrier = (IEntityType)relation.Layout.Fields[0].Carrier.DeclaringType;
            var ordinal = MySqlGraphProjection.Property(_rows[sequence.Root], carrier.FindProperty("Sequence")!);
            var filtered = Expression.Call(
                typeof(Enumerable),
                nameof(Enumerable.Where),
                [_flat.Type],
                Group,
                Expression.Lambda(sequence.Predicate, _flat));

            var selected = Expression.Call(
                typeof(Enumerable),
                nameof(Enumerable.Select),
                [_flat.Type, typeof(long)],
                filtered,
                Expression.Lambda(ordinal, _flat));

            var distinct = Expression.Call(typeof(Enumerable), nameof(Enumerable.Distinct), [typeof(long)], selected);

            return Expression.Call(typeof(Enumerable), nameof(Enumerable.LongCount), [typeof(long)], distinct);
        }

        private BinaryExpression Any(
            Sequence sequence
        ) => sequence.Root.Relation is not null
            ? Expression.GreaterThan(Count(sequence), Expression.Constant(0L))
            : Expression.GreaterThan(
                Expression.Call(
                    typeof(Enumerable),
                    nameof(Enumerable.LongCount),
                    [_flat.Type],
                    Group,
                    Expression.Lambda(sequence.Predicate, _flat)),
                Expression.Constant(0L));

        private static bool Aggregate(
            MethodCallExpression call
        ) => call.Method.DeclaringType == typeof(Queryable)
            && call.Method.Name is nameof(Queryable.Any) or nameof(Queryable.LongCount) or nameof(Queryable.Single);

        private Sequence ReadAggregate(
            MethodCallExpression call
        )
        {
            var sequence = ReadSequence(call.Arguments[0]);

            if (call.Arguments.Count == 2)
            {
                sequence = sequence with
                {
                    Predicate = Expression.AndAlso(
                        sequence.Predicate,
                        new Rows(this).Visit(Apply(Lambda(call.Arguments[1]), sequence.Value))),
                };
            }

            return sequence;
        }

        private sealed class Aggregates : ExpressionVisitor
        {
            private readonly Plan _plan;

            public Aggregates(
                Plan plan
            )
            {
                _plan = plan;
            }

            public override Expression? Visit(
                Expression? node
            ) => ReferenceEquals(node, _plan._identity)
                ? _plan.Key
                : base.Visit(node);

            protected override Expression VisitParameter(
                ParameterExpression node
            ) => true switch
            {
                _ when ReferenceEquals(node, _plan._base) && _plan.Key.Type == node.Type => _plan.Key,
                _ => true switch
                {
                    _ when ReferenceEquals(node, _plan._base) => throw Invalid(
                        "An observed aggregate cannot materialize its original Host owner."),
                    _ => node,
                },
            };

            protected override Expression VisitMember(
                MemberExpression node
            ) => ReferenceEquals(
                node.Expression,
                _plan._base)
                ? OwnerScalar(node)
                : base.VisitMember(node);

            protected override Expression VisitMethodCall(
                MethodCallExpression node
            )
            {
                if (node.Method.DeclaringType == typeof(EF)
                    && node.Method.Name == nameof(EF.Property)
                    && ReferenceEquals(node.Arguments[0], _plan._base)
                    && _plan.Key.Type != _plan._base.Type)
                {
                    return OwnerScalar(node);
                }

                if (!Aggregate(node)
                    || !_plan.ObservedSequence(node.Arguments[0]))
                {
                    return base.VisitMethodCall(node);
                }

                var sequence = _plan.ReadAggregate(node);

                if (node.Method.Name == nameof(Queryable.Single))
                {
                    var filtered = Expression.Call(
                        typeof(Enumerable),
                        nameof(Enumerable.Where),
                        [_plan._flat.Type],
                        _plan.Group,
                        Expression.Lambda(sequence.Predicate, _plan._flat));

                    var selected = Expression.Call(
                        typeof(Enumerable),
                        nameof(Enumerable.Select),
                        [_plan._flat.Type, sequence.Value.Type],
                        filtered,
                        Expression.Lambda(sequence.Value, _plan._flat));

                    // WHY: The surrounding unique physical count gates this scalar; MIN only transports
                    // that sole native value through duplicate rows introduced by the other endpoint.
                    return Expression.Call(typeof(Enumerable), nameof(Enumerable.Min), [sequence.Value.Type], selected);
                }

                return node.Method.Name == nameof(Queryable.Any)
                    ? _plan.Any(sequence)
                    : _plan.Count(sequence);
            }

            private Expression OwnerScalar(
                Expression expression
            )
            {
                if (_plan.Key.Type == _plan._base.Type)
                {
                    return Replace(expression, _plan._base, _plan.Key);
                }

                var value = Replace(expression, _plan._base, _plan.BaseRow);
                var selected = Expression.Call(
                    typeof(Enumerable),
                    nameof(Enumerable.Select),
                    [_plan._flat.Type, value.Type],
                    _plan.Group,
                    Expression.Lambda(value, _plan._flat));

                return Expression.Call(typeof(Enumerable), nameof(Enumerable.Min), [value.Type], selected);
            }
        }
    }
}
