namespace Doka.EntityFrameworkCore.Graph;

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
