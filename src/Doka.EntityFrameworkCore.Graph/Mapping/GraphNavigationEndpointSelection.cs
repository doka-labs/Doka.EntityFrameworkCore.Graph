namespace Doka.EntityFrameworkCore.Graph;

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
