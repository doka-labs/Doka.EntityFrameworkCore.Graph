namespace Doka.Graph;

/// <summary>Retains one immutable timed prefix; arena parent aliases own its history.</summary>
internal readonly record struct GraphJourneyWitness<TNodeKey, TEdgeKey>(
    GraphJourneyNodeFacts<TNodeKey> Node,
    long Arrival,
    long FirstDeparture,
    long TotalWait,
    long Hops,
    TEdgeKey Edge,
    EdgeKind Kind,
    bool IsReversed,
    long Departure,
    bool IsInitial,
    GraphTickRange VisitCoverage
)
    where TNodeKey : notnull
    where TEdgeKey : notnull;

/// <summary>Names only the independently compared private reductions of the one journey engine.</summary>
[Flags]
internal enum GraphJourneyReduction
{
    /// <summary>Retain the exact-state reference without the compared reductions.</summary>
    None = 0,

    /// <summary>Use same-arrival Pareto simulation.</summary>
    R1 = 1,

    /// <summary>Use qualified same-window earlier-arrival imitation.</summary>
    R2 = 2,

    /// <summary>Collapse proved equivalent complete arrival plateaus.</summary>
    R3 = 4,

    /// <summary>Use whole-relation certified schedule translation.</summary>
    R4 = 8,

    /// <summary>Skip proved impossible immediate-continuation prefixes of no-wait departure families.</summary>
    R5 = 16,

    /// <summary>Bound earliest-arrival agenda keys by proved incoming target availability.</summary>
    R6 = 32,

    /// <summary>Enable each rule only where its complete qualification holds.</summary>
    All = R1 | R2 | R3 | R4 | R5 | R6,
}

/// <summary>Orders exact lifted costs, including unprojectable boundary lower bounds.</summary>
internal readonly record struct GraphJourneyPriority(
    BigInteger Primary,
    long Hops
)
    : IComparable<GraphJourneyPriority>
{
    /// <inheritdoc />
    public int CompareTo(
        GraphJourneyPriority other
    )
    {
        var primary = Primary.CompareTo(other.Primary);

        return primary != 0
            ? primary
            : Hops.CompareTo(other.Hops);
    }
}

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

/// <summary>Names synchronous published-owner observations without callbacks or a history registry.</summary>
internal enum GraphJourneyOwnershipBoundary
{
    Published,
    BeforeOutput,
    BeforeCleanup,
}

/// <summary>Describes a sampled subset of the real label owners, without acquiring another payload.</summary>
/// <remarks>Noncurrent payloads exclude initial labels and are part of LivePayloads, not additive ownership.</remarks>
internal readonly record struct GraphJourneyOwnershipSubset(
    GraphJourneyOwnershipBoundary Boundary,
    int LivePayloads,
    int CurrentPayloads,
    int InitialPayloads,
    int NoncurrentPayloads,
    int PendingPayloads,
    int FreeSlots,
    int UsedSlots,
    long LiveReferences,
    int MaximumParentDepth
);
