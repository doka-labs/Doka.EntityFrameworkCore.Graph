namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves one canonical value type selected from an existing source.</summary>
internal abstract class GraphSelection
{
    protected GraphSelection(
        Type entityType,
        Type valueType
    )
    {
        EntityType = entityType;
        ValueType = valueType;
    }

    internal Type EntityType { get; }
    internal Type ValueType { get; }

    internal abstract bool EquivalentTo(
        GraphSelection other
    );
}

/// <summary>Retains an expression or explicit mapped name for final-model property qualification.</summary>
internal abstract class GraphPropertySelection : GraphSelection
{
    protected GraphPropertySelection(
        Type entityType,
        Type valueType,
        LambdaExpression? expression,
        string? propertyName
    )
        : base(entityType, valueType)
    {
        Expression = expression;
        PropertyName = propertyName;
    }

    internal LambdaExpression? Expression { get; }
    internal string? PropertyName { get; }

    internal override bool EquivalentTo(
        GraphSelection other
    ) => other is GraphPropertySelection property
        && EntityType == property.EntityType
        && ValueType == property.ValueType
        && StringComparer.Ordinal.Equals(PropertyName, property.PropertyName)
        && GraphDeclarationMerge.Equivalent(Expression, property.Expression);

    internal static GraphPropertySelection Create<TEntity, TValue>(
        Expression<Func<TEntity, TValue>> expression
    )
    {
        ArgumentNullException.ThrowIfNull(expression);

        return new GraphPropertySelection<TEntity, TValue>(expression, null);
    }

    internal static GraphPropertySelection Create<TEntity, TValue>(
        string propertyName
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(propertyName);

        // WHY: The host may configure this property later. Retaining its name allows final-model
        // qualification without creating a shadow property when the supplied name is a typo.
        return new GraphPropertySelection<TEntity, TValue>(null, propertyName);
    }
}

/// <summary>Keeps construction type-safe before expressions are erased for compiler traversal.</summary>
internal sealed class GraphPropertySelection<TEntity, TValue> : GraphPropertySelection
{
    internal GraphPropertySelection(
        Expression<Func<TEntity, TValue>>? expression,
        string? propertyName
    )
        : base(typeof(TEntity), typeof(TValue), expression, propertyName) { }
}

/// <summary>Retains the explicit ordered key shape, composition and source component expressions.</summary>
internal sealed class GraphComponentSelection : GraphSelection
{
    internal GraphComponentSelection(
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

    internal Type PartsType { get; }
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

/// <summary>A source-only virtual coordinate; it never creates or stands in for a host property.</summary>
internal sealed class GraphLiteralSelection : GraphSelection
{
    public GraphLiteralSelection(
        Type entityType,
        GraphConstantValue literal
    )
        : base(entityType, literal.ValueType)
    {
        Literal = literal;
    }

    internal GraphConstantValue Literal { get; }

    internal override bool EquivalentTo(
        GraphSelection other
    ) => other is GraphLiteralSelection selected
        && EntityType == selected.EntityType
        && Literal == selected.Literal;
}

/// <summary>Preserves each mapped component as an independent native property selection.</summary>
internal sealed class GraphComponentPropertySelection : GraphPropertySelection
{
    internal GraphComponentPropertySelection(
        Type entityType,
        Type valueType,
        LambdaExpression expression
    )
        : base(entityType, valueType, expression, null) { }
}

/// <summary>Retains a typed navigation endpoint for full scoped-FK qualification by the compiler.</summary>
internal abstract class GraphNavigationEndpointSelection : GraphSelection
{
    protected GraphNavigationEndpointSelection(
        Type entityType,
        Type targetEntityType,
        LambdaExpression navigation
    )
        : base(entityType, targetEntityType)
    {
        TargetEntityType = targetEntityType;
        Navigation = navigation;
    }

    internal Type TargetEntityType { get; }
    internal LambdaExpression Navigation { get; }

    internal override bool EquivalentTo(
        GraphSelection other
    ) => other is GraphNavigationEndpointSelection navigation
        && EntityType == navigation.EntityType
        && TargetEntityType == navigation.TargetEntityType
        && GraphDeclarationMerge.Equivalent(Navigation, navigation.Navigation);

    internal static GraphNavigationEndpointSelection Create<TEntity, TNode>(
        Expression<Func<TEntity, TNode>> navigation
    )
        where TNode : class
    {
        ArgumentNullException.ThrowIfNull(navigation);

        return new GraphNavigationEndpointSelection<TEntity, TNode>(navigation);
    }
}

/// <summary>Checks endpoint expression types at construction rather than through a public role bag.</summary>
internal sealed class GraphNavigationEndpointSelection<TEntity, TNode> : GraphNavigationEndpointSelection
    where TNode : class
{
    internal GraphNavigationEndpointSelection(
        Expression<Func<TEntity, TNode>> navigation
    )
        : base(typeof(TEntity), typeof(TNode), navigation) { }
}
