namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphQueryExecutor : IGraphNodeIndexReadExecutor
{
    /// <inheritdoc />
    GraphRelationalReadPlatform IGraphNodeIndexReadExecutor.NodeIndexPlatform => MySqlGraphNodeIndexReadPlatform
        .Instance;
}
