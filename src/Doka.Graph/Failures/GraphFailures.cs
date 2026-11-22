namespace Doka.Graph;

/// <summary>Inspects graph-owned metadata on the original exception without wrapping or handling the failure.</summary>
[PublicAPI]
public static class GraphFailures
{
    // WHY: Exception.Data is a Host-owned virtual callback and may throw or expose a read-only
    // dictionary. Failure-only weak identity keys avoid that callback without rooting exceptions.
    private static readonly ConditionalWeakTable<Exception, GraphFailureInfo> s_annotations = new();

    /// <summary>Gets attached information from a completed outer graph boundary, when available.</summary>
    /// <param name="exception">The original exception propagated by the failed graph operation.</param>
    /// <returns>Attached graph failure information, or null without a safe-continuation promise.</returns>
    /// <remarks>
    /// This method performs no IO, rollback or inner-exception search. An unfinished callback is not a
    /// completed boundary. Old metadata on a reused or subsequently rethrown exception is not evidence
    /// of the current host transaction state; inspect it in the context of the failed operation.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="exception" /> is null.</exception>
    public static GraphFailureInfo? Inspect(
        Exception exception
    )
    {
        ArgumentNullException.ThrowIfNull(exception);

        return s_annotations.TryGetValue(exception, out var info)
            ? info
            : null;
    }

    /// <summary>Publishes final facts on the unchanged primary after the entire outer boundary completes.</summary>
    /// <remarks>
    /// Inner helpers collect facts; the owner calls this after all required rollback and cleanup.
    /// Reusing an exception replaces its annotation without changing previously captured snapshots.
    /// This operation does not perform rollback or replace the owner's original rethrow.
    /// </remarks>
    internal static void AttachCompletedBoundary(
        Exception exception,
        GraphRollbackDisposition disposition,
        IReadOnlyList<Exception> cleanupFailures
    )
    {
        ArgumentNullException.ThrowIfNull(exception);
        var info = new GraphFailureInfo(disposition, cleanupFailures);
        s_annotations.AddOrUpdate(exception, info);
    }

    /// <summary>Adds online facts, preserving only explicitly supplied current-phase boundary evidence.</summary>
    internal static void AttachOnlineBoundary(
        Exception exception,
        GraphOnlineRebuildFailure online,
        IReadOnlyList<Exception> additionalCleanupFailures,
        GraphFailureInfo? currentPhaseBoundary = null
    )
    {
        ArgumentNullException.ThrowIfNull(exception);
        ArgumentNullException.ThrowIfNull(online);

        // WHY: The Host can reuse an already annotated exception in another callback. Only facts
        // explicitly captured at this invocation's failed native phase may survive as its disposition.
        var previous = currentPhaseBoundary;
        var failures = previous?.CleanupFailures ?? [];
        var combined = new Exception[checked(failures.Count + additionalCleanupFailures.Count)];

        for (var index = 0; index < failures.Count; index++)
        {
            combined[index] = failures[index];
        }

        for (var index = 0; index < additionalCleanupFailures.Count; index++)
        {
            combined[failures.Count + index] = additionalCleanupFailures[index];
        }

        s_annotations.AddOrUpdate(
            exception,
            new GraphFailureInfo(
                previous?.Disposition
                ?? GraphRollbackDisposition.Unknown,
                combined,
                online));
    }
}
