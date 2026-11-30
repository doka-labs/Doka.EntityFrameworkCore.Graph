namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains independent acquisition cleanup for an outer mutation boundary with its own primary.</summary>
internal interface IMySqlGraphLeaseFailureSink
{
    /// <summary>Captures one actual lease-open cleanup failure without replacing the original exception.</summary>
    void RecordLeaseCleanup(
        Exception cleanup
    );
}

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Owns the shared context/connection gates and one EF open reference on an unchanged host rental.</summary>
internal sealed partial class MySqlGraphSessionLease : IAsyncDisposable
{
    private static readonly ConditionalWeakTable<DbContext, Lease> s_contextLeases = new();
    private static readonly ConditionalWeakTable<DbConnection, Lease> s_connectionLeases = new();
    private readonly Lease _connectionLease;
    private readonly Lease _contextLease;
    private readonly string _database;
    private readonly GraphContextRental _rental;
    private readonly int _serverThread;
    private CloseState _closeState;
    private Task? _closeTask;
    private MySqlGraphCommandDiagnostics? _commandDiagnostics;
    private bool _disposed;
    private MySqlGraphCommandExecutionObservation? _executionObservation;

    private MySqlGraphSessionLease(
        GraphContextRental rental,
        IRelationalConnection connection,
        MySqlConnection native,
        IDbContextTransaction? transaction,
        Lease contextLease,
        Lease connectionLease
    )
    {
        _rental = rental;
        Connection = connection;
        NativeConnection = native;
        Transaction = transaction;
        NativeTransaction = transaction?.GetDbTransaction();
        _contextLease = contextLease;
        _connectionLease = connectionLease;
        _serverThread = native.ServerThread;
        _database = native.Database;
    }

    /// <summary>Gets the same borrowed context for mapped commands and EF diagnostics.</summary>
    internal DbContext Context => _rental.Context;

    internal IRelationalConnection Connection { get; }

    internal MySqlConnection NativeConnection { get; }

    internal IDbContextTransaction? Transaction { get; }

    /// <summary>Gets the exact captured native transaction independently of a compatible EF wrapper.</summary>
    internal DbTransaction? NativeTransaction { get; }

    /// <summary>Gets one collision-resistant private savepoint name belonging to this native rental.</summary>
    internal string NativeHealthSavepoint => field
        ??= "doka_g_health_"
        + Guid
            .NewGuid()
            .ToString("N", CultureInfo.InvariantCulture);

    /// <summary>Reads the optional payload directly from this already held physical-connection entry.</summary>
    internal MySqlGraphHostProofAuthority? HostProofAuthority => _connectionLease.Authority;

    /// <summary>Gets only this actual opted-in producer's optional origin observer.</summary>
    internal MySqlGraphCommandExecutionObservation? ExecutionObservation => _executionObservation
        is { IsActive: true } observer
        ? observer
        : null;

    /// <summary>Gets only the actual failure owner bound to this held mutation lease.</summary>
    internal MySqlGraphMutationBoundary? MutationBoundary { get; private set; }

    /// <summary>Preserves the scoped logger and adds optional correlation for this actual mutation owner.</summary>
    internal IRelationalCommandDiagnosticsLogger CommandDiagnostics
    {
        get
        {
            var inner = Context.GetService<IRelationalCommandDiagnosticsLogger>();
            var authority = HostProofAuthority;
            var authorityBoundary = authority?.BoundaryFor(this);
            var boundary = MutationBoundary ?? authorityBoundary;

            if (boundary is null
                && ExecutionObservation is null)
            {
                return inner;
            }

            // WHY: Actual mutation units need ADO-origin evidence even without Host proofs.
            // Ordinary read leases retain the original logger; authoritative catalog producers opt in.
            var selectedAuthority = authorityBoundary is not null && ReferenceEquals(authorityBoundary, boundary)
                ? authority
                : null;

            return _commandDiagnostics ??= new MySqlGraphCommandDiagnostics(inner, this, selectedAuthority, boundary);
        }
    }

    /// <summary>Owns one serialized close attempt and releases its original gates after completion.</summary>
    /// <remarks>Await an explicit close first. Reentry after disposal owns cleanup remains an empty no-op.</remarks>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        ValidateSerializedClose();

        // WHY: Set before awaiting so repeated disposal cannot release gates ahead of this cleanup.
        _disposed = true;

