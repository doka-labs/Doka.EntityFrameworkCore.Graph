namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains the explicit ordered key shape, composition and source component expressions.</summary>
internal sealed class GraphComponentSelection : GraphSelection
{
    private GraphComponentSelection(
        Type entityType,
        Type keyType,
        Type partsType,
        LambdaExpression split,
        LambdaExpression compose,
        LambdaExpression parts,
        IReadOnlyList<GraphSelection> components
    )
        : base(entityType, keyType)
    {
        PartsType = partsType;
        Split = split;
        Compose = compose;
        Parts = parts;
        Components = components;
    }

    private Type PartsType { get; }
    internal LambdaExpression Split { get; }
    internal LambdaExpression Compose { get; }
    internal LambdaExpression Parts { get; }
    internal IReadOnlyList<GraphSelection> Components { get; }

    internal override bool EquivalentTo(
        GraphSelection other
    ) => other is GraphComponentSelection component
        && EntityType == component.EntityType
        && ValueType == component.ValueType
        && PartsType == component.PartsType
        && GraphDeclarationMerge.Equivalent(Split, component.Split)
        && GraphDeclarationMerge.Equivalent(Compose, component.Compose)
        && GraphDeclarationMerge.Equivalent(Parts, component.Parts);

    internal static GraphComponentSelection Create<TEntity, TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentNullException.ThrowIfNull(parts);
        var leaves = GraphKeyExpressionShape.ProjectionMapped(parts.Body, parts.Parameters[0]);
        var expected = GraphKeyExpressionShape.Projection(shape.Split.Body, shape.Split.Parameters[0]);

        if (leaves.Count != expected.Count)
        {
            throw new ArgumentException(
                "The mapped component count does not match the declared key shape.",
                nameof(parts));
        }

        var properties = new List<GraphSelection>(leaves.Count);

        for (var index = 0; index < leaves.Count; index++)
        {
            if (leaves[index].Type != expected[index].Type)
            {
                throw new ArgumentException(
                    "The mapped component order and types must match the declared key shape.",
                    nameof(parts));
            }

            properties.Add(
                leaves[index] is ConstantExpression constant
                    ? new GraphLiteralSelection(typeof(TEntity), new GraphConstantValue(constant.Type, constant.Value))
                    : new GraphComponentPropertySelection(
                        typeof(TEntity),
                        leaves[index].Type,
                        Expression.Lambda(leaves[index], parts.Parameters)));
        }

        return new GraphComponentSelection(
            typeof(TEntity),
            typeof(TKey),
            typeof(TParts),
            shape.Split,
            shape.Compose,
            parts,
            properties.AsReadOnly());
    }
}
