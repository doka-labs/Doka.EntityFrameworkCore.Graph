namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports a qualified mutation rejection without replacing native or cancellation failures.</summary>
[PublicAPI]
public sealed class GraphMutationRejectedException : GraphException
{
    /// <summary>Creates a qualified mutation rejection in the common graph error hierarchy.</summary>
    /// <param name="reason">The independently established conflict.</param>
    /// <param name="message">A diagnostic explanation without requiring identity or payload disclosure.</param>
    /// <exception cref="ArgumentOutOfRangeException">The reason is unknown.</exception>
    /// <exception cref="ArgumentNullException">The message is null.</exception>
    public GraphMutationRejectedException(
        GraphMutationRejectionReason reason,
        string message
    ) : base(Validate(reason), message)
    {
        Reason = reason;
    }

    /// <summary>Gets the qualified conflict, independently of the coarse MutationRejected category.</summary>
    public GraphMutationRejectionReason Reason { get; }

    private static GraphErrorCode Validate(
        GraphMutationRejectionReason reason
    ) => reason is GraphMutationRejectionReason.IdentityConflict
        or GraphMutationRejectionReason.DataConflict
        or GraphMutationRejectionReason.StateInvariantViolation
        or GraphMutationRejectionReason.NodeHasEdges
        or GraphMutationRejectionReason.HostLifecycleRequired
        or GraphMutationRejectionReason.VersionConflict
        or GraphMutationRejectionReason.UnrepresentableTemporalResult
        ? GraphErrorCode.MutationRejected
        : throw new ArgumentOutOfRangeException(nameof(reason));
}
