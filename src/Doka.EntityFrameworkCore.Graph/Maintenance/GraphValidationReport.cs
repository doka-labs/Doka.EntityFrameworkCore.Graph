namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports completed inspection of explicitly stated configured graph areas.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
[PublicAPI]
public sealed class GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphValidationReport(
        GraphReference<TGraphKey> graph,
        GraphValidationAreas requested,
        GraphValidationAreas validated,
        GraphMaintenanceObservation observation,
        IReadOnlyList<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> findings,
        IReadOnlyList<GraphValidationIssueCount> counts,
        long total
    )
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(counts);
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        graph.EnsureValid();

        if ((validated & ~requested) != 0
            || findings.Count > total)
        {
            throw new ArgumentException("A report must preserve its actual inspected scope and finding count.");
        }

        Graph = graph;
        RequestedAreas = requested;
        ValidatedAreas = validated;
        Observation = observation;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Findings = Array.AsReadOnly(findings.ToArray());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        FindingCounts = Array.AsReadOnly(counts.ToArray());
        TotalFindingCount = GraphCount.Exact(total);
        IsValid = total == 0;
        FindingsTruncated = findings.Count < total;
    }

    /// <summary>Gets the complete graph instance inspected by this report.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the areas requested by the caller.</summary>
    public GraphValidationAreas RequestedAreas { get; }

    /// <summary>Gets the configured areas whose stated checks actually completed.</summary>
    public GraphValidationAreas ValidatedAreas { get; }

    /// <summary>Gets the actual consistency basis of the inspection.</summary>
    public GraphMaintenanceObservation Observation { get; }

    /// <summary>Gets whether the completed checks found no violations.</summary>
    /// <remarks>This makes no claim about uninspected areas or a later database state.</remarks>
    public bool IsValid { get; }

    /// <summary>Gets the owned bounded sample of individual findings.</summary>
    public IReadOnlyList<GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>> Findings { get; }

    /// <summary>Gets category counts including findings outside the retained sample.</summary>
    public IReadOnlyList<GraphValidationIssueCount> FindingCounts { get; }

    /// <summary>Gets the total number of findings in this inspection.</summary>
    public GraphCount TotalFindingCount { get; }

    /// <summary>Gets whether additional findings were omitted from the individual sample.</summary>
    public bool FindingsTruncated { get; }
}
