namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Keeps intentional representation profiles distinct within an ordinary EF service root.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphBenchmarkModelCacheKey : IModelCacheKeyFactory
{
    /// <inheritdoc />
    public object Create(
        DbContext context,
        bool designTime
    ) => context is GraphBenchmarkContext graph
        ? (context.GetType(), graph.ConfigurationIdentity, designTime)
        : (context.GetType(), designTime);
}
