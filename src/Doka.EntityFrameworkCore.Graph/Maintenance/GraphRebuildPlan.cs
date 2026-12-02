namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports a non-executable rebuild preview for one observed graph state.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphRebuildPlan(
        GraphReference<TGraphKey> graph,
        GraphRebuildMode mode,
        GraphMaintenanceObservation observation,
        IReadOnlyList<GraphDerivedStructure> targets,
        GraphRebuildReadiness readiness,
        IReadOnlyList<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> blockers,
        long blockerCount,
        GraphCount nodeCount,
        GraphCount edgeCount,
        GraphCount derivedEntryCount
    )
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(blockers);
        ArgumentOutOfRangeException.ThrowIfNegative(blockerCount);
        graph.EnsureValid();

        if (blockers.Count > blockerCount)
        {
            throw new ArgumentException("The retained blocker sample cannot exceed its total count.");
        }

        Graph = graph;
        Mode = mode;
        Observation = observation;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Targets = Array.AsReadOnly(targets.ToArray());
        Readiness = readiness;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Blockers = Array.AsReadOnly(blockers.ToArray());
        TotalBlockerCount = GraphCount.Exact(blockerCount);
        BlockersTruncated = blockers.Count < blockerCount;
        NodeCount = nodeCount;
        EdgeCount = edgeCount;
        DerivedEntryCount = derivedEntryCount;
    }

    /// <summary>Gets the complete instance considered by the preview.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the procedure requested for this preview.</summary>
    public GraphRebuildMode Mode { get; }

    /// <summary>Gets the observation used for this preview.</summary>
    public GraphMaintenanceObservation Observation { get; }

    /// <summary>Gets the configured derived targets considered by this preview.</summary>
    public IReadOnlyList<GraphDerivedStructure> Targets { get; }

    /// <summary>Gets the observed readiness without reserving a future execution state.</summary>
    public GraphRebuildReadiness Readiness { get; }

    /// <summary>Gets the owned bounded sample of findings blocking or qualifying the rebuild.</summary>
    public IReadOnlyList<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> Blockers { get; }

    /// <summary>Gets the blocker count including findings omitted from the sample.</summary>
    public GraphCount TotalBlockerCount { get; }

    /// <summary>Gets whether individual blockers were omitted from the sample.</summary>
    public bool BlockersTruncated { get; }

    /// <summary>Gets the reported authoritative node count and its accuracy.</summary>
    public GraphCount NodeCount { get; }

    /// <summary>Gets the reported logical original-edge count and its accuracy.</summary>
    public GraphCount EdgeCount { get; }

    /// <summary>Gets the reported derived target-entry count and its accuracy.</summary>
    public GraphCount DerivedEntryCount { get; }
}
