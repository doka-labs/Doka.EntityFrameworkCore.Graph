namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Checks provider-owned physical session identity without interpreting native connection state.</summary>
internal abstract class GraphRelationalSessionIdentity
{
    /// <summary>Rejects a replaced physical session or a provider-specific invalid native state.</summary>
    internal abstract void Validate();
}

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns one EF open reference and excludes overlapping use of a borrowed context and connection.</summary>
/// <remarks>Native transaction usability and isolation remain facts of the selected provider.</remarks>
internal sealed class GraphRelationalSessionLease : IAsyncDisposable
{
    private static readonly ConditionalWeakTable<DbContext, Gate> s_contextGates = new();
    private static readonly ConditionalWeakTable<DbConnection, Gate> s_connectionGates = new();
    private readonly Gate _connectionGate;
    private readonly Gate _contextGate;
    private readonly string _database;
    private readonly GraphExecutionScope _execution;
    private readonly long _generation;
    private readonly GraphRelationalSessionIdentity _identity;
    private readonly IDbContextTransaction? _transaction;
    private CloseState _closeState;
    private Task? _closeTask;
    private bool _disposed;

    private GraphRelationalSessionLease(
        GraphBinding binding,
        GraphExecutionScope execution,
        IRelationalConnection connection,
        GraphRelationalSessionIdentity identity,
        Gate contextGate,
        Gate connectionGate
    )
    {
        Binding = binding;
        _execution = execution;
        Connection = connection;
        NativeConnection = connection.DbConnection;
        _transaction = connection.CurrentTransaction;
        NativeTransaction = _transaction?.GetDbTransaction();
        _identity = identity;
        _contextGate = contextGate;
        _connectionGate = connectionGate;
        _generation = connectionGate.Generation;
        _database = NativeConnection.Database;
    }

    internal DbContext Context => Binding.Context;
    private GraphBinding Binding { get; }

    internal GraphExecutionScope Execution => _execution.Current;
    internal IRelationalConnection Connection { get; }

    /// <summary>Gets whether both original operation gates were actually released by final cleanup.</summary>
    internal bool GatesReleased { get; private set; }

    internal DbConnection NativeConnection { get; }

    internal DbTransaction? NativeTransaction { get; }

    /// <summary>Releases the exact EF open reference once without releasing operation gates during reentry.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        RequireSerializedClose();
        _disposed = true;

