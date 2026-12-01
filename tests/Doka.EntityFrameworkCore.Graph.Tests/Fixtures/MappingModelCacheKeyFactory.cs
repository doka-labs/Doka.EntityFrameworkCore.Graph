namespace Doka.EntityFrameworkCore.Graph.Tests;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class MappingModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(
        DbContext context,
        bool designTime
    ) => context is MappingContext mapping
        ? (context.GetType(), mapping.Configuration, mapping.ConventionConfiguration, mapping.IncludeHostFilters,
            designTime)
        : (context.GetType(), designTime);
}
