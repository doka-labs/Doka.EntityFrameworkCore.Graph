namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Requires the original strict read view over one shared native lease owner.</summary>
/// <remarks>The value adapter adds no second owner allocation; copies refer to the same idempotent lease.</remarks>
internal readonly struct MySqlGraphReadScope : IAsyncDisposable
{
    private readonly MySqlGraphSessionLease? _lease;

    private MySqlGraphReadScope(
        MySqlGraphSessionLease lease
    )
    {
        _lease = lease;
    }

    // WHY: A value adapter can be default-initialized. It owns nothing until its factory succeeds;
    // dependent work must reject that value explicitly while cleanup remains an empty no-op.
    internal MySqlGraphSessionLease Lease => _lease
        ?? throw new InvalidOperationException("The graph read scope has not been initialized.");

    internal IRelationalConnection Connection => Lease.Connection;
    internal MySqlConnection NativeConnection => Lease.NativeConnection;
    internal IDbContextTransaction? Transaction => Lease.Transaction;

    /// <summary>Borrows the actual existing mutation lease without obtaining another owner.</summary>
    internal static MySqlGraphReadScope Borrow(
        MySqlGraphSessionLease lease
    ) => new(lease);

    /// <summary>Acquires an exclusive read lease without creating or completing a host transaction.</summary>
    internal static async ValueTask<MySqlGraphReadScope> OpenAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        bool requireConsistentView,
        CancellationToken cancellationToken
    )
    {
        binding.Validate();
        execution.Checkpoint(cancellationToken);
        binding.ValidateReferenceAddress();
        var connection = binding.Context.GetService<IRelationalConnection>();
        _ = MySqlGraphSessionLease.NativeConnectionFor(connection);
        var transaction = connection.CurrentTransaction;

        if (requireConsistentView
            && (transaction is null
                || transaction.GetDbTransaction()
                        .IsolationLevel is not
                    (IsolationLevel.RepeatableRead or IsolationLevel.Serializable)))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.IncompatibleReadView,
                "This multi-step graph operation requires a compatible host repeatable or serializable read view.");
        }

        var lease = await MySqlGraphSessionLease
            .OpenAsync(
                binding.Rental,
                execution,
                transaction,
                cancellationToken)
            .ConfigureAwait(false);

        return new MySqlGraphReadScope(lease);
    }

    /// <summary>Rejects a changed rental, physical session, database or original EF transaction wrapper.</summary>
    internal void Validate() => Lease.ValidateNativeTransaction(requireOriginalWrapper: true);

    /// <summary>Releases only the graph open reference and gates after all operation resources have closed.</summary>
    public ValueTask DisposeAsync() => _lease?.DisposeAsync() ?? ValueTask.CompletedTask;
}
