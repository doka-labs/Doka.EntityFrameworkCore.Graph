namespace Doka.Graph;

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
