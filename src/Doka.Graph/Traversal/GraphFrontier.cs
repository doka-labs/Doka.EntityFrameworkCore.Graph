namespace Doka.Graph;

/// <summary>Stores one queued or actively expanded node and its optional stable predecessor index.</summary>
internal readonly record struct GraphFrontier<TNodeKey>(
    TNodeKey NodeKey,
    int WitnessIndex
)
    where TNodeKey : notnull;
