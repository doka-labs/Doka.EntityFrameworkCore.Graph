namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphEdgeDataWriter<TGraphKey, TNodeKey, TEdgeKey, TData>
{
    /// <summary>Creates an independent edge with supplied typed creation data.</summary>
    /// <param name="structure">The explicit original-edge structure.</param>
    /// <param name="values">The explicitly supplied mapped data.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The exact inserted edge reference from native output.</returns>
    public Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> CreateEdgeAsync(
        EdgeInput<TNodeKey> structure,
        TData values,
        CancellationToken cancellationToken
    )
    {
        _writer.RequireNamed();

        return Binding
            .ResolveExecutor()
            .ExecuteCreateAsync(
                new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, structure),
                Mapping,
                values,
                cancellationToken);
    }
}
