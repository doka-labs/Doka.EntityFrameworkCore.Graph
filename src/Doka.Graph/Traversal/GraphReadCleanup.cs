namespace Doka.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Combines concrete owner cleanup failures without replacing the original operation failure.</summary>
internal static class GraphReadCleanup
{
    /// <summary>Attempts asynchronous owner disposal, retaining the original exception objects.</summary>
    internal static async ValueTask<Exception?> CaptureAsync(
        IAsyncDisposable? owner,
        Exception? primary
    )
    {
        if (owner is null)
        {
            return primary;
        }

        try
        {
            await owner
                .DisposeAsync()
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            if (cleanup is GraphBudgetExceededException budget)
            {
                budget.MarkCleanupOrigin();
            }

            return Combine(primary, cleanup);
        }

        return primary;
    }

    /// <summary>Attempts synchronous owner disposal even when another owner already failed.</summary>
    internal static Exception? Capture(
        IDisposable? owner,
        Exception? primary
    )
    {
        try
        {
            owner?.Dispose();
        }
        catch (Exception cleanup)
        {
            if (cleanup is GraphBudgetExceededException budget)
            {
                budget.MarkCleanupOrigin();
            }

            return Combine(primary, cleanup);
        }

        return primary;
    }

    /// <summary>Retains both failures, or the original single failure without a replacement wrapper.</summary>
    internal static Exception Combine(
        Exception? primary,
        Exception cleanup
    ) => primary is null
        ? cleanup
        : new AggregateException(primary, cleanup);

    /// <summary>Attempts accounting release without hiding a previous failure or skipping later owners.</summary>
    internal static Exception? Release(
        GraphExecutionScope execution,
        long count,
        Exception? primary,
        GraphRetainedRole role = GraphRetainedRole.Unclassified
    )
    {
        try
        {
            execution.Release(count, role);
        }
        catch (Exception cleanup)
        {
            return Combine(primary, cleanup);
        }

        return primary;
    }

    /// <summary>Preserves primary and grouped-release failure without publishing partial role releases.</summary>
    internal static Exception? ReleaseMany(
        GraphExecutionScope execution,
        ReadOnlySpan<GraphRetainedRelease> releases,
        Exception? primary
    )
    {
        try
        {
            execution.ReleaseMany(releases);
        }
        catch (Exception cleanup)
        {
            return Combine(primary, cleanup);
        }

        return primary;
    }

    /// <summary>Rethrows a captured original failure with its original stack.</summary>
    internal static void Throw(
        Exception? failure
    )
    {
        if (failure is not null)
        {
            ExceptionDispatchInfo
                .Capture(failure)
                .Throw();
        }
    }
}