        try
        {
            await CloseOpenReferenceCoreAsync()
                .ConfigureAwait(false);
        }
        finally
        {
            _executionObservation?.Retire();
            _connectionLease.ClearActive(this);
            MutationBoundary = null;
            _connectionLease.Release();
            _contextLease.Release();
        }
    }

    /// <summary>Binds actual mutation failure ownership to the already held physical-connection entry.</summary>
    internal void BindMutationBoundary(
        MySqlGraphMutationBoundary boundary
    )
    {
        ValidateOwnership();

        if (MutationBoundary is not null
            && !ReferenceEquals(MutationBoundary, boundary))
        {
            throw new InvalidOperationException("The native lease already belongs to another mutation boundary.");
        }

        _connectionLease.BindActive(this);
        MutationBoundary = boundary;
    }

    /// <summary>Begins actual Graph or lent EF execution without creating a Host-proof authority.</summary>
    internal MySqlGraphCommandExecutionObservation.Producer BeginCommandExecution(
        bool cleanup = false,
        string? protectionSql = null,
        MySqlGraphNativeParameter[]? protectionParameters = null
    )
    {
        if (MutationBoundary is not { } boundary)
        {
            return default;
        }

        _executionObservation ??= new MySqlGraphCommandExecutionObservation(this, boundary);

        return _executionObservation.Begin(
            protectionSql is null
                ? MySqlGraphCommandExecutionObservation.Envelope.Command(cleanup)
                : MySqlGraphCommandExecutionObservation.Envelope.Protection(
                    cleanup,
                    protectionSql,
                    protectionParameters));
    }

    /// <summary>Observes an explicit authoritative catalog reader without inventing a mutation owner.</summary>
    internal MySqlGraphCommandExecutionObservation.Producer BeginNativeMetadataRead(
        string sql,
        MySqlGraphNativeParameter[] parameters,
        bool cleanup = false
    )
    {
        _executionObservation ??= new MySqlGraphCommandExecutionObservation(this, MutationBoundary);

        return _executionObservation.Begin(
            MySqlGraphCommandExecutionObservation.Envelope.Metadata(cleanup, sql, parameters));
    }

    /// <summary>Opts scratch dispatch into the same native observer without fabricating a mutation frame.</summary>
    internal MySqlGraphCommandExecutionObservation.Producer BeginNativeWorkspaceExecution(
        bool cleanup,
        string sql,
        MySqlGraphNativeParameter[] inputs,
        MySqlGraphNativeReadDependency actualInputs = default
    )
    {
        _executionObservation ??= new MySqlGraphCommandExecutionObservation(this, MutationBoundary);

        return _executionObservation.Begin(
            MySqlGraphCommandExecutionObservation.Envelope.Workspace(
                cleanup,
                sql,
                inputs,
                actualInputs));
    }

    /// <summary>Observes one closed ordinary source envelope with its genuine prepared native inputs.</summary>
    internal MySqlGraphCommandExecutionObservation.Producer BeginNativeOrdinaryRead(
        string sql,
        int commandTimeout,
        MySqlGraphNativeParameter[] parameters,
        MySqlGraphDirectQuery? sourceOwner = null,
        MySqlGraphDirectQuery.PointRelation? pointOwner = null
    )
    {
        _executionObservation ??= new MySqlGraphCommandExecutionObservation(this, MutationBoundary);

        return _executionObservation.Begin(
            MySqlGraphCommandExecutionObservation.Envelope.Ordinary(
                sql,
                commandTimeout,
                parameters,
                sourceOwner,
                pointOwner));
    }

    /// <summary>Lends one actual EF scalar-query execution to the same optional scoped observer.</summary>
    internal MySqlGraphHostProofCommandDiagnostics.ExecutionLoan ObserveEfQueryExecution()
    {
        var logger = Context.GetService<IRelationalCommandDiagnosticsLogger>();

        return logger is MySqlGraphHostProofCommandDiagnostics preserving
            ? preserving.ObserveEfCommands(this)
            : new MySqlGraphHostProofCommandDiagnostics.ExecutionLoan(null, null, 0, BeginCommandExecution());
    }

    /// <summary>Lends one genuine current native dependency to the existing EF observer.</summary>
    internal MySqlGraphHostProofCommandDiagnostics.ExecutionLoan ObserveTypedEfQuery(
        MySqlGraphNativeReadDependency dependency
    )
    {
        ValidateOwnership();
        dependency.RequireCurrent();

        if (!ReferenceEquals(dependency.Frame.Lease, this)
            || Context.GetService<IRelationalCommandDiagnosticsLogger>()
                is not MySqlGraphHostProofCommandDiagnostics preserving)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The typed point relation has no exact current native EF diagnostics owner.");
        }

        _executionObservation ??= new MySqlGraphCommandExecutionObservation(this, MutationBoundary);
        var producer = _executionObservation.Begin(MySqlGraphCommandExecutionObservation.Envelope.Typed(dependency));

        try
        {
            return preserving.ObserveEfCommands(this, producer);
        }
        catch
        {
            producer.Dispose();

            throw;
        }
    }

    /// <summary>Gets only an already observed optional payload, without allocating a connection entry.</summary>
    internal static MySqlGraphHostProofAuthority? PeekAuthority(
        DbConnection connection
    ) => s_connectionLeases.TryGetValue(connection, out var lease)
        ? lease.Authority
        : null;

    /// <summary>
    /// Routes actual fault objects through the existing held connection entry before Host error callbacks.
    /// </summary>
    internal static void ObserveCommandFault(
        DbCommand command,
        Guid commandId,
        Exception? exception,
        object decorator,
        MySqlGraphCommandExecutionObservation? observation
    )
    {
        if (command.Connection is not { } connection
            || !s_connectionLeases.TryGetValue(connection, out var owner))
        {
            return;
        }

        if (observation is not null
            && ReferenceEquals(owner.ActiveSession?.ExecutionObservation, observation))
        {
            observation.ObserveFault(decorator, command, commandId, exception);
        }

        owner.Authority?.CommandFailed(command, commandId);
    }

    /// <summary>Publishes an observed native epoch on the same entry that owns physical-operation exclusion.</summary>
    internal static void ObserveAuthority(
        MySqlConnection connection,
        DbTransaction transaction,
        bool observedEfBirth
    )
    {
        if (connection.State is not ConnectionState.Open
            || !ReferenceEquals(transaction.Connection, connection))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "Native epoch observation requires its actual open connection and transaction.");
        }

        s_connectionLeases
            .GetValue(connection, static _ => new Lease())
            .PublishObservedAuthority(connection, transaction, observedEfBirth);
    }

    /// <summary>Acquires a different admitted child's context gate while retaining this physical gate.</summary>
    internal IDisposable? AcquireChildContext(
        GraphContextRental rental
    )
    {
        ValidateChildRental(rental);

        if (ReferenceEquals(rental.Context, _rental.Context))
        {
            return null;
        }

        var contextLease = s_contextLeases.GetValue(rental.Context, static _ => new Lease());
        contextLease.Acquire();

        return new ContextLoan(contextLease);
    }

    /// <summary>Validates an actual shared native rental before admitting its opaque membership or loan.</summary>
    internal void ValidateChildRental(
        GraphContextRental rental
    )
    {
        ValidateNativeTransaction();
        rental.Validate();
        var connection = rental.Context.GetService<IRelationalConnection>();

        if (!ReferenceEquals(NativeConnectionFor(connection), NativeConnection)
            || !ReferenceEquals(connection.CurrentTransaction?.GetDbTransaction(), NativeTransaction))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "An EF child must borrow the exact original native connection and transaction.");
        }
    }

    /// <summary>Acquires the sole native lease for a captured rental and expected host transaction.</summary>
    internal static ValueTask<MySqlGraphSessionLease> OpenAsync(
        GraphContextRental rental,
        GraphExecutionScope execution,
        IDbContextTransaction? expected,
        CancellationToken cancellationToken
    ) => OpenCoreAsync(rental, execution, expected, null, cancellationToken);

    /// <summary>Preserves an acquisition primary while the existing outer mutation owner retains cleanup.</summary>
    internal static ValueTask<MySqlGraphSessionLease> OpenAsync(
        GraphContextRental rental,
        GraphExecutionScope execution,
        IDbContextTransaction? expected,
        IMySqlGraphLeaseFailureSink failures,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(failures);

        return OpenCoreAsync(rental, execution, expected, failures, cancellationToken);
    }

    private static async ValueTask<MySqlGraphSessionLease> OpenCoreAsync(
        GraphContextRental rental,
        GraphExecutionScope execution,
        IDbContextTransaction? expected,
        IMySqlGraphLeaseFailureSink? failures,
        CancellationToken cancellationToken
    )
    {
        rental.Validate();
        execution.Checkpoint(cancellationToken);
        var connection = rental.Context.GetService<IRelationalConnection>();
        var native = NativeConnectionFor(connection);
        var transaction = connection.CurrentTransaction;

        if (!ReferenceEquals(transaction, expected))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The host transaction changed before graph session acquisition.");
        }

        var contextLease = s_contextLeases.GetValue(rental.Context, static _ => new Lease());
        var connectionLease = s_connectionLeases.GetValue(native, static _ => new Lease());
        contextLease.Acquire();

        try
        {
            connectionLease.Acquire();
        }
        catch
        {
            contextLease.Release();

            throw;
        }

        var opened = false;
        int? openedServerThread = null;
        MySqlGraphSessionLease? scope = null;

        try
        {
            // WHY: EF counts this open reference even if the host already opened the connection.
            // Releasing precisely that reference leaves host connection ownership intact.
            await connection
                .OpenAsync(cancellationToken)
                .ConfigureAwait(false);

            opened = true;
            openedServerThread = native.ServerThread;
            scope = new MySqlGraphSessionLease(
                rental,
                connection,
                native,
                transaction,
                contextLease,
                connectionLease);

            scope.ValidateNativeTransaction(requireOriginalWrapper: true);
            execution.Checkpoint(cancellationToken);

            return scope;
        }
        catch (Exception primary)
        {
            Exception? cleanup = null;

            if (opened)
            {
                try
                {
                    if (scope is not null)
                    {
                        scope.ValidateOwnership();
                    }
                    else
                    {
                        ValidateConnection(rental, connection, native, openedServerThread);
                    }

                    await connection
                        .CloseAsync()
                        .ConfigureAwait(false);
                }
                catch (Exception failure)
                {
                    cleanup = failure;
                }
            }

            connectionLease.Release();
            contextLease.Release();

            if (cleanup is not null)
            {
                if (failures is null)
                {
                    // WHY: Existing reads preserve their established aggregate contract.
                    throw new AggregateException(primary, cleanup);
                }

                // WHY: The mutation's existing outer facts owner can retain this independent
                // failure without turning an aggregate wrapper into the originating exception.
                failures.RecordLeaseCleanup(cleanup);
            }

            throw;
        }
    }

    /// <summary>Validates native transaction identity, with strict EF-wrapper identity only when requested.</summary>
    internal void ValidateNativeTransaction(
        bool requireOriginalWrapper = false
    ) => ValidateTransactionIdentity(requireOriginalWrapper, includeDatabase: true);

    /// <summary>Checks final cleanup identity without preempting its actual DATABASE observation.</summary>
    internal void ValidateCleanupIdentity() => ValidateTransactionIdentity(false, includeDatabase: false);

    private void ValidateTransactionIdentity(
        bool requireOriginalWrapper,
        bool includeDatabase
    )
    {
        ValidateOwnership();

        // WHY: Native authority can survive a compatible EF wrapper change. Ordinary reads still
        // require their original wrapper; cleanup needs only the rental and physical-session guard.
        if ((includeDatabase && !StringComparer.Ordinal.Equals(NativeConnection.Database, _database))
            || (requireOriginalWrapper && !ReferenceEquals(Connection.CurrentTransaction, Transaction))
            || (!requireOriginalWrapper
                && !ReferenceEquals(Connection.CurrentTransaction?.GetDbTransaction(), NativeTransaction))
            || (NativeTransaction is not null && !ReferenceEquals(NativeTransaction.Connection, NativeConnection)))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The host connection, transaction or physical session changed during graph execution.");
        }
    }

    /// <summary>Closes the one EF open reference while retaining both operation gates for final publication.</summary>
    /// <remarks>
    /// Await an explicit close before another close or disposal. Its callbacks cannot await this same
    /// close through the owner. This serialized lifetime contract does not authorize concurrent DbContext work.
    /// </remarks>
    internal ValueTask CloseOpenReferenceAsync()
    {
        if (_closeState is CloseState.NotStarted)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        return CloseOpenReferenceCoreAsync();
    }

    private ValueTask CloseOpenReferenceCoreAsync()
    {
        ValidateSerializedClose();

        if (_closeState is CloseState.NotStarted)
        {
            // WHY: EF can invoke a host interceptor before returning its close Task. During that
            // interval another cleanup must not observe a completed attempt or release these gates.
            _closeState = CloseState.Starting;

            try
            {
                ValidateConnection(_rental, Connection, NativeConnection, _serverThread);
                _closeTask = Connection.CloseAsync();
                _closeState = CloseState.Published;
            }
            catch
            {
                // WHY: A failed attempt must not decrement a replacement rental on a later cleanup call.
                _closeState = CloseState.Failed;

                throw;
            }
        }

        // WHY: Reuse only completed explicit close outcomes. Awaiting an incomplete close here can
        // self-await when its asynchronous EF callback calls Close/Dispose on this same owner.
        return _closeTask is { } pending
            ? new ValueTask(pending)
            : ValueTask.CompletedTask;
    }

    private void ValidateSerializedClose()
    {
        // WHY: Check both the synchronous startup gap and EF's published asynchronous task before
        // mutating disposal ownership or entering the gate-release finally. A callback may have awaited.
        if (_closeState is CloseState.Starting
            || _closeTask is { IsCompleted: false })
        {
            throw new InvalidOperationException(
                "Await the explicit native close before closing or disposing this graph lease again.");
        }
    }

    /// <summary>Checks the original rental and physical session without requiring an EF wrapper.</summary>
    internal void ValidateOwnership()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ValidateConnection(_rental, Connection, NativeConnection, _serverThread);
    }

    /// <summary>Qualifies the existing native provider connection without opening it.</summary>
    internal static MySqlConnection NativeConnectionFor(
        IRelationalConnection connection

        // WHY: The type pattern binds the checked value directly; an 'as' cast would hide the type test.
        // ReSharper disable once ReplaceConditionalExpressionWithNullCoalescing
    ) => connection.DbConnection is MySqlConnection native
        ? native
        : throw new GraphQueryException(
            GraphQueryFailureReason.ProviderMismatch,
            "The Doka graph adapter requires its native MySQL connection.");

    private static void ValidateConnection(
        GraphContextRental rental,
        IRelationalConnection connection,
        MySqlConnection native,
        int? serverThread
    )
    {
        rental.Validate();

        if (!ReferenceEquals(connection.DbConnection, native)
            || native.State is not ConnectionState.Open
            || (serverThread is { } original && native.ServerThread != original))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The original host rental or physical session no longer belongs to this graph operation.");
        }
    }

    /// <summary>Tracks the one close attempt around publication of EF's asynchronous completion.</summary>
    private enum CloseState : byte
    {
        NotStarted,
        Starting,
        Published,
        Failed,
    }

    /// <summary>Rejects overlap without queuing a second operation onto a mutable host work unit.</summary>
    private sealed class Lease
    {
        private readonly Lock _authorityGate = new();
        private MySqlGraphSessionLease? _activeSession;
        private MySqlGraphHostProofAuthority? _authority;
        private int _held;

        internal MySqlGraphHostProofAuthority? Authority => Volatile.Read(ref _authority);
        internal MySqlGraphSessionLease? ActiveSession => Volatile.Read(ref _activeSession);

        internal void BindActive(
            MySqlGraphSessionLease session
        )
        {
            var previous = Interlocked.CompareExchange(ref _activeSession, session, null);

            if (previous is not null
                && !ReferenceEquals(previous, session))
            {
                throw new InvalidOperationException("Another mutation owner is already bound to this native lease.");
            }
        }

        internal void ClearActive(
            MySqlGraphSessionLease session
        ) => Interlocked.CompareExchange(ref _activeSession, null, session);

        internal void PublishObservedAuthority(
            MySqlConnection connection,
            DbTransaction transaction,
            bool observedEfBirth
        )
        {
            MySqlGraphHostProofAuthority? previous;

            // WHY: Authority publication shares one private gate; consumers of the lease cannot
            // acquire it and accidentally participate in native transaction lock ordering.
            lock (_authorityGate)
            {
                previous = _authority;

                if (previous is not null
                    && ReferenceEquals(previous.Transaction, transaction))
                {
                    return;
                }

                Volatile.Write(
                    ref _authority,
                    new MySqlGraphHostProofAuthority(connection, transaction, observedEfBirth));
            }

            previous?.Retire();
        }

        internal void Acquire()
        {
            if (Interlocked.CompareExchange(ref _held, 1, 0) != 0)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.OverlappingOperation,
                    "Another graph operation owns this context or physical session.");
            }
        }

        internal void Release() => Volatile.Write(ref _held, 0);
    }

    /// <summary>Releases precisely the separately acquired child-context gate, once.</summary>
    private sealed class ContextLoan : IDisposable
    {
        private Lease? _lease;

        public ContextLoan(
            Lease lease
        )
        {
            _lease = lease;
        }

        public void Dispose() => Interlocked
            .Exchange(ref _lease, null)
            ?.Release();
    }
}
