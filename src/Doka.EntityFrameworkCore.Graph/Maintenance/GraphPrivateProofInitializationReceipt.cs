namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports explicit protected initialization of existing state without exporting a mutation token.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
[PublicAPI]
public sealed class GraphPrivateProofInitializationReceipt<TGraphKey>
    where TGraphKey : notnull
{
    internal GraphPrivateProofInitializationReceipt(
        GraphReference<TGraphKey> graph,
        long initialized,
        long existing
    )
    {
        Graph = graph;
        InitializedOwners = GraphCount.Exact(initialized);
        ExistingOwners = GraphCount.Exact(existing);
        Observation = new GraphMaintenanceObservation(
            GraphMaintenanceReadBasis.QualifiedWriteScope,
            "Existing owners were inspected under native write protection; selected private proofs were verified.");
    }

    /// <summary>Gets the complete initialized graph instance.</summary>
    public GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the exact number of private owners inserted by this operation.</summary>
    public GraphCount InitializedOwners { get; }

    /// <summary>Gets the exact number of already initialized owners preserved by this operation.</summary>
    public GraphCount ExistingOwners { get; }

    /// <summary>Gets the actual native observation without claiming the Host's outer commit.</summary>
    public GraphMaintenanceObservation Observation { get; }
}
