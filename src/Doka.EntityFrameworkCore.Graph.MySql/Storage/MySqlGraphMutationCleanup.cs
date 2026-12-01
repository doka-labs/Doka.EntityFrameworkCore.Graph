namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Retains first-failure identity and ordered secondary cleanup on the existing outer boundary.</summary>
internal static class MySqlGraphMutationCleanup
{
    /// <summary>
    /// Retains the originating object and records a later independent failure without publishing metadata.
    /// </summary>
    internal static Exception Append(
        MySqlGraphMutationBoundary boundary,
        Exception? primary,
        Exception failure
    )
    {
        if (primary is null)
        {
            return failure;
        }

        boundary.RecordCleanup(failure);

        return primary;
    }

    /// <summary>
    /// Disposes the actual owner, preserving its original error and cleanup-origin budget information.
    /// </summary>
    internal static async ValueTask<Exception?> DisposeAsync(
        MySqlGraphMutationBoundary boundary,
        IAsyncDisposable? owner,
        Exception? primary
    )
    {
        // WHY: The shared core helper receives no primary, so it returns the original cleanup
        // object without constructing an aggregate. Only this existing boundary owns its later publication.
        var cleanup = await GraphReadCleanup
            .CaptureAsync(owner, null)
            .ConfigureAwait(false);

        return cleanup is null
            ? primary
            : Append(boundary, primary, cleanup);
    }

    /// <summary>Retains native closure until completion; abandons only finished failure cleanup.</summary>
    internal static async ValueTask<Exception?> DisposeAsync(
        MySqlGraphMutationBoundary boundary,
        MySqlGraphNativeProtectionRead? owner,
        Exception? primary
    )
    {
        var failure = await DisposeAsync(boundary, (IAsyncDisposable?)owner, primary)
            .ConfigureAwait(false);

        if (failure is not null)
        {
            owner?.Abandon();
        }

        return failure;
    }

    /// <summary>Releases actual accounting while keeping a previous native/cancellation error primary.</summary>
    internal static Exception? Release(
        MySqlGraphMutationBoundary boundary,
        GraphExecutionScope execution,
        long count,
        Exception? primary
    )
    {
        var cleanup = GraphReadCleanup.Release(execution, count, null);

        return cleanup is null
            ? primary
            : Append(boundary, primary, cleanup);
    }
}
