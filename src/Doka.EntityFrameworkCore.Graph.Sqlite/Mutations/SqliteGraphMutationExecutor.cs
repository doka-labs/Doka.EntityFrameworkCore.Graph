namespace Doka.EntityFrameworkCore.Graph.Sqlite;

/// <summary>Binds native atomic storage to the shared typed graph mutation semantics.</summary>
internal sealed class SqliteGraphMutationExecutor
    : GraphRelationalMutationExecutor
{
    public SqliteGraphMutationExecutor()
        : base(
            new GraphRelationalDbMutationStoreFactory(
                SqliteGraphReadPlatform.Instance,
                SqliteGraphMutationDialect.Instance)) { }
}
