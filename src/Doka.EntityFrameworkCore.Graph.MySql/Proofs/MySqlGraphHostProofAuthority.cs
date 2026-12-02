namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains one observed native epoch without granting a Host save or a graph proof.</summary>
/// <remarks>
/// This payload belongs to the existing physical-connection lease entry. Its persistent membership
/// keys are opaque; rental and entity references remain with their scoped owners. A live frame and
/// loan borrow their existing operation owners only until their explicit release.
/// </remarks>
internal sealed partial class MySqlGraphHostProofAuthority
{
    private readonly MySqlConnection _connection;
    private readonly string _database;
    private readonly Lock _gate = new();
    private readonly int _serverThread;
    private FrameRegistration? _frame;

    private EfLoan? _loan;

    // WHY: Participants are identity tokens of different borrowing components; the set compares them only by
    // reference through ReferenceEqualityComparer.
    private HashSet<object>? _participants;
    private List<ProofProgress>? _proofs;
    private bool _retired;

    internal MySqlGraphHostProofAuthority(
        MySqlConnection connection,
        DbTransaction transaction,
        bool observedEfBirth
    )
    {
        _connection = connection;
        Transaction = transaction;
        _serverThread = connection.ServerThread;
        _database = connection.Database;
        ObservedEfBirth = observedEfBirth;
    }

    /// <summary>Gets whether the final unsuppressed EF begin pipeline supplied this exact native transaction.</summary>
    internal bool ObservedEfBirth { get; }

    /// <summary>Gets the native transaction identity; scalar EF IDs never substitute for it.</summary>
    internal DbTransaction Transaction { get; }

    /// <summary>Gets whether this epoch has permanently lost its lifecycle eligibility.</summary>
    internal bool IsRetired
    {
        get
        {
            lock (_gate)
            {
                return _retired;
            }
        }
    }

    /// <summary>Revokes an epoch only when the existing producer has actually observed native inactivity.</summary>
    internal void ObserveActivity(
        bool active
    )
    {
        if (!active)
        {
            // WHY: A tagged command can fail with a recoverable native error or a whole-transaction
            // abort. The existing fresh activity query distinguishes them; error numbers never do.
            Retire();
        }
    }

    /// <summary>Compares the real native tuple without opening a connection or performing IO.</summary>
    internal bool Matches(
        DbConnection connection,
        DbTransaction transaction
    ) => ReferenceEquals(connection, _connection)
        && ReferenceEquals(transaction, Transaction)
        && _connection.State is ConnectionState.Open
        && _connection.ServerThread == _serverThread
        && StringComparer.Ordinal.Equals(_connection.Database, _database)
        && ReferenceEquals(Transaction.Connection, _connection);

    private void Validate(
        FrameRegistration registration
    )
    {
        registration.Scope.Lease.ValidateNativeTransaction();
        RequireNative(registration.Scope.Lease.NativeConnection, registration.Scope.Lease.NativeTransaction);
        Exception? rejection;

        lock (_gate)
        {
            RequireCurrent();

            if (!ReferenceEquals(_frame, registration))
            {
                throw Invalid("The native frame registration no longer belongs to this epoch.");
            }

            rejection = registration.Rejection;
        }

        GraphReadCleanup.Throw(rejection);
    }

    private void RequireNative(
        DbConnection connection,
        DbTransaction? transaction
    )
    {
        if (transaction is null
            || !Matches(connection, transaction))
        {
            Retire();

            throw Invalid("The original native connection, session, database or transaction changed.");
        }
    }

    private void RequireCurrent()
    {
        if (_retired)
        {
            throw Invalid("The native Host-proof epoch has been permanently retired.");
        }
    }

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.SessionChanged, message);
}
