namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Observes only an explicitly lent EF save child while preserving its real native logger.</summary>
internal sealed partial class GraphRelationalHostCommandDiagnostics : GraphRelationalCommandDiagnosticsForwarder,
    IGraphHostProofCommandDiagnostics
{
    private readonly GraphRelationalHostProofPlatform _platform;
    private readonly IServiceProvider _services;
    private Loan? _loan;

    private IRelationalCommandDiagnosticsLogger? _original;

    public GraphRelationalHostCommandDiagnostics(
        IServiceProvider services,
        GraphRelationalHostProofPlatform platform
    )
    {
        _services = services;
        _platform = platform;
    }

    /// <inheritdoc />
    protected override IRelationalCommandDiagnosticsLogger Inner => Original;

    /// <inheritdoc />
    public IRelationalCommandDiagnosticsLogger Original => _original ??=
        GraphHostProofServiceRegistration.Original<IRelationalCommandDiagnosticsLogger>(_services);

    /// <inheritdoc />
    public GraphHostProofScopeState State => _services.GetRequiredService<GraphHostProofScopeState>();

    /// <inheritdoc />
    public override bool ShouldLogCommandExecute(
        DateTimeOffset now
    ) => _loan is not null
        || Original.ShouldLogCommandExecute(now);

    /// <summary>Lends this selected save's genuine native frame; ordinary commands have no observer state.</summary>
    internal Loan Observe(
        GraphRelationalDbMutationStore store
    )
    {
        if (_loan is not null)
        {
            throw Invalid("A native Host save command loan cannot overlap another EF child.");
        }

        store.ValidateHostFrame(
            store.Binding.Context,
            store.Execution,
            store.HostLease.Connection,
            store.Execution.CancellationToken);

        var loan = new Loan(this, store, _platform);
        _loan = loan;

        return loan;
    }

    private Command? Before(
        IRelationalConnection connection,
        DbCommand command,
        Guid commandId,
        CommandSource source
    )
    {
        if (_loan is null)
        {
            return null;
        }

        if (source is not CommandSource.SaveChanges)
        {
            throw Invalid("The actual EF save child cannot lend authority to unrelated Host commands.");
        }

        return _loan.Before(connection, command, commandId);
    }

    private static GraphQueryException Invalid(
        string message
    ) => GraphHostProofSavePlan.Invalid(message);

    /// <summary>Retains a completed actual EF-child witness, never a caller-supplied success flag.</summary>
    internal sealed class Receipt
    {
        private readonly GraphExecutionScope _execution;
        private readonly GraphRelationalSessionLease _lease;
        private readonly GraphRelationalDbMutationStore _store;

        private Receipt(
            GraphRelationalDbMutationStore store
        )
        {
            _store = store;
            _lease = store.HostLease;
            _execution = store.Execution;
        }

        /// <summary>Requires the same actual protected child owner before native after-image qualification.</summary>
        internal void RequireStore(
            GraphRelationalDbMutationStore store
        )
        {
            if (!ReferenceEquals(store, _store)
                || !ReferenceEquals(store.HostLease, _lease)
                || !ReferenceEquals(store.Execution, _execution))
            {
                throw Invalid("The completed Host save belongs to another actual protected frame.");
            }

            store.ValidateHostFrame(
                store.Binding.Context,
                _execution,
                _lease.Connection,
                _execution.CancellationToken);
        }

        internal static Receipt FromCompleted(
            Loan loan
        )
        {
            loan.RequireCompleted();

            return new Receipt(loan.Store);
        }
    }

    /// <summary>Owns one actual native child from original batch execution through reader cleanup.</summary>
    internal sealed class Loan : IDisposable
    {
        private readonly GraphRelationalHostCommandDiagnostics _owner;
        private readonly GraphRelationalHostProofPlatform _platform;
        private readonly List<DbDataReader> _readers = [];
        private bool _completed;
        private int _completedCommands;
        private bool _disposed;
        private Exception? _failure;
        private Command? _pending;

        internal Loan(
            GraphRelationalHostCommandDiagnostics owner,
            GraphRelationalDbMutationStore store,
            GraphRelationalHostProofPlatform platform
        )
        {
            _owner = owner;
            Store = store;
            _platform = platform;
        }

        internal GraphRelationalDbMutationStore Store { get; }

        /// <summary>Revokes the loan and releases known native readers even after forward failure.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            if (ReferenceEquals(_owner._loan, this))
            {
                _owner._loan = null;
            }

            _pending?.Dispose();
            _pending = null;

            for (var index = _readers.Count - 1; index >= 0; index--)
            {
                try
                {
                    if (!_readers[index].IsClosed)
                    {
                        _readers[index]
                            .Dispose();
                    }
                }
                catch (Exception cleanup)
                {
                    Store.Boundary.RecordCleanup(cleanup);
                }
                finally
                {
                    Store.Execution.Release(1);
                }
            }

            _readers.Clear();
        }

        internal Command Before(
            IRelationalConnection connection,
            DbCommand command,
            Guid commandId
        )
        {
            Validate();
            PruneReaders();

            if (_pending is not null
                || !ReferenceEquals(connection, Store.HostLease.Connection)
                || !_platform.IsNativeCommand(command)
                || !ReferenceEquals(command.Connection, Store.HostLease.NativeConnection)
                || !ReferenceEquals(command.Transaction, Store.HostLease.NativeTransaction))
            {
                throw Invalid("The EF command does not belong to its actual protected native save child.");
            }

            _pending = new Command(this, command, commandId, _platform);

            return _pending;
        }

        internal void Executed(
            DbCommand command,
            Guid identity,
            DbDataReader? reader
        )
        {
            try
            {
                CompleteNative(command, identity, reader);
            }
            catch (Exception primary)
            {
                Failed(primary);

                // WHY: Rejection can happen before the returned native reader obtains its budget
                // ticket. That reader must still close even though EF never received ownership.
                if (reader is not null
                    && !_readers.Contains(reader))
                {
                    try
                    {
                        reader.Dispose();
                    }
                    catch (Exception cleanup)
                    {
                        Store.Boundary.RecordCleanup(cleanup);
                    }
                }

                throw;
            }
        }

        // WHY: Completion/adoption is synchronous; the only await disposes an unadopted reader after rejection.
        internal async ValueTask ExecutedAsync(
            DbCommand command,
            Guid identity,
            DbDataReader reader
        )
        {
            try
            {
                CompleteNative(command, identity, reader);
            }
            catch (Exception primary)
            {
                Failed(primary);

                if (!_readers.Contains(reader))
                {
                    try
                    {
                        await reader
                            .DisposeAsync()
                            .ConfigureAwait(false);
                    }
                    catch (Exception cleanup)
                    {
                        Store.Boundary.RecordCleanup(cleanup);
                    }
                }

                throw;
            }
        }

        private void CompleteNative(
            DbCommand command,
            Guid identity,
            DbDataReader? reader
        )
        {
            var pending = _pending ?? throw Invalid("The native EF completion has no admitted command.");
            pending.Executed(command, identity, reader);
        }

        internal void Completed(
            Command command,
            DbDataReader? reader
        )
        {
            Validate();

            if (!ReferenceEquals(_pending, command))
            {
                throw Invalid("A different native EF command attempted to complete this save child.");
            }

            if (reader is not null)
            {
                if (!_platform.IsNativeReader(reader))
                {
                    throw Invalid("The selected EF save returned no genuine native database reader.");
                }

                Store.Execution.Retain(1);

                try
                {
                    _readers.Add(reader);
                }
                catch
                {
                    Store.Execution.Release(1);

                    throw;
                }
            }

            _completedCommands++;
            _pending = null;
            command.Dispose();
        }

        internal void Failed(
            Exception failure
        )
        {
            _failure ??= failure;

            if (Store.Boundary.PrimaryFailure is null)
            {
                Store.Boundary.RecordPrimary(failure);
            }
            else if (!ReferenceEquals(Store.Boundary.PrimaryFailure, failure))
            {
                Store.Boundary.RecordCleanup(failure);
            }
        }

        internal Receipt Finish()
        {
            Validate();
            PruneReaders();

            if (_pending is not null
                || _readers.Count != 0
                || _completedCommands == 0)
            {
                throw Invalid("The selected Host save did not complete its genuine native commands and readers.");
            }

            _completed = true;

            return Receipt.FromCompleted(this);
        }

        internal void RequireCompleted()
        {
            if (!_completed
                || _disposed
                || _failure is not null)
            {
                throw Invalid("The Host save has no completed original native EF child.");
            }
        }

        private void Validate()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            GraphReadCleanup.Throw(_failure);
            Store.ValidateHostFrame(
                Store.Binding.Context,
                Store.Execution,
                Store.HostLease.Connection,
                Store.Execution.CancellationToken);
        }

        private void PruneReaders()
        {
            for (var index = _readers.Count - 1; index >= 0; index--)
            {
                if (_readers[index].IsClosed)
                {
                    _readers.RemoveAt(index);
                    Store.Execution.Release(1);
                }
            }
        }
    }
}
