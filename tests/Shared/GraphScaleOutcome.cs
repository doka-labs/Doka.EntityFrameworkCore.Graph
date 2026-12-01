namespace Doka.Graph.Testing;

internal sealed record GraphScaleOutcome(
    GraphScaleRead Cold,
    GraphScaleRead Warm,
    GraphScaleRead Final,
    long Neighbors,
    int PageSize,
    long? TotalCount,
    long[] PageKeys,
    GraphAddOutcome Added,
    GraphRemoveOutcome Removed,
    int? ShortcutHops,
    int HostAdded,
    int HostUpdated,
    int HostRemoved,
    bool HostVisible,
    bool HostReplacementVisible,
    long AuthoritativeEdges,
    long AuthoritativeNodes
);
