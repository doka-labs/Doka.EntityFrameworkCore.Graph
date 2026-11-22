namespace Doka.Graph;

/// <summary>Describes the verified rollback and host disposition at a completed outer graph boundary.</summary>
/// <remarks>
/// Absence of graph partial effects alone does not prove host usability. These facts neither repair
/// tracked entities nor validate a guard that was already invalid before the operation.
/// </remarks>
[PublicAPI]
public enum GraphRollbackDisposition
{
    /// <summary>No failed-unit effects require rollback and the qualified host boundary remains usable.</summary>
    NoRollbackNeededHostUsable,

    /// <summary>The complete protected unit was rolled back and the qualified outer host remains usable.</summary>
    ScopeRolledBackHostUsable,

    /// <summary>The affected host transaction or work scope requires a complete host-controlled abort.</summary>
    HostRollbackRequired,

    /// <summary>The affected host transaction has already been rolled back or aborted.</summary>
    HostAlreadyRolledBack,

    /// <summary>No reliable rollback or host-continuation conclusion is available.</summary>
    Unknown,
}
