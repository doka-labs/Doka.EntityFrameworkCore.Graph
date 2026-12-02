namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Separates immutable filter topologies while sharing each model across all runtime tenant values.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class WriterReadBasisModelCacheKeyFactory : IModelCacheKeyFactory
{
    /// <inheritdoc />
    public object Create(
        DbContext context,
        bool designTime
    ) => context is WriterReadBasisContext writer
        ? (context.GetType(), writer.FilterProfile, designTime)
        : (context.GetType(), designTime);
}
