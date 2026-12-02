namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Forwards the complete native logger contract, preserving logging, results and async ownership.</summary>
internal abstract partial class MySqlGraphCommandDiagnosticsForwarder : GraphRelationalCommandDiagnosticsForwarder
{
    /// <summary>Gets the actual original logger selected by this preserving adapter.</summary>
    protected abstract override IRelationalCommandDiagnosticsLogger Inner { get; }

    /// <summary>Gets only an explicitly lent actual producer; ordinary forwarding has no observer.</summary>
    protected virtual MySqlGraphCommandExecutionObservation? ExecutionObservation => null;

    /// <summary>Gets only an actual lease currently lending optional index-reader parameter preparation.</summary>
    protected virtual MySqlGraphSessionLease? NodeIndexReadPreparationLease => null;

    /// <summary>Routes actual fault evidence before the unchanged original Error/Canceled callbacks.</summary>
    protected virtual void BeforeFault(
        DbCommand command,
        Guid commandId,
        Exception? exception
    ) { }

    /// <summary>Binds only creation identity; callback sequencing remains with this forwarder.</summary>
    protected virtual void BindCreation(
        Guid commandId,
        DbCommand? command
    ) { }

    /// <summary>Binds the actual command immediately before invoking the original executing callback.</summary>
    protected virtual void BindBeforeDispatch(
        DbCommand command,
        Guid commandId
    ) { }

    /// <summary>Checks lease-specific authority only after the original callback has settled.</summary>
    protected virtual void ValidateDispatch(
        DbCommand command,
        Guid commandId
    ) { }

    /// <summary>Rejects only a transferred initialized command after final validation fails.</summary>
    protected virtual Exception RejectInitializedCommand(
        DbCommand command,
        DbCommandMethod method,
        Exception primary
    ) => ExecutionObservation is { RequiresTypedCallbacks: true } observer
        ? observer.RejectTypedCreation(command, primary)
        : RejectOwnedCommand(command, primary);

    /// <summary>Preserves the original failure while releasing a newly rejected command.</summary>
    protected virtual Exception RejectOwnedCommand(
        DbCommand owner,
        Exception primary
    ) => GraphReadCleanup.Capture(owner, primary)!;

    /// <summary>Preserves the original failure while releasing a newly rejected suppressed reader.</summary>
    protected virtual Exception RejectOwnedReader(
        DbDataReader owner,
        Exception primary
    ) => GraphReadCleanup.Capture(owner, primary)!;

    /// <summary>Drains mandatory rejection cleanup without canceling an already transferred reader.</summary>
    protected virtual async ValueTask<Exception> RejectOwnedReaderAsync(
        DbDataReader owner,
        Exception primary
    ) => (await GraphReadCleanup
        .CaptureAsync(owner, primary)
        .ConfigureAwait(false))!;
}
