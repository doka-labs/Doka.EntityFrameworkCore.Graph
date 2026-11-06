namespace Doka.Graph;

/// <summary>Chooses qualified internal reference/candidate routes for one actual operation.</summary>
/// <remarks>These choices travel with the request; no process-global algorithm state is changed.</remarks>
internal sealed partial record GraphAlgorithmOptions
{
    /// <summary>Uses one canonical native node relation with discovery-round boundaries.</summary>
    internal bool DiscoveryRoundWorkset { get; init; }

    /// <summary>Uses two-sided structural search only for exact eligible static pair operations.</summary>
    internal bool BidirectionalPairs { get; init; }

    /// <summary>Bounds sources loaded before demand; zero retains the on-demand reference reader.</summary>
    internal int PrefetchSourceCount { get; init; }

    /// <summary>Selects the existing proved journey reductions or its conservative reference.</summary>
    internal GraphJourneyReduction JourneyReductions { get; init; } = GraphJourneyReduction.All;

    /// <summary>Observes actual structural search/native workspace ownership only when explicitly requested.</summary>
    internal GraphExecutionObservations? StructuralObservations { get; init; }

    /// <summary>Binds an explicitly requested operation-local diagnostic collector.</summary>
    internal GraphJourneyDiagnostics? JourneyDiagnostics { get; init; }
}
