namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Separates historical Graph models without replacing EF model construction.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphMigrationModelCacheKeyFactory : IModelCacheKeyFactory
{
    /// <inheritdoc />
    public object Create(
        DbContext context,
        bool designTime
    ) => (context.GetType(), ((GraphMigrationContext)context).Stage, designTime);
}
