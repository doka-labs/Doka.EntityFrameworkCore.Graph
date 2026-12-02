namespace Doka.EntityFrameworkCore.Graph;

internal sealed record GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphMutationBinding<TGraphKey> Binding,
    GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>? Edge,
    GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey>? Node,
    GraphAvailabilityMutationOperation Operation,
    GraphWindowSet? Windows,
    string? DurationName,
    GraphDurationProfile? Profile,
    TimeSpan? Constant
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
