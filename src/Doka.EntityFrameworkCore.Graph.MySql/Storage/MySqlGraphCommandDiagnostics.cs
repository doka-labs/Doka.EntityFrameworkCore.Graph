namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Preserves the actual native logger while correlating this lease's own command callbacks.</summary>
/// <remarks>
/// This is an optional per-lease adapter, never a DI replacement. Native logging decisions, privacy
/// options, interceptors and unrelated async results remain with the original scoped logger.
/// </remarks>
internal sealed partial class MySqlGraphCommandDiagnostics : MySqlGraphCommandDiagnosticsForwarder
{
    private readonly MySqlGraphHostProofAuthority? _authority;
    private readonly MySqlGraphMutationBoundary? _boundary;
    private readonly MySqlGraphSessionLease _lease;

    private Exception? _rejectedReaderCreation;

    public MySqlGraphCommandDiagnostics(
        IRelationalCommandDiagnosticsLogger inner,
        MySqlGraphSessionLease lease,
        MySqlGraphHostProofAuthority? authority,
        MySqlGraphMutationBoundary? boundary
    )
    {
        Inner = inner;
        _lease = lease;
        _authority = authority;
        _boundary = boundary;
    }

    /// <inheritdoc />
    protected override IRelationalCommandDiagnosticsLogger Inner { get; }

    /// <inheritdoc />
    protected override MySqlGraphCommandExecutionObservation? ExecutionObservation => _lease.ExecutionObservation;

    /// <summary>Consumes only this adapter's exact rejected reader-creation reference, once.</summary>
    internal bool TakeRejectedReaderCreation(
        Exception primary
    )
    {
        if (!ReferenceEquals(_rejectedReaderCreation, primary))
        {
            return false;
        }

        _rejectedReaderCreation = null;

        return true;
    }

    /// <summary>Retains balancing cleanup through its mutation owner or ordinary read aggregation.</summary>
    internal void RecordReaderCreationCleanup(
        Exception primary,
        Exception cleanup
    )
    {
        if (cleanup is GraphBudgetExceededException budget)
        {
            budget.MarkCleanupOrigin();
        }

        if (_boundary is null)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Combine(primary, cleanup));
        }
        else
        {
            _boundary.RecordCleanup(cleanup);
        }
    }

    /// <inheritdoc />
    protected override void BindCreation(
        Guid commandId,
        DbCommand? command
    ) => _authority?.BindGraphCommand(_lease, commandId, command);

    /// <inheritdoc />
    protected override void BindBeforeDispatch(
        DbCommand command,
        Guid commandId
    ) => _authority?.BindGraphCommand(_lease, commandId, command);

    /// <inheritdoc />
    protected override Exception RejectInitializedCommand(
        DbCommand command,
        DbCommandMethod method,
        Exception primary
    )
    {
        // WHY: EF acquires its extra reader reference before creation enters its execution finally.
        // Only this rejected returned command is ours to close; the producer balances that reference.
        var failure = RejectOwnedCommand(command, primary);

        if (method is DbCommandMethod.ExecuteReader)
        {
            _rejectedReaderCreation = failure;
        }

        return failure;
    }

    /// <inheritdoc />
    protected override void BeforeFault(
        DbCommand command,
        Guid commandId,
        Exception? exception
    )
    {
        // WHY: Error callbacks still expose the actual command when creation/execution events
        // were suppressed. Capture actual origin before N or the Host can reject this callback.
        ExecutionObservation?.ObserveFault(this, command, commandId, exception);
        _authority?.BindGraphCommand(_lease, commandId, command);
    }

    /// <summary>Releases only a newly rejected transferred owner, preserving native cleanup classification.</summary>
    protected override Exception RejectOwnedCommand(
        DbCommand owner,
        Exception primary
    ) => CaptureRejectedOwner(owner, primary);

    /// <inheritdoc />
    protected override Exception RejectOwnedReader(
        DbDataReader owner,
        Exception primary
    ) => CaptureRejectedOwner(owner, primary);

    private Exception CaptureRejectedOwner(
        IDisposable? owner,
        Exception primary
    )
    {
        var cleanup = GraphReadCleanup.Capture(owner, null);

        if (cleanup is null)
        {
            return primary;
        }

        return _boundary is null
            ? GraphReadCleanup.Combine(primary, cleanup)
            : MySqlGraphMutationCleanup.Append(_boundary, primary, cleanup);
    }

    /// <summary>Disposes a rejected transferred reader while retaining primary and cleanup ownership.</summary>
    protected override async ValueTask<Exception> RejectOwnedReaderAsync(
        DbDataReader owner,
        Exception primary
    )
    {
        return (_boundary is null
            ? await GraphReadCleanup
                .CaptureAsync(owner, primary)
                .ConfigureAwait(false)
            : await MySqlGraphMutationCleanup
                .DisposeAsync(_boundary, owner, primary)
                .ConfigureAwait(false))!;
    }

    /// <summary>
    /// Retains existing N dispatch checks; actual no-proof mutations still validate their same native lease.
    /// </summary>
    protected override void ValidateDispatch(
        DbCommand command,
        Guid commandId
    )
    {
        if (_authority is not null)
        {
            _authority.ValidateGraphDispatch(_lease, command, commandId);
        }
        else
        {
            _lease.ValidateNativeTransaction();

            // WHY: Host callbacks may replace or redirect the command without changing the
            // held transaction. The actual marker cannot protect I/O sent to another address.
            if (!ReferenceEquals(command.Connection, _lease.NativeConnection)
                || !ReferenceEquals(command.Transaction, _lease.NativeTransaction))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.SessionChanged,
                    "The actual Graph command was redirected from its native lease.");
            }
        }

        ExecutionObservation?.ValidateProtectionCommand(command);
        ExecutionObservation?.ValidateWorkspaceInputs();
    }
}
