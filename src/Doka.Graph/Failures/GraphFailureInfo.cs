namespace Doka.Graph;

/// <summary>Provides immutable metadata from a completed outer graph failure boundary.</summary>
/// <remarks>
/// The metadata owns no context, connection or transaction; cleanup exceptions retain their identities.
/// </remarks>
public sealed class GraphFailureInfo
{
    /// <summary>Copies facts after the owning boundary establishes its final disposition and cleanup list.</summary>
    internal GraphFailureInfo(
        GraphRollbackDisposition disposition,
        IReadOnlyList<Exception> cleanupFailures,
        GraphOnlineRebuildFailure? onlineRebuild = null
    )
    {
        if (!Enum.IsDefined(disposition))
        {
            throw new ArgumentOutOfRangeException(nameof(disposition));
        }

        ArgumentNullException.ThrowIfNull(cleanupFailures);
        var snapshot = new Exception[cleanupFailures.Count];

        for (var index = 0; index < snapshot.Length; index++)
        {
            var failure = cleanupFailures[index];

            if (failure is null)
            {
                throw new ArgumentException("A cleanup failure cannot be null.", nameof(cleanupFailures));
            }

            snapshot[index] = failure;
        }

        Disposition = disposition;
        OnlineRebuild = onlineRebuild;

        // WHY: A read-only interface over the caller's list or an exposed array is not an immutable snapshot.
        CleanupFailures = Array.AsReadOnly(snapshot);
    }

    /// <summary>Gets the disposition established after the affected boundary's rollback and required cleanup.</summary>
    public GraphRollbackDisposition Disposition { get; }

    /// <summary>Gets online activation and recovery facts, or null for an ordinary operation.</summary>
    public GraphOnlineRebuildFailure? OnlineRebuild { get; }

    /// <summary>Gets a stable ordered snapshot of cleanup failures alongside the unchanged primary exception.</summary>
    public IReadOnlyList<Exception> CleanupFailures { get; }
}
