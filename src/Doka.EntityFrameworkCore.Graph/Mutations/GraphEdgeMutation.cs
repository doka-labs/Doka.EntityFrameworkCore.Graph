namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Addresses one logical edge while retaining any complete-reference operand until execution.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural or independent logical edge-key type.</typeparam>
public sealed partial class GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly TEdgeKey _key;
    private readonly GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> _referenceOperand;

    internal GraphEdgeMutation(
        GraphMutationBinding<TGraphKey> binding,
        TEdgeKey key,
        GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> referenceOperand
    )
    {
        Binding = binding;
        _key = key;
        _referenceOperand = referenceOperand;
    }

    internal GraphMutationBinding<TGraphKey> Binding { get; }

    /// <summary>Ensures the logical edge and claimed structure without updating existing data.</summary>
    /// <param name="structure">The claimed structure, independent of descriptive reference endpoints.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>A single logical addition or already-present receipt.</returns>
    public Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> EnsureAsync(
        EdgeInput<TNodeKey> structure,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = CreateAddRequest(structure);

        return Binding
            .ResolveExecutor()
            .ExecuteAddAsync(request, cancellationToken);
    }

    /// <summary>Removes this logical edge or reports ordinary absence after all binding checks.</summary>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The requested logical key with removed or already-absent outcome.</returns>
    public Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>> RemoveAsync(
        CancellationToken cancellationToken
    ) => ExecuteRemoveAsync(null, cancellationToken);

    /// <summary>Lets the Host withdraw its feature rows before Graph removes the protected edge.</summary>
    /// <param name="hostChange">The awaited callback that saves Host changes and leaves the edge unchanged.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The removal receipt. An absent edge skips the callback and returns already absent.</returns>
    public Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>> RemoveUsingHostAsync(
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task> hostChange,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(hostChange);

        return ExecuteRemoveAsync(hostChange, cancellationToken);
    }

    private Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteRemoveAsync(
        Func<CancellationToken, Task>? hostChange,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = CreateRemoveRequest(hostChange);

        return Binding
            .ResolveExecutor()
            .ExecuteRemoveAsync(request, cancellationToken);
    }

    /// <summary>Derives a typed claim without changing this address or erasing complete-reference provenance.</summary>
    /// <typeparam name="TData">The declared payload or nullable scalar type.</typeparam>
    /// <param name="mapping">The existing named data role.</param>
    /// <returns>A new typed addressed description.</returns>
    public GraphEdgeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData> WithData<TData>(
        GraphData<TData> mapping
    )
    {
        Binding.Validate();
        ArgumentNullException.ThrowIfNull(mapping);

        return new GraphEdgeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData>(this, mapping);
    }

    /// <summary>Inspects this operation's prerequisites without checking current edge existence.</summary>
    /// <param name="operation">The delivered addressed operation.</param>
    /// <returns>The same metadata qualification used before terminal execution.</returns>
    public GraphSupport InspectSupport(
        GraphEdgeMutationOperation operation
    )
    {
        var reference = InspectReferenceOperand();

        var support = operation switch
        {
            GraphEdgeMutationOperation.ReadVersion => GraphVersionOperations.Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                Binding,
                GraphVersionRole.Edge),
            GraphEdgeMutationOperation.ReplaceWithNew => GraphMutationExecutor
                .InspectGenerated<TGraphKey, TNodeKey, TEdgeKey>(Binding),
            _ => GraphMutationExecutor.Inspect<TGraphKey, TNodeKey, TEdgeKey>(Binding, operation),
        };

        return GraphQueryQualification.Combine(support, reference);
    }

    internal GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> CreateAddRequest(
        EdgeInput<TNodeKey> structure
    )
    {
        ValidateOperand();
        _ = Binding.ResolveKind(structure);

        return new GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, _key, structure, _referenceOperand);
    }

    internal GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> CreateRemoveRequest(
        Func<CancellationToken, Task>? hostChange = null
    )
    {
        ValidateOperand();

        return hostChange is null
            ? new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, _key, _referenceOperand)
            : new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>.WithHost(
                Binding,
                _key,
                _referenceOperand,
                hostChange);
    }

    internal void ValidateOperand()
    {
        Binding.Validate();

        // WHY: Building an immutable request must not run key converters. The common terminal
        // rechecks the full instance once before invoking its qualified native executor.
        Binding.RequireDomainCompatible(_referenceOperand);
    }

    internal GraphSupport InspectReferenceOperand()
    {
        Binding.Validate();

        return Binding.InspectReference(_referenceOperand);
    }
}
