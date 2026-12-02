namespace Doka.EntityFrameworkCore.Graph.MySql.Coexistence.Tests;

/// <summary>Keeps each real server capability and registration-order model independent in a matrix process.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class GraphNestedSetCoexistenceModelCacheKeyFactory : IModelCacheKeyFactory
{
    /// <inheritdoc />
    public object Create(
        DbContext context,
        bool designTime
    ) => context is GraphNestedSetCoexistenceContext coexistence
        ? (context.GetType(), coexistence.EngineVersion, coexistence.NestedSetFirst, designTime)
        : (context.GetType(), designTime);
}
