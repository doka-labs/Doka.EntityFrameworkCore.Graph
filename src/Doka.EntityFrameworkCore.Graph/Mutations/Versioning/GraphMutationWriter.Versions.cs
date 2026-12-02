namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Imports an owned edge proof for this definition and store without reading its current state.</summary>
    /// <param name="json">The complete versioned UTF-8 JSON buffer.</param>
    /// <returns>A typed edge proof whose current address and incarnation are checked at execution.</returns>
    /// <exception cref="GraphException">
    /// The proof is malformed or belongs to another role, definition or store
    /// (<see cref="GraphErrorCode.InvalidVersionProof" />).
    /// </exception>
    public GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey> ImportEdgeVersion(
        ReadOnlyMemory<byte> json
    )
    {
        Binding.Validate();

        return GraphVersionOperations.Edge<TGraphKey, TNodeKey, TEdgeKey>(
            Binding,
            GraphVersionTransport.Import(json, GraphVersionRole.Edge, Binding.HostBinding.ReferenceDomain));
    }

    /// <summary>Imports an owned node proof for this definition and store without reading its current state.</summary>
    /// <param name="json">The complete versioned UTF-8 JSON buffer.</param>
    /// <returns>A typed node proof checked against the actual address and incarnation at execution.</returns>
    /// <exception cref="GraphException">
    /// The proof is malformed or belongs to another role, definition or store
    /// (<see cref="GraphErrorCode.InvalidVersionProof" />).
    /// </exception>
    public GraphNodeVersion<TGraphKey, TNodeKey> ImportNodeVersion(
        ReadOnlyMemory<byte> json
    )
    {
        Binding.Validate();

        return GraphVersionOperations.Node<TGraphKey, TNodeKey, TEdgeKey>(
            Binding,
            GraphVersionTransport.Import(json, GraphVersionRole.Node, Binding.HostBinding.ReferenceDomain));
    }

    /// <summary>Imports an owned instance proof for this definition and store.</summary>
    /// <param name="json">The complete versioned UTF-8 JSON buffer.</param>
    /// <returns>A typed instance proof checked against current native state at execution.</returns>
    /// <exception cref="GraphException">
    /// The proof is malformed or belongs to another role, definition or store
    /// (<see cref="GraphErrorCode.InvalidVersionProof" />).
    /// </exception>
    public GraphInstanceVersion<TGraphKey> ImportInstanceVersion(
        ReadOnlyMemory<byte> json
    )
    {
        Binding.Validate();

        return GraphVersionOperations.Instance<TGraphKey, TNodeKey, TEdgeKey>(
            Binding,
            GraphVersionTransport.Import(json, GraphVersionRole.Instance, Binding.HostBinding.ReferenceDomain));
    }

    /// <summary>Requires the supplied current instance proof before any described mutation or no-op.</summary>
    /// <param name="version">The explicitly read or imported complete instance proof.</param>
    /// <returns>A new immutable writer carrying the precondition.</returns>
    public GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey> IfVersion(
        GraphInstanceVersion<TGraphKey> version
    )
    {
        ArgumentNullException.ThrowIfNull(version);

        return new GraphMutationWriter<TGraphKey, TNodeKey, TEdgeKey>(
            GraphVersionOperations.Bind(
                Binding,
                version.State,
                GraphVersionRole.Instance));
    }

    /// <summary>Reads a current instance proof in the actual qualified Host transaction.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>An owned instance proof without transferring Host transaction ownership.</returns>
    public async Task<GraphInstanceVersion<TGraphKey>> ReadVersionAsync(
        CancellationToken cancellationToken
    ) => GraphVersionOperations.Instance<TGraphKey, TNodeKey, TEdgeKey>(
        Binding,
        await GraphVersionOperations
            .ReadAsync<TGraphKey, TNodeKey, TEdgeKey>(
                Binding,
                GraphVersionRole.Instance,
                null,
                cancellationToken)
            .ConfigureAwait(false));
}
