namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares an actual provider reader with optional index terminals.</summary>
internal interface IGraphNodeIndexReadExecutor
{
    GraphRelationalReadPlatform NodeIndexPlatform { get; }
}
