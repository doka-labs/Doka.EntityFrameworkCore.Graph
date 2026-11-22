namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Controls the explicitly mapped storage and publication lifecycle of one named ordered index.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TSortKey">The declared scalar or composite sort-key type.</typeparam>
[PublicAPI]
public sealed class GraphOrderedIndexAccess<TGraphKey, TNodeKey, TSortKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private readonly GraphNodeIndexBinding<TGraphKey, TNodeKey> _binding;
    private readonly GraphMutationBinding<TGraphKey> _mutation;

    internal GraphOrderedIndexAccess(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphMutationBinding<TGraphKey> mutation
    )
    {
        _binding = binding;
        _mutation = mutation;
    }

    /// <summary>Inspects lifecycle support without opening a connection or reading index data.</summary>
    /// <param name="operation">The exact lifecycle operation.</param>
    /// <returns>The mapped provider's remaining prerequisites.</returns>
    public GraphSupport InspectSupport(
        GraphNodeIndexOperation operation
    ) => GraphNodeIndexSupport.Inspect(_binding, _mutation, operation);

    /// <summary>Builds and atomically publishes a complete generation while retaining existing readers.</summary>
    /// <param name="cancellationToken">Cancels source capture, construction, and publication.</param>
    /// <returns>The newly published complete generation.</returns>
    /// <remarks>Publication borrows the Host transaction; it never commits or saves Host entries.</remarks>
    public Task<GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>> RefreshAsync(
        CancellationToken cancellationToken
    ) => GraphOperationDiagnostics.RunAsync(
        GraphTelemetryOperation.IndexRefresh,
        _binding.Execution.Descriptor.ProviderName,
        this,
        static (access, operationCancellationToken) =>
            GraphNodeIndexAccessOperations<TGraphKey, TNodeKey>.RefreshAsync(
                access._binding,
                access._mutation,
                GraphNodeIndexGenerationBuilder<TGraphKey, TNodeKey>.BuildOrderedAsync<TSortKey>,
                static snapshot => snapshot.Invalidate(),
                operationCancellationToken),
        null,
        cancellationToken);

    /// <summary>Opens the initialized generation without implicitly renewing a fixed index.</summary>
    /// <param name="cancellationToken">Cancels generation resolution and live-view catch-up.</param>
    /// <returns>A reader bound to one complete generation.</returns>
    public Task<GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>> OpenAsync(
        CancellationToken cancellationToken
    ) => GraphOperationDiagnostics.RunAsync(
        GraphTelemetryOperation.IndexOpen,
        _binding.Execution.Descriptor.ProviderName,
        this,
        static (access, operationCancellationToken) =>
            GraphNodeIndexAccessOperations<TGraphKey, TNodeKey>.OpenAsync(
                access._binding,
                GraphNodeIndexGenerationBuilder<TGraphKey, TNodeKey>.BuildOrderedAsync<TSortKey>,
                static (binding, generation) => new GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>(
                    binding,
                    generation,
                    GraphNodeIndexGenerationBuilder<TGraphKey, TNodeKey>.NodeOrder(binding)),
                static (binding, snapshot) => snapshot.Rebind(binding),
                operationCancellationToken),
        null,
        cancellationToken);

    /// <summary>Explicitly removes a nonactive persisted generation after its readers have been quiesced.</summary>
    /// <param name="generation">The generation to retire.</param>
    /// <param name="cancellationToken">Cancels protected retirement.</param>
    /// <returns>The retirement operation.</returns>
    public Task RetireAsync(
        Guid generation,
        CancellationToken cancellationToken
    ) => GraphOperationDiagnostics.RunAsync(
        GraphTelemetryOperation.IndexRetire,
        _binding.Execution.Descriptor.ProviderName,
        (Access: this, Generation: generation),
        static (state, operationCancellationToken) =>
            GraphNodeIndexAccessOperations<TGraphKey, TNodeKey>.RetireAsync(
                state.Access._binding,
                state.Access._mutation,
                state.Generation,
                operationCancellationToken),
        cancellationToken);

    /// <summary>Ends active publication without deleting business nodes or relationships.</summary>
    /// <param name="cancellationToken">Cancels protected removal.</param>
    /// <returns>The removal operation.</returns>
    public Task DropAsync(
        CancellationToken cancellationToken
    ) => GraphOperationDiagnostics.RunAsync(
        GraphTelemetryOperation.IndexDrop,
        _binding.Execution.Descriptor.ProviderName,
        this,
        static (access, operationCancellationToken) =>
            GraphNodeIndexAccessOperations<TGraphKey, TNodeKey>.DropAsync(
                access._binding,
                access._mutation,
                operationCancellationToken),
        cancellationToken);
}
