namespace Doka.Graph;

/// <summary>Collects descriptive operation counters, without changing budgets or promising a speed winner.</summary>
internal sealed class GraphJourneyDiagnostics
{
    internal long Admitted;

    /// <summary>Counts lazy boundary queue control objects actually created by this execution.</summary>
    internal long BoundaryQueuesCreated;

    internal long Discarded;
    internal long Dominated;
    internal long Expanded;

    internal long Generated;
    internal long Plateaus;
    internal long Seeds;
    internal long SourceReads;
    internal long TemporalOpens;
    internal bool TranslationUsed;

    /// <summary>Gets an explicitly supplied collector; old scalar counters alone enable no ownership scans.</summary>
    internal GraphExecutionObservations? Observations { get; init; }

    /// <summary>Gets the final data-only ledger after query ownership and output transfer have closed.</summary>
    internal GraphExecutionObservations.Snapshot? Snapshot { get; set; }

    /// <summary>Gets the most recent published-boundary subset, not an exact operation-wide maximum.</summary>
    internal GraphJourneyOwnershipSubset LastOwnership { get; set; }

    /// <summary>Gets the sampled boundary with the greatest noncurrent non-initial payload subset.</summary>
    internal GraphJourneyOwnershipSubset MaximumNoncurrentOwnership { get; set; }
}
