namespace Doka.Graph.Tests;

/// <summary>Retains the edge and its direction for one step of an independent expected traversal.</summary>
internal readonly record struct JourneyOracleStep(
    int EdgeKey,
    bool IsReversed
);
