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
