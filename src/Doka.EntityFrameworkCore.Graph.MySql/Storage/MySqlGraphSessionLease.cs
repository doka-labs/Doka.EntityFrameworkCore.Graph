namespace Doka.EntityFrameworkCore.Graph.MySql;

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

    /// <summary>Gets only the actual failure owner bound to this held mutation lease.</summary>
    internal MySqlGraphMutationBoundary? MutationBoundary { get; private set; }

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

    /// <summary>Checks final cleanup identity without preempting its actual DATABASE observation.</summary>
    internal void ValidateCleanupIdentity() => ValidateTransactionIdentity(false, includeDatabase: false);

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
