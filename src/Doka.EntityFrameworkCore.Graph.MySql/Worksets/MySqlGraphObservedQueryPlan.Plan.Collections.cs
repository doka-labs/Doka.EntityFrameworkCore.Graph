namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphObservedQueryPlan
{
    private sealed partial class Plan
    {
        private sealed class Discovery : ExpressionVisitor
        {
            private readonly Plan _plan;

            public Discovery(
                Plan plan
            )
            {
                _plan = plan;
            }

            public override Expression? Visit(
                Expression? node
            )
            {
                if (node is not null
                    && MySqlGraphObservedRelation.TryQueryRoot(node, out var actual))
                {
                    _plan.Add(actual, node);

                    return node;
                }

                if (node is not null
                    && _plan._external.FirstOrDefault(root =>
                        ReferenceEquals(root.Expression, node)) is not null)
                {
                    if (!_plan._roots.ContainsKey(node))
                    {
                        var root = new Root(node, null);
                        _plan._roots.Add(node, root);
                        _plan._ordered.Add(root);
                    }

                    return node;
                }

                return base.Visit(node);
            }
        }

        private sealed class Rows : ExpressionVisitor
        {
            private readonly Plan _plan;

            public Rows(
                Plan plan
            )
            {
                _plan = plan;
            }

            protected override Expression VisitParameter(
                ParameterExpression node
            ) => ReferenceEquals(node, _plan._base)
                ? _plan.BaseRow
                : node;

            protected override Expression VisitMethodCall(
                MethodCallExpression node
            )
            {
                if (node.Method.DeclaringType == typeof(Queryable)
                    && node.Method.Name == nameof(Queryable.Any)
                    && _plan.ObservedSequence(node.Arguments[0]))
                {
                    return _plan.ReadAggregate(node)
                        .Predicate;
                }

                return base.VisitMethodCall(node);
            }
        }

        private sealed class Root
        {
            public Root(
                Expression expression,
                MySqlGraphObservedRelation? relation
            )
            {
                Expression = expression;
                Relation = relation;
                Flags = [];
                Candidates = [];
            }

            internal Expression Expression { get; }
            internal MySqlGraphObservedRelation? Relation { get; set; }
            internal List<MySqlGraphObservedRelation.QueryRoot> Flags { get; }
            internal List<Expression> Candidates { get; }
        }

        private sealed class CandidateCollector : ExpressionVisitor
        {
            private readonly Plan _plan;

            public CandidateCollector(
                Plan plan
            )
            {
                _plan = plan;
            }

            protected override Expression VisitMethodCall(
                MethodCallExpression node
            )
            {
                if (Aggregate(node)
                    && _plan.ObservedSequence(node.Arguments[0]))
                {
                    var sequence = _plan.ReadAggregate(node);

                    foreach (var root in _plan._ordered.Skip(1))
                    {
                        var used = new MissingRows([_plan._rows[root]]);
                        used.Visit(sequence.Predicate);

                        if (used.Found)
                        {
                            root.Candidates.Add(sequence.Predicate);
                        }
                    }

                    return node;
                }

                return base.VisitMethodCall(node);
            }
        }

        private sealed class AvailableRows : ExpressionVisitor
        {
            private readonly IReadOnlyList<Expression> _unavailable;

            public AvailableRows(
                IReadOnlyList<Expression> unavailable
            )
            {
                _unavailable = unavailable;
            }

            protected override Expression VisitMethodCall(
                MethodCallExpression node
            )
            {
                if (node.Type == typeof(bool))
                {
                    var missing = new MissingRows(_unavailable);
                    missing.Visit(node);

                    if (missing.Found)
                    {
                        return Expression.Constant(true);
                    }
                }

                return base.VisitMethodCall(node);
            }

            protected override Expression VisitBinary(
                BinaryExpression node
            )
            {
                if (node.NodeType is ExpressionType.AndAlso or ExpressionType.OrElse)
                {
                    return base.VisitBinary(node);
                }

                var missing = new MissingRows(_unavailable);
                missing.Visit(node);

                return missing.Found
                    ? Expression.Constant(true)
                    : base.VisitBinary(node);
            }
        }

        private sealed class MissingRows : ExpressionVisitor
        {
            private readonly IReadOnlyList<Expression> _unavailable;

            public MissingRows(
                IReadOnlyList<Expression> unavailable
            )
            {
                _unavailable = unavailable;
            }

            internal bool Found { get; private set; }

            public override Expression? Visit(
                Expression? node
            )
            {
                Found |= _unavailable.Any(item => ReferenceEquals(item, node));

                return base.Visit(node);
            }
        }

        private sealed record Sequence(
            Root Root,
            Expression Predicate,
            Expression Value
        );
    }
}
