namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalEfQueryExecutor : IGraphNodeIndexReadExecutor
{
    /// <summary>Shares the provider platform with explicit optional index operations.</summary>
    GraphRelationalReadPlatform IGraphNodeIndexReadExecutor.NodeIndexPlatform => ReadPlatform;
}
