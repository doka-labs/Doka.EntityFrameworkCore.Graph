namespace Doka.EntityFrameworkCore.Graph;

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
