namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds one explicitly selected index to the original graph and context rental.</summary>
internal sealed partial class GraphNodeIndexBinding<TGraphKey, TNodeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    internal GraphNodeIndexBinding(
        GraphExecutionBinding<TGraphKey> execution,
        string name,
        GraphNodeIndexKind kind,
        Type? sortKeyType
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        execution.Validate();
        Execution = execution;
        Descriptor = execution.Descriptor.NodeIndexes.FirstOrDefault(index => index.Name == name)
            ?? throw Invalid("The graph definition does not declare the requested node index.");

        if (Descriptor.Kind != kind
            || Descriptor.SortKeyType != sortKeyType)
        {
            throw Invalid("The requested node-index kind or sort-key type does not match its declaration.");
        }

        if (execution.Descriptor.NodeKeyType != typeof(TNodeKey))
        {
            throw Invalid("The node-index access must preserve the complete mapped node key type.");
        }
    }

    internal GraphExecutionBinding<TGraphKey> Execution { get; }
    internal GraphNodeIndexDescriptor Descriptor { get; }
    internal GraphBinding Host => Execution.HostBinding;
    internal GraphReference<TGraphKey> Graph => Execution.Graph;
    internal GraphInstanceKey<TGraphKey> GraphInstance => Execution.GraphInstance;

    /// <summary>
    /// Uses the exact selected executor's existing provider platform, not independent provider detection.
    /// </summary>
    internal GraphRelationalReadPlatform Platform => Execution.ResolveExecutor() is IGraphNodeIndexReadExecutor executor
        ? executor.NodeIndexPlatform
        : throw Invalid("The selected graph executor does not expose qualified relational index access.");

    internal void Validate() => Host.ValidateReferenceAddress();

    internal IEqualityComparer<TNodeKey> NodeEquality(
        GraphRelationalReadPlatform platform
    )
    {
        var sourcePath = Descriptor.Sources[0].SourcePath;
        var key = Execution.Descriptor.Sources.First(source => source.Path == sourcePath)
                .Key
            ?? throw Invalid("The participating index source has no complete node identity.");

        return platform.CanonicalComparer<TNodeKey>(key);
    }

    internal IEqualityComparer<TGraphKey> GraphEquality() => Host.ReferenceProvider
            .GetGraphReferenceComparison<TGraphKey>(Execution.Descriptor)
            .QualifiedComparer
        ?? throw Invalid("The graph-instance key family has no qualified managed comparison.");

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);
}

/// <summary>Shares an actual provider reader with optional index terminals.</summary>
internal interface IGraphNodeIndexReadExecutor
{
    GraphRelationalReadPlatform NodeIndexPlatform { get; }
}

internal abstract partial class GraphRelationalEfQueryExecutor : IGraphNodeIndexReadExecutor
{
    /// <summary>Shares the provider platform with explicit optional index operations.</summary>
    GraphRelationalReadPlatform IGraphNodeIndexReadExecutor.NodeIndexPlatform => ReadPlatform;
}
