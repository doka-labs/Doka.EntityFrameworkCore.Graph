namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Selects a qualified set of original edge references for atomic deletion.</summary>
    /// <param name="predicate">The native reference predicate defining this selection.</param>
    /// <returns>An immutable edge deletion description.</returns>
    public GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> EdgesWhere(
        Expression<Func<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>, bool>> predicate
    )
    {
        Binding.Validate();
        ArgumentNullException.ThrowIfNull(predicate);

        return new GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey>(Binding, predicate, []);
    }
}

/// <summary>Retains native reference and mapped Host data predicates for one atomic deletion.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete edge key.</typeparam>
[PublicAPI]
public sealed class GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    internal GraphEdgeSelection(
        GraphMutationBinding<TGraphKey> binding,
        Expression<Func<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>, bool>> predicate,
        IReadOnlyList<GraphTraversalDataPredicate> dataPredicates
    )
    {
        Binding = binding;
        Predicate = predicate;
        DataPredicates = dataPredicates;
    }

    internal GraphMutationBinding<TGraphKey> Binding { get; }
    internal Expression<Func<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>, bool>> Predicate { get; }
    internal IReadOnlyList<GraphTraversalDataPredicate> DataPredicates { get; }

    /// <summary>Adds one SQL-side predicate over a mapped Host edge source.</summary>
    /// <typeparam name="TEntity">The mapped edge entity type.</typeparam>
    /// <param name="predicate">The qualified Host data predicate.</param>
    /// <returns>A new selection preserving previous conditions.</returns>
    public GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> WhereData<TEntity>(
        Expression<Func<TEntity, bool>> predicate
    )
        where TEntity : class
    {
        Binding.Validate();
        ArgumentNullException.ThrowIfNull(predicate);

        return new GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey>(
            Binding,
            Predicate,
            [.. DataPredicates, new GraphTraversalDataPredicate(typeof(TEntity), predicate)]);
    }

    /// <summary>Inspects selection prerequisites without reading or deleting originals.</summary>
    /// <returns>The common and native deletion qualification.</returns>
    public GraphSupport InspectSupport() => GraphQueryQualification.Combine(
        GraphMutationExecutor.Inspect<TGraphKey, TNodeKey, TEdgeKey>(Binding, GraphEdgeMutationOperation.Remove),
        GraphQueryQualification.Inspect(CreateReadRequest()));

    internal GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> CreateReadRequest() => new(
        new GraphExecutionBinding<TGraphKey>(Binding.HostBinding, Binding.Graph, Binding.Options),
        GraphSetKind.Edges,
        [],
        null,
        false,
        Binding.ExplicitStructural,
        [],
        [Predicate],
        [],
        DataPredicates);

    /// <summary>Freezes the qualified selection and deletes it under one actual atomic boundary.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The exact number of removed original edge identities.</returns>
    public Task<GraphRemoveBatchReceipt> RemoveAsync(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Binding.HostBinding.ValidateReferenceAddress();
        GraphQueryQualification.EnsureExecutable(InspectSupport());

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Bulk,
            Binding.Descriptor.ProviderName,
            this,
            static (state, operationCancellationToken) => state
                .Binding
                .ResolveExecutor()
                .ExecuteSelectionAsync(
                    state,
                    operationCancellationToken),
            null,
            cancellationToken);
    }
}

internal abstract partial class GraphMutationExecutor
{
    internal abstract Task<GraphRemoveBatchReceipt> ExecuteSelectionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeSelection<TGraphKey, TNodeKey, TEdgeKey> selection,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;
}
