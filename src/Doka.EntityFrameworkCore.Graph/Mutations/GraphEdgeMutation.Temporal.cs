namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Gets an immutable writer for this edge's availability.</summary>
    public GraphAvailabilityMutation<TGraphKey, TNodeKey, TEdgeKey> Availability => new(this, null);

    /// <summary>Selects the named duration authority for atomic replacement.</summary>
    /// <param name="mapping">The declared duration role.</param>
    /// <returns>An immutable addressed duration writer.</returns>
    public GraphEdgeDurationMutation<TGraphKey, TNodeKey, TEdgeKey> WithDurations(
        GraphDurations mapping
    )
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ValidateOperand();

        return new GraphEdgeDurationMutation<TGraphKey, TNodeKey, TEdgeKey>(this, mapping);
    }
}
