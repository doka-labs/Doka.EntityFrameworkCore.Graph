namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains endpoint, identity, cost, time and journey roles for one existing edge source.</summary>
internal sealed class GraphEdgeDeclaration
{
    internal GraphSelection? Source { get; set; }
    internal GraphSelection? Target { get; set; }
    internal GraphSelection? Key { get; set; }
    internal GraphEdgeKindDeclaration? EdgeKind { get; set; }
    internal GraphPropertySelection? AvailabilityRule { get; set; }
    internal GraphValidityDeclaration? Validity { get; set; }
    internal List<GraphCostDeclaration> Costs { get; private set; } = [];
    internal List<GraphDurationDeclaration> Durations { get; private set; } = [];

    internal GraphEdgeDeclaration Clone()
    {
        var copy = (GraphEdgeDeclaration)MemberwiseClone();
        copy.Validity = Validity?.Clone();
        copy.Costs = Costs.ConvertAll(cost => cost.Clone());
        copy.Durations = Durations.ConvertAll(duration => duration.Clone());

        return copy;
    }
}
