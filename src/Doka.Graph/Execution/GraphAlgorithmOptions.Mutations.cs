namespace Doka.Graph;

/// <summary>Retains call-local comparison selections without introducing public strategy switches.</summary>
internal sealed partial record GraphAlgorithmOptions
{
    /// <summary>Gets explicitly selected mutation comparison paths for diagnostic consumers.</summary>
    internal GraphMutationComparisonOptions? MutationComparison { get; init; }
}

/// <summary>Selects complete mutation paths while preserving their shared semantic and failure contract.</summary>
internal sealed record GraphMutationComparisonOptions
{
    /// <summary>Gets whether finite small inputs retain their bounded direct capture or use native staging.</summary>
    internal GraphInputCaptureStrategy InputCapture { get; init; }

    /// <summary>Gets whether exact deltas retain R0 pairs or reconstruct them from captured old facts.</summary>
    internal GraphDeltaCaptureStrategy DeltaCapture { get; init; }

    /// <summary>Gets the complete generated-original readback representation selected by V13.</summary>
    internal GraphGeneratedCaptureStrategy GeneratedCapture { get; init; }
}

/// <summary>Identifies complete generated-identity readback paths independently of insertion transport.</summary>
internal enum GraphGeneratedCaptureStrategy
{
    /// <summary>Resolves and validates one complete original immediately after each native insertion.</summary>
    Rowwise,

    /// <summary>Reads bounded groups of complete originals using explicit native locator/ordinal attribution.</summary>
    BundledReadback,
}

/// <summary>Identifies the exact operation-local beginning representations compared by V14.</summary>
internal enum GraphDeltaCaptureStrategy
{
    /// <summary>Captures the selected complete initial reachability pair relation before any effects.</summary>
    InitialPairs,

    /// <summary>Captures old admitted nodes and one-hop facts, then reconstructs selected initial pairs.</summary>
    ReconstructOldView,
}

/// <summary>Identifies the input representations compared by V12.</summary>
internal enum GraphInputCaptureStrategy
{
    /// <summary>Uses bounded direct capture and spills larger or projected inputs to native storage.</summary>
    AdaptiveDirect,

    /// <summary>Retains the native-staging reference even when a complete input would fit the direct buffer.</summary>
    DatabaseStaging,
}
