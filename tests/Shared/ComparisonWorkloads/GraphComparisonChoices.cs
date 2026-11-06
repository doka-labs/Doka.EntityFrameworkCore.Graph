namespace Doka.Graph.Testing;

/// <summary>Binds the same operation-local candidate choices for correctness tests and BDN workloads.</summary>
internal static class GraphComparisonChoices
{
    /// <summary>Selects one structural axis without changing its underlying equality or ownership rules.</summary>
    internal static GraphAlgorithmOptions Structural(
        string strategy,
        GraphExecutionObservations? observations = null
    ) =>
        new()
        {
            DiscoveryRoundWorkset = strategy == "discovery",
            BidirectionalPairs = strategy == "bidirectional",
            PrefetchSourceCount = strategy == "prefetch"
                ? 2
                : 0,
            StructuralObservations = observations,
        };

    /// <summary>Retains independently composable weighted choices on the real query.</summary>
    internal static GraphAlgorithmOptions Costs(
        GraphCostSearchStrategy strategy
    ) => new() { CostStrategy = strategy };

    /// <summary>Selects the actual input, generated-output and beginning-view representations.</summary>
    internal static GraphAlgorithmOptions Mutations(
        bool staged,
        bool bundled,
        bool reconstruct
    ) => new()
    {
        MutationComparison = new GraphMutationComparisonOptions
        {
            InputCapture = staged
                ? GraphInputCaptureStrategy.DatabaseStaging
                : GraphInputCaptureStrategy.AdaptiveDirect,
            GeneratedCapture = bundled
                ? GraphGeneratedCaptureStrategy.BundledReadback
                : GraphGeneratedCaptureStrategy.Rowwise,
            DeltaCapture = reconstruct
                ? GraphDeltaCaptureStrategy.ReconstructOldView
                : GraphDeltaCaptureStrategy.InitialPairs,
        },
    };

    /// <summary>Selects origin-preserving existence and operation-owned final result bases.</summary>
    internal static GraphAlgorithmOptions Sets(
        bool reverseExistential,
        bool sharedBasis,
        bool indexed
    ) => new()
    {
        ExistentialStrategy = reverseExistential
            ? GraphExistentialStrategy.CommonReverse
            : GraphExistentialStrategy.PairRelation,
        ResultBasisStrategy = indexed
            ? GraphResultBasisStrategy.SharedIndexed
            : sharedBasis
                ? GraphResultBasisStrategy.Shared
                : GraphResultBasisStrategy.Direct,
    };

    /// <summary>Compares the same journey engine with conservative or qualified state reductions.</summary>
    internal static GraphAlgorithmOptions Journeys(
        bool reduced
    ) => new()
    {
        JourneyReductions = reduced
            ? GraphJourneyReduction.All
            : GraphJourneyReduction.None,
    };
}