        try
        {
            await CloseOpenReferenceCoreAsync()
                .ConfigureAwait(false);
        }
        finally
        {
            _connectionGate.Release();
            _contextGate.Release();
            GatesReleased = true;
        }
    }

    /// <summary>Captures native identity only after the exact selected connection has opened successfully.</summary>
    internal static async ValueTask<GraphRelationalSessionLease> OpenAsync<TConnection>(
        GraphBinding binding,
        GraphExecutionScope execution,
        Func<TConnection, GraphRelationalSessionIdentity> captureIdentity,
        CancellationToken cancellationToken
    )
        where TConnection : DbConnection
    {
        binding.ValidateReferenceAddress();
        execution.Checkpoint(cancellationToken);
        var connection = binding.Context.GetService<IRelationalConnection>();

        if (connection.DbConnection is not TConnection native)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.ProviderMismatch,
                "The selected graph adapter requires its actual native database connection.");
        }

        var transaction = connection.CurrentTransaction;
        var contextGate = s_contextGates.GetValue(binding.Context, static _ => new Gate());
        var connectionGate = s_connectionGates.GetValue(native, static owner => new Gate(owner));
        contextGate.Acquire();

        try
        {
            connectionGate.Acquire();
        }
        catch
        {
            contextGate.Release();

            throw;
        }

        var opened = false;
        GraphRelationalSessionLease? lease = null;

        try
        {
            // WHY: EF counts this reference even when the Host already opened its connection.
            // Cleanup releases exactly this reference and never closes a Host-owned replacement.
            await connection
                .OpenAsync(cancellationToken)
                .ConfigureAwait(false);

            opened = true;
            lease = new GraphRelationalSessionLease(
                binding,
                execution,
                connection,
                captureIdentity(native),
                contextGate,
                connectionGate);

            if (!ReferenceEquals(transaction, connection.CurrentTransaction))
            {
                throw Changed();
            }

            lease.Validate(execution, cancellationToken);

            return lease;
        }
        catch (Exception primary)
        {
            Exception? cleanup = null;

            if (opened)
            {
                try
                {
                    if (lease is not null)
                    {
                        lease.ValidateOwnership();
                    }
                    else if (!ReferenceEquals(connection.DbConnection, native))
                    {
                        throw Changed();
                    }

                    await connection
                        .CloseAsync()
                        .ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    cleanup = error;
                }
            }

            connectionGate.Release();
            contextGate.Release();

            if (cleanup is not null)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    /// <summary>Checks the original rental, native epoch, database and both EF/native transaction identities.</summary>
    internal void Validate(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!execution.SharesExecution(_execution))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A graph session cannot be shared between different logical executions.");
        }

        ValidateCapturedTransaction();
        execution.Checkpoint(cancellationToken);
    }

    /// <summary>Checks native ownership during cleanup independently of expired or canceled query budgets.</summary>
    internal void ValidateCleanup(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        ValidateCapturedTransaction();
    }

    private void ValidateCapturedTransaction()
    {
        ValidateOwnership();

        if (!ReferenceEquals(Connection.CurrentTransaction, _transaction)
            || !ReferenceEquals(Connection.CurrentTransaction?.GetDbTransaction(), NativeTransaction)
            || (NativeTransaction is not null && !ReferenceEquals(NativeTransaction.Connection, NativeConnection))
            || !StringComparer.Ordinal.Equals(NativeConnection.Database, _database))
        {
            throw Changed();
        }

        Binding.ReferenceProvider.ValidateExecutionAddress(
            Binding.ReferenceDomain.StoreAddress,
            NativeConnection,
            NativeConnection.Database);
    }

    /// <summary>Checks final native ownership without reapplying forward execution budgets.</summary>
    internal void ValidateWitness(
        CancellationToken cancellationToken
    ) => ValidateCleanup(cancellationToken);

    /// <summary>Creates commands only on the captured actual connection and Host transaction.</summary>
    internal DbCommand CreateCommand(
        string sql,
        CancellationToken cancellationToken
    )
    {
        Validate(_execution, cancellationToken);

        return CreateCapturedCommand(sql);
    }

    /// <summary>Creates cleanup commands on the owned native session after forward cancellation or timeout.</summary>
    internal DbCommand CreateCleanupCommand(
        string sql,
        CancellationToken cancellationToken
    )
    {
        ValidateWitness(cancellationToken);

        return CreateCapturedCommand(sql);
    }

    private DbCommand CreateCapturedCommand(
        string sql
    )
    {
        var command = NativeConnection.CreateCommand();

        try
        {
            command.Transaction = NativeTransaction;
            command.CommandText = sql;

            if (Connection.CommandTimeout is { } timeout)
            {
                command.CommandTimeout = timeout;
            }

            return command;
        }
        catch
        {
            command.Dispose();

            throw;
        }
    }

    /// <summary>Closes only the Graph EF open reference while retaining both original operation gates.</summary>
    internal ValueTask CloseOpenReferenceAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RequireSerializedClose();

        return CloseOpenReferenceCoreAsync();
    }

    private ValueTask CloseOpenReferenceCoreAsync()
    {
        if (_closeState is CloseState.NotStarted)
        {
            // WHY: A Host close callback can enter Graph before EF publishes its asynchronous task.
            // Keep this startup state distinct so reentry cannot release gates ahead of the actual close.
            _closeState = CloseState.Starting;

            try
            {
                ValidateOwnership();
                _closeTask = Connection.CloseAsync();
                _closeState = CloseState.Published;
            }
            catch
            {
                _closeState = CloseState.Failed;

                throw;
            }
        }

        return _closeTask is { } close
            ? new ValueTask(close)
            : ValueTask.CompletedTask;
    }

    private void RequireSerializedClose()
    {
        if (_closeState is CloseState.Starting
            || _closeTask is { IsCompleted: false })
        {
            throw new InvalidOperationException("Await the graph session close before entering cleanup again.");
        }
    }

    private void ValidateOwnership()
    {
        Binding.Validate();

        if (!ReferenceEquals(Connection.DbConnection, NativeConnection)
            || NativeConnection.State is not ConnectionState.Open
            || _connectionGate.Generation != _generation)
        {
            throw Changed();
        }

        _identity.Validate();
    }

    private static GraphQueryException Changed() => new(
        GraphQueryFailureReason.SessionChanged,
        "The captured Host rental, connection, database or transaction changed during graph execution.");

    private enum CloseState : byte { NotStarted, Starting, Published, Failed }

    /// <summary>Shares exclusion and state-generation evidence only with this actual weak-key connection.</summary>
    private sealed class Gate
    {
        private long _generation;
        private int _held;

        internal Gate() { }

        internal Gate(
            DbConnection connection
        )
        {
            // WHY: An immediate close/reopen may rent the same backend or SQLite handle again.
            // State transitions still invalidate the original epoch even when its native stamp repeats.
            connection.StateChange += (_, _) => Interlocked.Increment(ref _generation);
        }

        internal long Generation => Volatile.Read(ref _generation);

        internal void Acquire()
        {
            if (Interlocked.CompareExchange(ref _held, 1, 0) != 0)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.OverlappingOperation,
                    "Another graph operation owns this Host context or native connection.");
            }
        }

        internal void Release() => Volatile.Write(ref _held, 0);
    }
}

/// <summary>Shares lifetime delegation while native providers retain read-view qualification.</summary>
internal abstract class GraphRelationalOwnedReadSession
    : GraphRelationalCoordinateReadSession
{
    protected GraphRelationalOwnedReadSession(
        GraphRelationalSessionLease lease
    )
    {
        Lease = lease;
    }

    protected GraphRelationalSessionLease Lease { get; }

    /// <summary>Shares this actual operation lease with admitted native mutation and workspace owners.</summary>
    internal GraphRelationalSessionLease SessionLease => Lease;

    internal override DbContext Context => Lease.Context;
    internal override GraphExecutionScope Execution => Lease.Execution;

    internal override void ValidateCleanup(
        CancellationToken cancellationToken
    ) => Lease.ValidateCleanup(cancellationToken);

    internal override void Validate(
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => Lease.Validate(execution, cancellationToken);

    /// <inheritdoc />
    public override ValueTask DisposeAsync() => Lease.DisposeAsync();
}
