namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes named-edge additions carrying a declared typed data claim.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The structural or independent logical edge-key type.</typeparam>
/// <typeparam name="TData">The declared typed payload or nullable scalar type.</typeparam>
[PublicAPI]
public sealed partial class GraphEdgeDataWriter<TGraphKey, TNodeKey, TEdgeKey, TData>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> _writer;

    internal GraphEdgeDataWriter(
        GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> writer,
        GraphData<TData> mapping
    )
    {
        _writer = writer;
        Mapping = mapping;
    }

    internal GraphMutationBinding<TGraphKey> Binding => _writer.Binding;
    internal GraphData<TData> Mapping { get; }

    /// <summary>Ensures an explicitly named multigraph edge and explicitly supplied mapped values.</summary>
    /// <param name="key">The independent logical edge key.</param>
    /// <param name="structure">The separately claimed original-edge structure.</param>
    /// <param name="values">The supplied typed claim; defaults and declared nullable null remain supplied.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>An addition or matching already-present receipt; differing data is a conflict.</returns>
    public Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> AddNamedEdgeAsync(
        TEdgeKey key,
        EdgeInput<TNodeKey> structure,
        TData values,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        _writer.RequireNamed();

        return _writer
            .Edge(key)
            .WithData(Mapping)
            .EnsureAsync(structure, values, cancellationToken);
    }

    /// <summary>Inspects mapping and typed data without evaluating values or opening a session.</summary>
    /// <param name="operation">The delivered writer operation.</param>
    /// <returns>The accumulated common and native metadata qualification.</returns>
    public GraphSupport InspectSupport(
        GraphMutationOperation operation
    )
    {
        return operation switch
        {
            GraphMutationOperation.EnsureEdge => GraphMutationExecutor.Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                Binding,
                GraphEdgeMutationOperation.Ensure,
                Mapping.Name,
                typeof(TData)),
            GraphMutationOperation.CreateEdge => GraphMutationExecutor.InspectGenerated<TGraphKey, TNodeKey, TEdgeKey>(
                Binding,
                Mapping.Name,
                typeof(TData)),

            // WHY: Typed edge-data inspection cannot qualify node participation or an atomic group's callback.
            GraphMutationOperation.EnsureNode or GraphMutationOperation.AtomicGroup =>
                throw new ArgumentOutOfRangeException(nameof(operation)),
            _ => throw new ArgumentOutOfRangeException(nameof(operation)),
        };
    }
}
