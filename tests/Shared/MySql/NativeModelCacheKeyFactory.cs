namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

internal sealed class NativeModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(
        DbContext context,
        bool designTime
    ) => context is NativeContext native
        ? (context.GetType(), native.Configuration, native.UseHostFilters, native.UseAccessRuleFilter,
            native.EngineVersion, designTime)
        : (context.GetType(), designTime);
}
