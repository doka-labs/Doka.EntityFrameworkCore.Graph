namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Combines the shared native read description with one selected temporal objective.</summary>
internal sealed record GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey>(
    GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> Read,
    TNodeKey Source,
    TNodeKey Target,
    string DurationName,
    GraphJourneyRequest Semantics,
    bool Exploratory
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;
