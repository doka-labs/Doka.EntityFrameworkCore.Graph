namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Gets an immutable writer for this node's availability.</summary>
    public GraphAvailabilityMutation<TGraphKey, TNodeKey, TEdgeKey> Availability => new(null, this);
}
