namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphSourceQuery
{
    private sealed class ObservedOperands : ExpressionVisitor
    {
        private readonly ParameterExpression _carrierRow;
        private readonly GraphObservedRelationLayout _layout;
        private readonly ParameterExpression _originalRow;

        public ObservedOperands(
            GraphObservedRelationLayout layout,
            ParameterExpression originalRow,
            ParameterExpression carrierRow
        )
        {
            _layout = layout;
            _originalRow = originalRow;
            _carrierRow = carrierRow;
        }

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            if (node.Method.IsGenericMethod
                && node.Method.GetGenericMethodDefinition() == s_propertyMethod
                && IsOriginal(node.Arguments[0]))
            {
                if (node.Arguments[1] is ConstantExpression { Value: string name }
                    && _layout.Source.Metadata.FindProperty(name) is { } property)
                {
                    return Read(property, node.Type);
                }

                throw ObservedOperandFailure("An observed property read lost its exact declared source field.");
            }

            return base.VisitMethodCall(node);
        }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            if (IsOriginal(node.Expression))
            {
                var property = _layout
                    .Source
                    .Metadata
                    .GetProperties()
                    .SingleOrDefault(candidate =>
                        SameMember(candidate.PropertyInfo, node.Member)
                        || SameMember(candidate.FieldInfo, node.Member));

                return property is null
                    ? throw ObservedOperandFailure("An observed member is not an actual mapped source scalar.")
                    : Read(property, node.Type);
            }

            return base.VisitMember(node);
        }

        protected override Expression VisitParameter(
            ParameterExpression node
        ) => ReferenceEquals(node, _originalRow)
            ? throw ObservedOperandFailure("An observed expression cannot retain the supplied original entity.")
            : node;

        private Expression Read(
            IProperty origin,
            Type expected
        )
        {
            var field = _layout.Fields.SingleOrDefault(candidate => ReferenceEquals(candidate.Origin, origin));

            if (field is null
                || expected != origin.ClrType)
            {
                throw ObservedOperandFailure("An observed scalar has no exact source field and model type.");
            }

            var value = MySqlGraphProjection.Property(_carrierRow, field.Carrier);

            if (value.Type == expected)
            {
                return value;
            }

            // WHY: Address metadata lifts physical NULL transport for a required model scalar.
            // The original operand type is restored without invoking a converter or changing its domain.
            if (Nullable.GetUnderlyingType(value.Type) == expected
                || Nullable.GetUnderlyingType(expected) == value.Type)
            {
                return Expression.Convert(value, expected);
            }

            throw ObservedOperandFailure("An observed carrier differs from its actual model scalar's NULL shape.");
        }

        private bool IsOriginal(
            Expression? expression
        )
        {
            while (expression is UnaryExpression { NodeType: ExpressionType.Convert, Method: null } conversion
                && conversion.Type.IsAssignableFrom(conversion.Operand.Type))
            {
                expression = conversion.Operand;
            }

            return ReferenceEquals(expression, _originalRow);
        }

        // WHY: An inherited lookup can return a different reflected wrapper for the same declared member.
        // Neither a matching name nor a property/field from another declaring type identifies that operand.
        private static bool SameMember(
            MemberInfo? actual,
            MemberInfo requested
        ) => actual is not null
            && actual.MemberType == requested.MemberType
            && actual.DeclaringType == requested.DeclaringType
            && actual.HasSameMetadataDefinitionAs(requested);
    }
}
