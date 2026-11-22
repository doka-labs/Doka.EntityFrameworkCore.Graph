namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Provides anonymous structural-edge conveniences only for simple-edge key writers.</summary>
[PublicAPI]
public static class GraphMutationExtensions
{
    /// <summary>Ensures a simple edge addressed by its complete endpoints and structural kind.</summary>
    /// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
    /// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
    /// <param name="writer">The simple-edge writer.</param>
    /// <param name="structure">The explicitly claimed original-edge structure.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The same typed logical receipt as addressed Ensure.</returns>
    public static Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>>
        AddEdgeAsync<TGraphKey, TNodeKey>(
            this GraphMutationWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> writer,
            EdgeInput<TNodeKey> structure,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(writer);
        cancellationToken.ThrowIfCancellationRequested();
        var kind = writer.Binding.ResolveKind(structure);

        return writer
            .Edge(structure.Source, structure.Target, kind)
            .EnsureAsync(structure, cancellationToken);
    }

    /// <summary>Ensures a simple edge in a fixed-direction definition through the structure-based terminal.</summary>
    /// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
    /// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
    /// <param name="writer">The simple-edge writer.</param>
    /// <param name="source">The complete source key.</param>
    /// <param name="target">The complete target key.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>One logical addition or already-present receipt.</returns>
    public static Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>>
        AddEdgeAsync<TGraphKey, TNodeKey>(
            this GraphMutationWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> writer,
            TNodeKey source,
            TNodeKey target,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull => writer.AddEdgeAsync(new EdgeInput<TNodeKey>(source, target), cancellationToken);

    /// <summary>Addresses a simple edge without sorting or hashing its endpoint representation.</summary>
    /// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
    /// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
    /// <param name="writer">The simple-edge writer.</param>
    /// <param name="source">The complete source or first supplied undirected endpoint.</param>
    /// <param name="target">The complete target or second supplied undirected endpoint.</param>
    /// <param name="kind">An explicit kind, required for mixed definitions.</param>
    /// <returns>A structural key description preserving the supplied orientation.</returns>
    public static GraphEdgeMutation<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> Edge<TGraphKey, TNodeKey>(
        this GraphMutationWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> writer,
        TNodeKey source,
        TNodeKey target,
        EdgeKind? kind = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Binding.Validate();
        var resolved = writer.Binding.ResolveKind(new EdgeInput<TNodeKey>(source, target, kind));

        return writer.Edge(new SimpleEdgeKey<TNodeKey>(source, target, resolved));
    }

    /// <summary>Ensures a simple edge with a supplied typed payload through the addressed data terminal.</summary>
    /// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
    /// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
    /// <typeparam name="TData">The declared payload or nullable scalar type.</typeparam>
    /// <param name="writer">The simple-edge data writer.</param>
    /// <param name="structure">The complete original-edge structure claim.</param>
    /// <param name="values">The explicitly supplied mapped values.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>One logical addition or matching already-present receipt.</returns>
    public static Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>>
        AddEdgeAsync<TGraphKey, TNodeKey, TData>(
            this GraphEdgeDataWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>, TData> writer,
            EdgeInput<TNodeKey> structure,
            TData values,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(writer);
        cancellationToken.ThrowIfCancellationRequested();
        writer.Binding.Validate();
        var kind = writer.Binding.ResolveKind(structure);
        var key = new SimpleEdgeKey<TNodeKey>(structure.Source, structure.Target, kind);
        var address = new GraphMutationWriter<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>(writer.Binding).Edge(key);

        return address
            .WithData(writer.Mapping)
            .EnsureAsync(structure, values, cancellationToken);
    }

    /// <summary>Ensures a simple edge through this scope's immutable mutation writer.</summary>
    /// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
    /// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
    /// <param name="scope">The complete simple graph instance.</param>
    /// <param name="source">The complete source key.</param>
    /// <param name="target">The complete target key.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The addressed ensure receipt without a second execution path.</returns>
    public static Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>>
        AddEdgeAsync<TGraphKey, TNodeKey>(
            this GraphScope<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> scope,
            TNodeKey source,
            TNodeKey target,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(scope);
        cancellationToken.ThrowIfCancellationRequested();

        return scope
            .Mutations()
            .AddEdgeAsync(source, target, cancellationToken);
    }

    /// <summary>Removes a simple edge through the same addressed unconditional removal terminal.</summary>
    /// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
    /// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
    /// <param name="scope">The complete simple graph instance.</param>
    /// <param name="source">The complete source or first undirected endpoint.</param>
    /// <param name="target">The complete target or second undirected endpoint.</param>
    /// <param name="cancellationToken">The original host cancellation signal.</param>
    /// <returns>The requested logical key and removed or already-absent outcome.</returns>
    public static Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>>
        RemoveEdgeAsync<TGraphKey, TNodeKey>(
            this GraphScope<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> scope,
            TNodeKey source,
            TNodeKey target,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(scope);
        cancellationToken.ThrowIfCancellationRequested();

        return scope
            .Mutations()
            .Edge(source, target)
            .RemoveAsync(cancellationToken);
    }
}
