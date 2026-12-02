namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Requires the actual node version and incarnation before a mutation or no-op.</summary>
    /// <param name="version">The explicitly read or imported node proof.</param>
    /// <returns>A new immutable addressed node carrying the precondition.</returns>
    public GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey> IfVersion(
        GraphNodeVersion<TGraphKey, TNodeKey> version
    )
    {
        ArgumentNullException.ThrowIfNull(version);

        return new GraphNodeMutation<TGraphKey, TNodeKey, TEdgeKey>(
            GraphVersionOperations.Bind(
                Binding,
                version.State,
                GraphVersionRole.Node),
            _key,
            _referenceOperand);
    }

    /// <summary>Reads the current proof of actual node participation in this complete graph.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>An owned node proof; absence and uninitialized proof components are rejected.</returns>
    public async Task<GraphNodeVersion<TGraphKey, TNodeKey>> ReadVersionAsync(
        CancellationToken cancellationToken
    )
    {
        Binding.RequireCompatible(_referenceOperand);

        return GraphVersionOperations.Node<TGraphKey, TNodeKey, TEdgeKey>(
            Binding,
            await GraphVersionOperations
                .ReadAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    Binding,
                    GraphVersionRole.Node,
                    GraphSourceKey.Of(_key),
                    cancellationToken)
                .ConfigureAwait(false));
    }
}
