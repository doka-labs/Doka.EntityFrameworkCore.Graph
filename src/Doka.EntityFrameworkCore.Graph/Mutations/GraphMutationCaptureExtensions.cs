namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Executes one fixed-direction simple edge operation with the requested group effects.</summary>
[PublicAPI]
public static class GraphMutationCaptureExtensions
{
    /// <summary>Provides single-edge writes for a simple graph with a fixed edge direction.</summary>
    /// <remarks>
    /// Each operation shares the full group boundary. The requested edge alone never
    /// establishes a complete reachability delta when indirect changes are possible.
    /// </remarks>
    /// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
    /// <typeparam name="TNodeKey">The complete node-key type.</typeparam>
    /// <param name="capture">The direct changes, reachability delta, or both to capture.</param>
    extension<TGraphKey, TNodeKey>(
        GraphMutationCapture<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>> capture
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        /// <summary>Ensures one simple edge and hands the requested effects to an awaited consumer.</summary>
        /// <param name="source">The source or first undirected endpoint.</param>
        /// <param name="target">The target or second undirected endpoint.</param>
        /// <param name="consume">Reads borrowed effects before group completion. Failure aborts the group.</param>
        /// <param name="cancellationToken">Cancels forward execution.</param>
        /// <returns>The addition or already-present receipt. The host still owns the transaction.</returns>
        public async Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>>
            AddEdgeAsync(
                TNodeKey source,
                TNodeKey target,
                Func<GraphMutationEffects<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>,
                    CancellationToken, Task> consume,
                CancellationToken cancellationToken
            )
        {
            ArgumentNullException.ThrowIfNull(capture);
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(target);
            Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>>? operation = null;

            // WHY: The group awaits the child and the consumer. Reuse the completed child task
            // for its typed result only after group success, without a second async callback.
            await capture
                .ExecuteAsync(
                    (writer, writeCancellationToken) => operation = writer
                        .AddEdgeAsync(source, target, writeCancellationToken),
                    consume,
                    cancellationToken)
                .ConfigureAwait(false);

            return await (operation ?? throw new InvalidOperationException("The group omitted its edge addition."))
                .ConfigureAwait(false);
        }

        /// <summary>Removes one simple edge and hands the requested effects to an awaited consumer.</summary>
        /// <param name="source">The source or first undirected endpoint.</param>
        /// <param name="target">The target or second undirected endpoint.</param>
        /// <param name="consume">Reads borrowed effects before group completion. Failure aborts the group.</param>
        /// <param name="cancellationToken">Cancels forward execution.</param>
        /// <returns>The removal or already-absent receipt. The host still owns the transaction.</returns>
        public async Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>>
            RemoveEdgeAsync(
                TNodeKey source,
                TNodeKey target,
                Func<GraphMutationEffects<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>,
                    CancellationToken, Task> consume,
                CancellationToken cancellationToken
            )
        {
            ArgumentNullException.ThrowIfNull(capture);
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(source);
            ArgumentNullException.ThrowIfNull(target);
            Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, SimpleEdgeKey<TNodeKey>>>? operation = null;

            // WHY: The group awaits the child and the consumer. Reuse the completed child task
            // for its typed result only after group success, without a second async callback.
            await capture
                .ExecuteAsync(
                    (writer, writeCancellationToken) => operation = writer
                        .Edge(source, target)
                        .RemoveAsync(writeCancellationToken),
                    consume,
                    cancellationToken)
                .ConfigureAwait(false);

            return await (operation ?? throw new InvalidOperationException("The group omitted its edge removal."))
                .ConfigureAwait(false);
        }
    }
}
