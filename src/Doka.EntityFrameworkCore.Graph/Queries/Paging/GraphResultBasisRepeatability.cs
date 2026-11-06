namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Proves repeatable native scalar evaluation for the bounded Host-row copy candidate.</summary>
/// <remarks>Operates on the translated tree, including expanded EF filters; it never parses SQL text.</remarks>
internal static class GraphResultBasisRepeatability
{
    internal static (bool StableValues, bool RepeatableSelection) Inspect(
        SelectExpression query
    )
    {
        var visitor = new Visitor();
        visitor.Visit(query);

        return (visitor.StableValues, visitor.Repeatable);
    }

    /// <summary>Declines unproved off-page projections, predicates, orders and nested selections.</summary>
    internal static bool TotalEvaluation(
        SelectExpression query
    )
    {
        var visitor = new TotalityVisitor();
        visitor.Visit(query);

        return visitor.Proved;
    }

    private sealed class TotalityVisitor : ExpressionVisitor
    {
        internal bool Proved { get; private set; } = true;

        private static bool AtMostOne(
            SelectExpression select
        ) => (select.Limit is SqlConstantExpression
                {
                    Value: int limit,
                }
                && limit is >= 0 and <= 1)
            || (select.Limit is SqlConstantExpression { Value: long longLimit } && longLimit is >= 0 and <= 1)
            || (select.GroupBy.Count == 0
                && select.Projection.Any(projection =>
                    projection.Expression is SqlFunctionExpression { IsBuiltIn: true } function
                    && function.Name.ToUpperInvariant() is "COUNT" or "MIN" or "MAX"));

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (node is SqlExpression scalar
                && scalar is not (ColumnExpression
                    or SqlConstantExpression
                    or SqlParameterExpression
                    or CollateExpression
                    or CaseExpression
                    or InExpression
                    or ExistsExpression
                    or DistinctExpression
                    or RowValueExpression))
            {
                var safe = scalar switch
                {
                    SqlUnaryExpression unary => unary.OperatorType is ExpressionType.Not
                        or ExpressionType.Equal
                        or ExpressionType.NotEqual,
                    SqlBinaryExpression binary => binary.OperatorType is ExpressionType.Equal
                        or ExpressionType.NotEqual
                        or ExpressionType.GreaterThan
                        or ExpressionType.GreaterThanOrEqual
                        or ExpressionType.LessThan
                        or ExpressionType.LessThanOrEqual
                        or ExpressionType.AndAlso
                        or ExpressionType.OrElse,
                    SqlFunctionExpression function => function.IsBuiltIn
                        && function.Schema is null
                        && function.Instance is null
                        && function.Name.ToUpperInvariant() is "MIN"
                            or "MAX"
                            or "COUNT"
                            or "COALESCE"
                            or "IFNULL",
                    ScalarSubqueryExpression subquery => AtMostOne(subquery.Subquery),
                    SqlFragmentExpression fragment => fragment.Sql == "*",
                    _ => false,
                };

                if (!safe)
                {
                    // WHY: Full copying can reach a division/overflow/domain error beyond the
                    // requested page, even when the expression is deterministic and the view is stable.
                    Proved = false;

                    return node;
                }
            }

            return Proved
                ? base.VisitExtension(node)
                : node;
        }
    }

    private sealed class Visitor : ExpressionVisitor
    {
        internal bool Repeatable { get; private set; } = true;
        internal bool StableValues { get; private set; } = true;

        protected override Expression VisitExtension(
            Expression node
        )
        {
            if (!StableValues)
            {
                return node;
            }

            if (node is SelectExpression { Limit: not null }
                or SelectExpression { Offset: not null }
                or RowNumberExpression)
            {
                // WHY: Repeating a bounded subquery requires a separate complete tie-order proof.
                // The final result identity alone does not prove which inner rows LIMIT selected.
                Repeatable = false;
            }

            if (node is SqlFunctionExpression function
                && (!function.IsBuiltIn
                    || function.Schema is not null
                    || function.Instance is not null
                    || !KnownFunction(function.Name)))
            {
                Repeatable = false;
                StableValues = false;

                return node;
            }

            if (node is SqlFragmentExpression fragment
                && fragment.Sql != "*")
            {
                Repeatable = false;
                StableValues = false;

                return node;
            }

            if (node is TableValuedFunctionExpression
                || node is SqlExpression
                    and not (SqlBinaryExpression
                    or SqlConstantExpression
                    or SqlParameterExpression
                    or SqlUnaryExpression
                    or SqlFunctionExpression
                    or SqlFragmentExpression
                    or ColumnExpression
                    or CaseExpression
                    or CollateExpression
                    or LikeExpression
                    or InExpression
                    or ExistsExpression
                    or ScalarSubqueryExpression
                    or DistinctExpression
                    or RowNumberExpression
                    or RowValueExpression))
            {
                Repeatable = false;
                StableValues = false;

                return node;
            }

            // WHY: Opaque SQL roots have already been restricted to exact owned graph producers by
            // PrepareResultQueryAsync. Their published rows are immutable for this logical terminal.
            return base.VisitExtension(node);
        }

        private static bool KnownFunction(
            string name
        ) => name.ToUpperInvariant() is
            "ABS"
            or "CEILING"
            or "CEIL"
            or "FLOOR"
            or "ROUND"
            or "SIGN"
            or "POWER"
            or "POW"
            or "SQRT"
            or "LOWER"
            or "UPPER"
            or "TRIM"
            or "LTRIM"
            or "RTRIM"
            or "SUBSTRING"
            or "SUBSTR"
            or "LEFT"
            or "RIGHT"
            or "REPLACE"
            or "LENGTH"
            or "CHAR_LENGTH"
            or "CHARACTER_LENGTH"
            or "OCTET_LENGTH"
            or "CONCAT"
            or "CONCAT_WS"
            or "COALESCE"
            or "IFNULL"
            or "NULLIF"
            or "IF"
            or "COUNT"
            or "MIN"
            or "MAX";
    }
}
