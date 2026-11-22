namespace Doka.EntityFrameworkCore.Graph.SqlServer;

/// <summary>Binds native atomic storage to the shared typed graph mutation semantics.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class SqlServerGraphMutationExecutor
    : GraphRelationalMutationExecutor
{
    public SqlServerGraphMutationExecutor()
        : base(
            new GraphRelationalDbMutationStoreFactory(
                SqlServerGraphReadPlatform.Instance,
                SqlServerGraphMutationDialect.Instance)) { }
}
