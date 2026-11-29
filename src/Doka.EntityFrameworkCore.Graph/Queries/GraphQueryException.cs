namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Classifies graph-owned query prerequisites and source invariants.</summary>
[PublicAPI]
public enum GraphQueryFailureReason
{
    /// <summary>The selected combination has no qualified execution route.</summary>
    UnsupportedCombination,

    /// <summary>Qualification cannot be established from the available evidence.</summary>
    QualificationUndetermined,

    /// <summary>The native graph executor was not registered.</summary>
    MissingExecutor,

    /// <summary>The current executor does not belong to this binding's provider.</summary>
    ProviderMismatch,

    /// <summary>An internal terminal request has inconsistent operands or operation mode.</summary>
    InvalidRequest,

    /// <summary>The host work unit does not provide the required compatible native read view.</summary>
    IncompatibleReadView,

    /// <summary>Another graph operation already owns the context or physical session.</summary>
    OverlappingOperation,

    /// <summary>A connection, transaction, session or rental changed during the logical operation.</summary>
    SessionChanged,

    /// <summary>Different original sources claim an incompatible canonical node or edge identity.</summary>
    SourceIdentityConflict,

    /// <summary>A stored endpoint lacks its required scoped participating principal.</summary>
    EndpointIntegrityViolation,

    /// <summary>Graph-owned cleanup requires the host work unit to abort.</summary>
    CleanupRequiresHostAbort,

    /// <summary>A page position has an invalid format, binding or effective native order.</summary>
    InvalidPosition,
}

/// <summary>Reports a graph-owned query prerequisite or source-invariant failure.</summary>
/// <remarks>Required references, budget stops and proved NoRoute retain their existing core contracts.</remarks>
[PublicAPI]
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
public sealed class GraphQueryException : GraphException
{
    /// <summary>Creates a classified graph-owned prerequisite or invariant failure.</summary>
    /// <param name="reason">The failed query contract.</param>
    /// <param name="message">A diagnostic explanation without requiring keys, payloads or connection details.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reason" /> is unknown.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is null.</exception>
    public GraphQueryException(
        GraphQueryFailureReason reason,
        string message
    ) : base(CodeFor(reason), message)
    {
        Reason = reason;
    }

    /// <summary>Retains the original cause of a native execution or schema-qualification failure.</summary>
    internal GraphQueryException(
        GraphQueryFailureReason reason,
        string message,
        Exception innerException
    ) : base(CodeFor(reason), message, innerException)
    {
        ArgumentNullException.ThrowIfNull(innerException);
        Reason = reason;
    }

    /// <summary>Gets the machine-readable failed query contract.</summary>
    public GraphQueryFailureReason Reason { get; }

    /// <summary>Maps precise query reasons into the same coarse hierarchy used by every graph layer.</summary>
    private static GraphErrorCode CodeFor(
        GraphQueryFailureReason reason
    ) => reason switch
    {
        GraphQueryFailureReason.UnsupportedCombination => GraphErrorCode.OperationUnsupported,
        GraphQueryFailureReason.InvalidPosition => GraphErrorCode.InvalidPosition,
        GraphQueryFailureReason.InvalidRequest
            or GraphQueryFailureReason.SourceIdentityConflict
            or GraphQueryFailureReason.EndpointIntegrityViolation => GraphErrorCode.InvalidData,
        GraphQueryFailureReason.QualificationUndetermined
            or GraphQueryFailureReason.MissingExecutor
            or GraphQueryFailureReason.ProviderMismatch
            or GraphQueryFailureReason.IncompatibleReadView
            or GraphQueryFailureReason.OverlappingOperation
            or GraphQueryFailureReason.SessionChanged
            or GraphQueryFailureReason.CleanupRequiresHostAbort => GraphErrorCode.ExecutionPrerequisiteMissing,
        _ => throw new ArgumentOutOfRangeException(nameof(reason)),
    };
}
