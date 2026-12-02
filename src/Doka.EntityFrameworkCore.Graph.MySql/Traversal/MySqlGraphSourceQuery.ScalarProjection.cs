namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphSourceQuery
{
    /// <summary>Preserves typed native scalars and per-row construction of structured declaration values.</summary>
    internal sealed class ScalarProjection : ExpressionVisitor
    {
        private readonly ITypeMappingSource _mappings;
        private readonly Expression _ordinal;

        public ScalarProjection(
            Expression ordinal,
            ITypeMappingSource mappings
        )
        {
            _ordinal = ordinal;
            _mappings = mappings;
        }

        internal Expression Shape(
            Expression value
        ) => PerRow(Visit(value));

        protected override Expression VisitNew(
            NewExpression node
        )
        {
            if (!ClientStructure(node.Type))
            {
                return base.VisitNew(node);
            }

            var arguments = new Expression[node.Arguments.Count];

            for (var index = 0; index < arguments.Length; index++)
            {
                arguments[index] = PerRow(Visit(node.Arguments[index]));
            }

            return node.Update(arguments);
        }

        protected override Expression VisitConditional(
            ConditionalExpression node
        )
        {
            if (!ClientStructure(node.Type))
            {
                return base.VisitConditional(node);
            }

            // WHY: A TIME literal inside SQL CASE is a string-valued result and can discard
            // sub-microsecond ticks. Typed client branches keep constants exact while mapped
            // property branches still materialize through their actual native scalar mapping.
            return node.Update(Visit(node.Test), PerRow(Visit(node.IfTrue)), PerRow(Visit(node.IfFalse)));
        }

        protected override Expression VisitUnary(
            UnaryExpression node
        )
        {
            if (node.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked
                && node.Type == typeof(TimeSpan?)
                && node.Operand.Type == typeof(TimeSpan))
            {
                // WHY: EF can translate the lift before visiting its literal operand. Binding
                // that typed operand to the current row keeps exact ticks out of a SQL TIME literal.
                return node.Update(PerRow(Visit(node.Operand)));
            }

            return base.VisitUnary(node);
        }

        protected override Expression VisitConstant(
            ConstantExpression node
        )
        {
            if (node.Value is not null
                && _mappings.FindMapping(node.Type) is null
                && (node.Type.IsValueType
                    || node.Value is GraphRecurrence
                        or GraphCalendarPattern
                        or GraphCalendarWindow
                        or GraphClockResolution))
            {
                // WHY: Closed immutable declarations are query parameters, not unmapped objects
                // retained by EF's compiled projection. The client-constant guard is not disabled.
                return MySqlGraphProjection.Parameter(node.Value, node.Type);
            }

            return node;
        }

        protected override Expression VisitDefault(
            DefaultExpression node
        ) => node.Type.IsValueType
            && _mappings.FindMapping(node.Type) is null
                ? MySqlGraphProjection.Parameter(Activator.CreateInstance(node.Type), node.Type)
                : node;

        private bool ClientStructure(
            Type type
        ) => (Nullable.GetUnderlyingType(type) ?? type) == typeof(TimeSpan)
            || _mappings.FindMapping(type) is null;

        private MemberExpression PerRow(
            Expression value
        )
        {
            var type = typeof(Scalar<>).MakeGenericType(value.Type);
            var constructor = type.GetConstructor([typeof(int), value.Type])
                ?? throw new InvalidOperationException("The typed native scalar projector has no constructor.");

            return Expression.Property(Expression.New(constructor, _ordinal, value), nameof(Scalar<>.Value));
        }
    }
}
