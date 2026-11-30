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

public sealed partial class GraphInstanceMutation<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Requires this complete instance's current version and incarnation before any terminal.</summary>
    /// <param name="version">The explicitly read or imported instance proof.</param>
    /// <returns>A new immutable instance description carrying the precondition.</returns>
    public GraphInstanceMutation<TGraphKey, TNodeKey, TEdgeKey> IfVersion(
        GraphInstanceVersion<TGraphKey> version
    )
    {
        ArgumentNullException.ThrowIfNull(version);

        return new GraphInstanceMutation<TGraphKey, TNodeKey, TEdgeKey>(
            GraphVersionOperations.Bind(
                Binding,
                version.State,
                GraphVersionRole.Instance));
    }

    /// <summary>Reads the current complete instance proof under the actual qualified Host scope.</summary>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>An owned instance proof without an outer-commit claim.</returns>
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
