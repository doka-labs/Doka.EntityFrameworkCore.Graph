namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Creates an independent edge using the actual mapped native key producer.</summary>
    /// <param name="structure">The explicit original-edge structure.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The exact inserted edge reference, independent of endpoint equality.</returns>
    public Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> CreateEdgeAsync(
        EdgeInput<TNodeKey> structure,
        CancellationToken cancellationToken
    )
    {
        RequireNamed();

        return Binding
            .ResolveExecutor()
            .ExecuteCreateAsync(
                new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(Binding, structure),
                cancellationToken);
    }
}
