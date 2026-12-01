namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one exact original or owned-row page until its consumer releases it.</summary>
internal interface IGraphFeaturePage<TNodeKey> : IDisposable
    where TNodeKey : notnull
{
    /// <summary>Gets the actual mapped source whose original or owned rows this page projects.</summary>
    GraphSourceDescriptor Source { get; }

    /// <summary>Gets the bounded row count while this page retains its native correspondence.</summary>
    int Count { get; }

    /// <summary>Gets selected scalar values and original/parent ordinals until this owner is disposed.</summary>
    IReadOnlyList<GraphRelationalFeatureRow<TNodeKey>> Rows { get; }
}
