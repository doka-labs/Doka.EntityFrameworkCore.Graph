namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Binds native atomic storage to the shared typed graph mutation semantics.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class PostgresGraphMutationExecutor
    : GraphRelationalMutationExecutor
{
    public PostgresGraphMutationExecutor()
        : base(
            new GraphRelationalDbMutationStoreFactory(
                PostgresGraphReadPlatform.Instance,
                PostgresGraphMutationDialect.Instance)) { }
}
