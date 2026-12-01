namespace Doka.Graph;

/// <summary>Identifies the exact operation-local beginning representations compared by V14.</summary>
internal enum GraphDeltaCaptureStrategy
{
    /// <summary>Captures the selected complete initial reachability pair relation before any effects.</summary>
    InitialPairs,

    /// <summary>Captures old admitted nodes and one-hop facts, then reconstructs selected initial pairs.</summary>
    ReconstructOldView,
}
