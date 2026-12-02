namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reconstructs complete typed result keys from native scalar coordinates before EF composition.</summary>
internal static class GraphSetResultKey
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Expands the configured canonical constructor while retaining mapped scalar type conversion.</summary>
    internal static Expression Build(
        GraphKeyDescriptor key,
        string prefix,
        Expression row,
        IEntityType metadata,
        Func<Expression, IProperty, Expression>? native = null
    )
    {
        var values = new Expression[key.Components.Count];

        for (var index = 0; index < values.Length; index++)
        {
            var component = key.Components[index];
            var property = metadata.FindProperty(prefix + component.Index.ToString(CultureInfo.InvariantCulture))
                ?? throw new GraphMappingException("The native result coordinate is absent from its carrier.");

            var field = GraphRelationalProjection.Property(row, property);
            field = native?.Invoke(field, property) ?? field;
            values[index] = field.Type == component.ClrType
                ? field
                : Expression.Convert(field, component.ClrType);
        }

        if (key.Compose is null)
        {
            return values[0];
        }

        var boxed = Expression.NewArrayInit(
            typeof(object),
            values.Select(value =>
                Expression.Convert(value, typeof(object))));

        return new Values().Visit(GraphRelationalProjection.Apply(key.Compose, boxed));
    }

    /// <summary>Retains bound reference provenance while exposing actual native graph-instance coordinates.</summary>
    internal static Expression Graph<TGraphKey>(
        GraphReference<TGraphKey> graph,
        Expression row,
        IEntityType metadata,
        GraphKeyDescriptor? key,
        Func<Expression, IProperty, Expression>? native = null
    )
        where TGraphKey : notnull => key is null
        ? GraphRelationalProjection.Parameter(graph, typeof(GraphReference<TGraphKey>))
        : GraphRelationalProjection.BoundGraphReference(graph, Build(key, "G", row, metadata, native));

    private sealed class Values : ExpressionVisitor
    {
        protected override Expression VisitBinary(
            BinaryExpression node
        )
        {
            var left = Visit(node.Left);
            var right = Visit(node.Right);

            return node.NodeType is ExpressionType.ArrayIndex
                && left is NewArrayExpression array
                && right is ConstantExpression { Value: int index }
                    ? array.Expressions[index]
                    : node.Update(left, node.Conversion, right);
        }

        protected override Expression VisitUnary(
            UnaryExpression node
        )
        {
            var operand = Visit(node.Operand);

            if (node.NodeType is ExpressionType.Convert
                && operand is UnaryExpression
                {
                    NodeType: ExpressionType.Convert, Type: var type,
                } converted
                && type == typeof(object)
                && converted.Operand.Type == node.Type)
            {
                return converted.Operand;
            }

            return node.Update(operand);
        }
    }
}
