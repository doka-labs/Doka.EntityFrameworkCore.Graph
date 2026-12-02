namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostProofAuthority
{
    /// <summary>Retires uncertain external command use without guessing whether EF will wrap its failure.</summary>
    internal void CommandFailed(
        DbCommand command,
        Guid commandId
    )
    {
        lock (_gate)
        {
            if (_frame is { } graph
                && IsGraphCommand(graph, command, commandId))
            {
                // WHY: The actual Graph producer owns this tagged dispatch and its qualified
                // recovery, including benign1062 plus full reread. SQL text is never its authority.
                return;
            }

            if (_loan is not null
                && _frame is { } owner)
            {
                // WHY: EF may still roll back/release its savepoint before its executor returns.
                // Keep the exact loan to observe swallowed cleanup; the actual outer owner later
                // reconciles its protected proof state or requires Host abort.
                owner.Rejection ??= Invalid("An admitted EF child command failed before reconciliation.");

                return;
            }
        }

        Retire();
    }

    /// <summary>Observes actual Graph-owned dispatch on the already held frame, without another registry.</summary>
    internal DispatchObservation ObserveGraphDispatch(
        MySqlGraphSessionLease lease,
        bool cleanup
    )
    {
        lock (_gate)
        {
            if (_frame is not { } frame
                || !ReferenceEquals(frame.Scope.Lease, lease))
            {
                return default;
            }

            if (frame.GraphDispatchDepth != 0)
            {
                throw Invalid("Await the original Graph dispatch before beginning another native command.");
            }

            frame.GraphDispatchVersion = checked(frame.GraphDispatchVersion + 1);
            frame.GraphDispatchDepth = 1;
            frame.GraphDispatchCleanup = cleanup;
            frame.GraphCommandId = Guid.Empty;
            frame.GraphCommand = null;

            return new DispatchObservation(this, frame, frame.GraphDispatchVersion);
        }
    }

    /// <summary>Gets only the actual already held frame's boundary for one preserving per-lease logger.</summary>
    internal MySqlGraphMutationBoundary? BoundaryFor(
        MySqlGraphSessionLease lease
    )
    {
        lock (_gate)
        {
            return _frame is { } frame && ReferenceEquals(frame.Scope.Lease, lease)
                ? frame.Scope.Boundary
                : null;
        }
    }

    /// <summary>Binds the actual framework execution ID and command at its producer's direct logger callback.</summary>
    internal void BindGraphCommand(
        MySqlGraphSessionLease lease,
        Guid commandId,
        DbCommand? command
    )
    {
        lock (_gate)
        {
            if (_frame is { GraphDispatchDepth: > 0 } frame
                && ReferenceEquals(frame.Scope.Lease, lease))
            {
                frame.GraphCommandId = commandId;
                frame.GraphCommand = command;
            }
        }
    }

    /// <summary>Rechecks exact dispatch after Host callbacks, before its native command can execute.</summary>
    internal void ValidateGraphDispatch(
        MySqlGraphSessionLease lease,
        DbCommand command,
        Guid commandId
    )
    {
        lease.ValidateNativeTransaction();

        if (!ReferenceEquals(command.Connection, lease.NativeConnection)
            || !ReferenceEquals(command.Transaction, lease.NativeTransaction))
        {
            throw Invalid("The actual Graph command was redirected from its native lease.");
        }

        Exception? rejection;

        lock (_gate)
        {
            if (_frame is not { } frame
                || !ReferenceEquals(frame.Scope.Lease, lease)
                || !IsGraphCommand(frame, command, commandId))
            {
                throw Invalid("The actual native command no longer belongs to its Graph dispatch.");
            }

            // WHY: Cleanup evidence deliberately outlives a poisoned forward frame. Its exact
            // native lease/address/command checks remain mandatory; it supplies no new permission.
            rejection = frame.GraphDispatchCleanup
                ? null
                : frame.Rejection;
        }

        GraphReadCleanup.Throw(rejection);
    }

    private static bool IsGraphCommand(
        FrameRegistration frame,
        DbCommand command,
        Guid commandId
    ) => frame.GraphDispatchDepth > 0
        && frame.GraphCommandId == commandId
        && ReferenceEquals(frame.GraphCommand, command);

    /// <summary>Retains EF-swallowed cleanup; actual Graph marker catches remain its sole owners.</summary>
    internal void TransactionFailed(
        DbTransaction transaction,
        string action,
        Exception failure
    )
    {
        MySqlGraphMutationBoundary? cleanup = null;
        var retire = false;

        lock (_gate)
        {
            if (!ReferenceEquals(transaction, Transaction))
            {
                return;
            }

            if (_frame is { } frame
                && ReferenceEquals(frame.Rejection, failure))
            {
                return;
            }

            if (_frame is { MarkerDepth: > 0 })
            {
                // WHY: The same Graph marker exception is already caught by MutationScope.
                // Recording its observer notification again would invent another cleanup cause.
                return;
            }

            if (_loan is not null
                && _frame is { } owner
                && action is "RollbackToSavepoint" or "ReleaseSavepoint")
            {
                cleanup = owner.Scope.Boundary;
                owner.Rejection ??= Invalid("EF savepoint cleanup invalidated the prepared graph child.");
            }
            else
            {
                retire = true;
            }
        }

        // WHY: An EF command failure can subsequently become DbUpdateException. The actual
        // executor/outer owner chooses that first primary; observers retain cleanup separately.
        cleanup?.RecordCleanup(failure);

        if (retire)
        {
            Retire();
        }
    }

    /// <summary>Invalidates unknown savepoint rollback without guessing a public event's missing marker name.</summary>
    internal void BeforeSavepointRollback()
    {
        lock (_gate)
        {
            if (_frame is { MarkerDepth: > 0 })
            {
                return;
            }

            if (_loan is not null
                && _frame is { } owner)
            {
                owner.Rejection ??= Invalid("An EF child savepoint rollback requires actual proof reconciliation.");

                return;
            }
        }

        Retire();
    }
}
