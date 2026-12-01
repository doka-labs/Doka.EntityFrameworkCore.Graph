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
