namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelCompiler
{
    private static void AddSelection(
        GraphBoundSource source,
        GraphRoleKind kind,
        GraphSelection? selection,
        string? name = null,
        Type? valueType = null,
        GraphBoundSource? related = null
    )
    {
        if (selection is not null)
        {
            var key = BindKey(source, selection)!;
            source.Roles.Add(
                new GraphBoundRole(
                    kind,
                    key.Properties,
                    name,
                    key.Read,
                    related,
                    valueType ?? selection.ValueType,
                    KeyBinding: IsCanonicalRole(kind)
                        ? key
                        : null));
        }
    }

    private static void AddExpression(
        GraphBoundSource source,
        GraphRoleKind kind,
        LambdaExpression? expression,
        Type returnType,
        string? name = null,
        Type? valueType = null,
        GraphRoleFlags flags = GraphRoleFlags.None
    )
    {
        if (expression is null)
        {
            return;
        }

        if (expression.Parameters.Count != 1
            || expression.Parameters[0].Type != source.EntityType.ClrType
            || expression.ReturnType != returnType)
        {
            throw new GraphMappingException(
                $"Graph role '{kind}' requires source '{source.EntityType.ClrType}' and result '{returnType}'.");
        }

        GraphModelValidator.ValidateCapture(expression);
        var properties = new GraphExpressionProperties(source.EntityType, expression.Parameters[0]);
        properties.Visit(expression.Body);
        source.Roles.Add(
            new GraphBoundRole(
                kind,
                properties
                    .Properties
                    .Cast<IConventionProperty>()
                    .ToArray(),
                name,
                expression,
                ValueType: valueType ?? returnType,
                Flags: flags));
    }

    private static GraphConstantValue? Constant(
        GraphConstantDeclaration? constant
    )
    {
        if (constant is null)
        {
            return null;
        }

        GraphModelValidator.ValidateCapture(constant.UntypedValue);

        return new GraphConstantValue(constant.ValueType, constant.UntypedValue);
    }

    internal static Expression? StripConvert(
        Expression? expression
    )
    {
        while (expression is UnaryExpression
            {
                NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked,
            } unary)
        {
            expression = unary.Operand;
        }

        return expression;
    }

    private static bool IsCanonicalRole(
        GraphRoleKind kind
    ) => kind is GraphRoleKind.WindowNodeOwner
        or GraphRoleKind.WindowEdgeOwner
        or GraphRoleKind.WindowRuleOwner
        or GraphRoleKind.RecurrenceNodeOwner
        or GraphRoleKind.RecurrenceEdgeOwner
        or GraphRoleKind.RecurrenceRuleKey
        or GraphRoleKind.DurationEdgeOwner;

    /// <summary>Preserves declared canonical member coordinates without using physical column names as roles.</summary>
    private static ReadOnlyCollection<string>? CanonicalMemberPath(
        Expression expression,
        ParameterExpression parameter
    )
    {
        List<string> members = [];
        var root = expression;

        while (root is MemberExpression member)
        {
            members.Add(member.Member.Name);
            root = member.Expression;
        }

        if (root != parameter)
        {
            return null;
        }

        members.Reverse();

        return members.AsReadOnly();
    }
}
