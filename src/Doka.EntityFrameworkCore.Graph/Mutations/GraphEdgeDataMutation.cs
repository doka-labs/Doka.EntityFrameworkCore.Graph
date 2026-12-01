namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one addressed edge and its explicit typed data claim without mutable fluent selection.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural or independent logical edge-key type.</typeparam>
/// <typeparam name="TData">The declared typed payload or nullable scalar type.</typeparam>
[PublicAPI]
public sealed partial class GraphEdgeDataMutation<TGraphKey, TNodeKey, TEdgeKey, TData>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> _edge;
    private readonly GraphData<TData> _mapping;

    internal GraphEdgeDataMutation(
        GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> edge,
        GraphData<TData> mapping
    )
    {
        _edge = edge;
        _mapping = mapping;
    }

    /// <summary>Ensures the addressed logical edge with structure and matching explicitly claimed data.</summary>
    /// <param name="structure">The independent original-edge structure claim.</param>
    /// <param name="values">The supplied typed payload; omission requires the separate no-data operation.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>An addition or matching already-present receipt without implicit update or merge.</returns>
    public Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> EnsureAsync(
        EdgeInput<TNodeKey> structure,
        TData values,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = CreateAddRequest(structure, values);

        return _edge
            .Binding
            .ResolveExecutor()
            .ExecuteAddAsync(request, cancellationToken);
    }

    /// <summary>Inspects the addressed typed ensure without evaluating any payload getter.</summary>
    /// <param name="operation">The typed data terminal, which must be Ensure.</param>
    /// <returns>The same metadata qualification used by this typed terminal.</returns>
    public GraphSupport InspectSupport(
        GraphEdgeMutationOperation operation
    )
    {
        if (operation is GraphEdgeMutationOperation.ReadVersion)
        {
            return _edge.InspectSupport(operation);
        }

        if (operation is not (GraphEdgeMutationOperation.Ensure
            or GraphEdgeMutationOperation.ReplaceWithNamed
            or GraphEdgeMutationOperation.ReplaceWithNew))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var reference = _edge.InspectReferenceOperand();

        var support = operation is GraphEdgeMutationOperation.ReplaceWithNew
            ? GraphMutationExecutor.InspectGenerated<TGraphKey, TNodeKey, TEdgeKey>(
                _edge.Binding,
                _mapping.Name,
                typeof(TData))
            : GraphMutationExecutor.Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                _edge.Binding,
                operation,
                _mapping.Name,
                typeof(TData));

        return GraphQueryQualification.Combine(support, reference);
    }

    internal GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> CreateAddRequest(
        EdgeInput<TNodeKey> structure,
        TData values
    ) => new(_edge.CreateAddRequest(structure), _mapping, values);
}
