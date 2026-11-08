namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor
{
    /// <summary>Adopts the acquired resource or completes mandatory failure disposal without forward
    /// cancellation.</summary>
    internal async ValueTask<T> OwnAsync<T>(
        T resource
    )
        where T : IAsyncDisposable
    {
        var frame = _active
            ?? throw GraphRelationalMutationRows.Invariant(
                "A mutation resource has no owning native frame.");

        var retained = false;

        try
        {
            frame.Store.Execution.Retain(1);
            retained = true;
            (frame.Resources ??= []).Add(resource);

            return resource;
        }
        catch (Exception primary)
        {
            if (retained)
            {
                frame.Store.Execution.Release(1);
            }

            try
            {
                await resource
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                frame.Store.Boundary.RecordCleanup(cleanup);
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    internal async ValueTask RecordDirectAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphDirectEdgeChangeKind kind,
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> edge,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var frame = _active
            ?? throw GraphRelationalMutationRows.Invariant(
                "A direct edge change has no actual mutation frame.");

        if (frame.Direct is GraphRelationalEffectRelation<TGraphKey, TNodeKey, TEdgeKey> effects)
        {
            await effects
                .RecordDirectAsync(
                    new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                        frame.Completed,
                        kind,
                        edge),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
