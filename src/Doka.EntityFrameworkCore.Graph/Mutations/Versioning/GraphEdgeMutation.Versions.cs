namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Requires this complete edge's current version and incarnation, including before a no-op.</summary>
    /// <param name="version">The explicit owned edge proof.</param>
    /// <returns>A new immutable addressed edge carrying the precondition.</returns>
    public GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey> IfVersion(
        GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey> version
    )
    {
        ArgumentNullException.ThrowIfNull(version);

        return new GraphEdgeMutation<TGraphKey, TNodeKey, TEdgeKey>(
            GraphVersionOperations.Bind(
                Binding,
                version.State,
                GraphVersionRole.Edge),
            _key,
            _referenceOperand);
    }

    /// <summary>Reads the actual current original-edge proof without exporting an entity or context.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>An owned edge proof; absence and uninitialized proofs are rejected.</returns>
    public async Task<GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey>> ReadVersionAsync(
        CancellationToken cancellationToken
    )
    {
        ValidateOperand();
        Binding.RequireCompatible(_referenceOperand);

        return GraphVersionOperations.Edge<TGraphKey, TNodeKey, TEdgeKey>(
            Binding,
            await GraphVersionOperations
                .ReadAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    Binding,
                    GraphVersionRole.Edge,
                    GraphSourceKey.Of(_key),
                    cancellationToken)
                .ConfigureAwait(false));
    }
}
