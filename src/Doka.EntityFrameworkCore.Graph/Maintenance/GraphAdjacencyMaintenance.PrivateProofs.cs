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

public sealed partial class GraphMaintenance<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Explicitly initializes missing private proofs for the complete existing graph state.</summary>
    /// <remarks>
    /// Initialization observes current protected owners. A newly created selected private proof has no
    /// ordinary Host snapshot baseline. Complete that Host transaction before ordinary dependency reads
    /// consume the new proof. Native read-view conflicts retain their actual failure and rollback outcome.
    /// </remarks>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual initialized and preserved owner counts, independently of ordinary version tokens.</returns>
    public Task<GraphPrivateProofInitializationReceipt<TGraphKey>> InitializePrivateProofsAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Binding.HostBinding.ValidateReferenceAddress();
        var executor = Binding.ResolveExecutor() as IGraphPrivateProofInitializationExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "The selected provider does not provide protected private-proof initialization.");

        GraphQueryQualification.EnsureExecutable(
            executor.InspectPrivateProofInitializationSupport<TGraphKey, TNodeKey, TEdgeKey>(Binding));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.MaintenanceInitialize,
            Binding.Descriptor.ProviderName,
            (Executor: executor, Binding),
            static (state, operationCancellationToken) =>
                state.Executor.InitializePrivateProofsAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    state.Binding,
                    operationCancellationToken),
            null,
            cancellationToken);
    }
}

internal interface IGraphPrivateProofInitializationExecutor
{
    GraphSupport InspectPrivateProofInitializationSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    Task<GraphPrivateProofInitializationReceipt<TGraphKey>> InitializePrivateProofsAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
