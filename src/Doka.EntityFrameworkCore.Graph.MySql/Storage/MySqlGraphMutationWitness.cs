namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Captures fresh same-session native facts while the actual operation still owns its gates.</summary>
/// <remarks>Only the real cleanup probe can construct this witness; it is not a caller-supplied safety flag.</remarks>
internal sealed class MySqlGraphMutationWitness : IGraphRelationalMutationWitness
{
    private readonly MySqlGraphMutationScope _scope;
    private readonly DbTransaction? _transaction;

    private MySqlGraphMutationWitness(
        MySqlGraphMutationScope scope,
        bool active,
        string? database,
        Exception? addressFailure
    )
    {
        _scope = scope;
        _transaction = scope.Lease.NativeTransaction;
        Active = active;
        Database = database;
        AddressFailure = addressFailure;
    }

    /// <summary>Gets transaction activity sampled by the cleanup probe, independently of address
    /// compatibility.</summary>
    internal bool Active { get; }

    /// <summary>Gets the database name returned by the cleanup probe.</summary>
    internal string? Database { get; }

    /// <summary>Gets the binding-validation failure when the sampled Host transaction has an incompatible
    /// address.</summary>
    internal Exception? AddressFailure { get; }

    bool IGraphRelationalMutationWitness.Active => Active;
    Exception? IGraphRelationalMutationWitness.AddressFailure => AddressFailure;

    /// <summary>Checks ownership without treating an inactive native transaction as a fresh usable epoch.</summary>
    internal void RequireFor(
        MySqlGraphMutationScope scope
    )
    {
        if (!ReferenceEquals(_scope, scope)
            || !ReferenceEquals(_transaction, scope.Lease.Connection.CurrentTransaction?.GetDbTransaction())
            || !ReferenceEquals(_transaction?.Connection, scope.Lease.NativeConnection))
        {
            throw new InvalidOperationException("The native cleanup witness belongs to a different mutation epoch.");
        }

        scope.Lease.ValidateOwnership();
    }

    /// <summary>Reads existing native state without reopening a session or using the expired forward budget.</summary>
    internal static async ValueTask<MySqlGraphMutationWitness?> CaptureAsync(
        MySqlGraphMutationScope scope,
        CancellationToken cleanupCancellationToken
    )
    {
        var lease = scope.Lease;
        lease.ValidateCleanupIdentity();

        if (lease.NativeTransaction is null
            || !ReferenceEquals(lease.NativeTransaction, lease.Connection.CurrentTransaction?.GetDbTransaction()))
        {
            throw new InvalidOperationException("The original native transaction is unavailable for cleanup proof.");
        }

        var sample = await MySqlGraphRuntimeFacts
            .TryReadFinalCleanupTransactionStateAsync(
                lease,
                scope.Boundary,
                cleanupCancellationToken)
            .ConfigureAwait(false);

        if (sample is not { } observed)
        {
            // WHY: The actual cleanup producer has already recorded each independent failure in
            // order. Missing evidence is neither a fabricated state nor another cleanup exception.
            return null;
        }

        lease.ValidateCleanupIdentity();
        Exception? addressFailure = null;

        try
        {
            scope.ValidateCleanupAddress(observed.Database);
        }
        catch (Exception failure)
        {
            // WHY: Known activity on the original Host with a bad address requires abort; it is
            // different from losing the original session and having no reliable activity witness.
            addressFailure = failure;
        }

        var witness = new MySqlGraphMutationWitness(scope, observed.Active, observed.Database, addressFailure);
        witness.RequireFor(scope);

        return witness;
    }
}
