namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Classifies a qualified single-edge conflict, separately from required missing references.</summary>
[PublicAPI]
public enum GraphMutationRejectionReason
{
    /// <summary>The addressed logical identity conflicts with required original-edge structure.</summary>
    IdentityConflict,

    /// <summary>Explicitly claimed mapped data differs from the existing logical edge's values.</summary>
    DataConflict,

    /// <summary>The operation cannot preserve a required graph storage invariant.</summary>
    StateInvariantViolation,

    /// <summary>The node still has participating incident edges under Restrict removal.</summary>
    NodeHasEdges,

    /// <summary>The selected owner requires an explicitly supplied Host lifecycle callback.</summary>
    HostLifecycleRequired,

    /// <summary>The supplied version or incarnation no longer matches the addressed native lifetime.</summary>
    VersionConflict,

    /// <summary>The requested temporal result cannot be represented by the declared storage form.</summary>
    UnrepresentableTemporalResult,
}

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
