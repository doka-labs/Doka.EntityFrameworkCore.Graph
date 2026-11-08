namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reports actual protected-state reconciliation without granting forward mutation permission.</summary>
internal enum MySqlGraphMutationReconciliation
{
    /// <summary>No protected progress was touched; the producer verified its retained protection.</summary>
    NoTouchedState,

    /// <summary>Actual before-images and retained protection restore the complete failed prefix.</summary>
    ProtectedPrefixRestored,

    /// <summary>Complete restoration or protection could not be established.</summary>
    Unverified,

    /// <summary>
    /// A qualified recorded native command caused whole-Host abort; an error number alone is insufficient.
    /// </summary>
    NativeHostAborted,
}

/// <summary>Owns one concrete operation's inputs, protection and provisional state under the shared runner.</summary>
internal interface IMySqlGraphMutationUnit<T> : IAsyncDisposable
{
    /// <summary>Gets the graph definition binding; preparation failures need not have resolved it.</summary>
    GraphBinding Binding { get; }

    /// <summary>Gets the execution clock and accounting shared with preparation.</summary>
    GraphExecutionScope Execution { get; }

    /// <summary>Executes real protected effects and constructs the result before marker release.</summary>
    ValueTask<T> ExecuteAsync(
        MySqlGraphMutationScope scope,
        CancellationToken cancellationToken
    );

    /// <summary>Revokes forward lending and closes readers; repeated failure cleanup must be safe.</summary>
    ValueTask QuiesceAsync(
        Exception? primary
    );

    /// <summary>
    /// Consumes actual protected before-images and the fresh witness without granting forward authority.
    /// </summary>
    ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationBoundary boundary,
        MySqlGraphMutationWitness witness,
        CancellationToken cleanupCancellationToken
    );

    /// <summary>Seals provisional progress only after the actual scope has completed.</summary>
    void Complete(
        MySqlGraphMutationScope scope
    );
}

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

/// <summary>Finishes native operation resources before publishing one immutable failure annotation.</summary>
internal static class MySqlGraphMutationBoundaryRunner
{
    /// <summary>
    /// Combines a session-owned native abort error with freshly observed transaction inactivity.
    /// </summary>
    /// <remarks>Callbacks, error numbers and inactive state each remain insufficient on their own.</remarks>
    internal static bool IsQualifiedNativeHostAbort(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationBoundary boundary,
        MySqlGraphMutationWitness witness,
        MySqlGraphRuntimeFacts facts
    )
    {
        witness.RequireFor(scope);

        if (witness.Active
            || boundary.NativeCommandFailure is not { Exception: MySqlException native } failure
            || !failure.BelongsTo(scope.Lease))
        {
            return false;
        }

        // WHY: InnoDB documents whole-transaction rollback for deadlocks and MariaDB's
        // strict-snapshot conflicts. The original-session error plus fresh inactive witness
        // establishes this outcome; a list of tested patch releases adds no runtime evidence.
        return native.Number is 1213 || (facts.IsMariaDb && native.Number is 1020);
    }

    /// <summary>
    /// Executes a concrete unit; a preparation failure enters the same boundary before native opening.
    /// </summary>
    internal static Task<T> RunAsync<T>(
        IMySqlGraphMutationUnit<T> unit,
        CancellationToken cancellationToken,
        Exception? preparationFailure = null
    )
    {
        ArgumentNullException.ThrowIfNull(unit);

        if (preparationFailure is null
            && MySqlGraphMutationGroup.Find(unit.Binding) is { } group)
        {
            return group.ExecuteChildAsync(unit, cancellationToken, preparationFailure);
        }

        var adapter = new UnitAdapter<T>(MySqlGraphMutationGroup.Compose(unit));

        return GraphRelationalMutationBoundaryRunner.RunAsync<UnitAdapter<T>, MySqlGraphMutationScope,
            MySqlGraphMutationWitness, T>(
            adapter,
            new MySqlGraphMutationBoundary(),
            ScopeFactory.Instance,
            cancellationToken,
            preparationFailure);
    }

    /// <summary>Bridges native witnesses without exporting MySQL transport or protection assumptions.</summary>
    private readonly struct UnitAdapter<T>
        : IGraphRelationalMutationUnit<MySqlGraphMutationScope, MySqlGraphMutationWitness, T>
    {
        private readonly IMySqlGraphMutationUnit<T> _unit;

        public UnitAdapter(
            IMySqlGraphMutationUnit<T> unit
        )
        {
            _unit = unit;
        }

        public GraphBinding Binding => _unit.Binding;
        public GraphExecutionScope Execution => _unit.Execution;

        public ValueTask<T> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        ) => _unit.ExecuteAsync(scope, cancellationToken);

        public ValueTask QuiesceAsync(
            Exception? primary
        ) => _unit.QuiesceAsync(primary);

        public async ValueTask<GraphRelationalMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationWitness witness,
            CancellationToken cleanupCancellationToken
        ) => await _unit
                .ReconcileRollbackAsync(scope, scope.Boundary, witness, cleanupCancellationToken)
                .ConfigureAwait(false) switch
            {
                MySqlGraphMutationReconciliation.NoTouchedState => GraphRelationalMutationReconciliation.NoTouchedState,
                MySqlGraphMutationReconciliation.ProtectedPrefixRestored =>
                    GraphRelationalMutationReconciliation.ProtectedPrefixRestored,
                MySqlGraphMutationReconciliation.NativeHostAborted =>
                    GraphRelationalMutationReconciliation.NativeHostAborted,
                _ => GraphRelationalMutationReconciliation.Unverified,
            };

        public void Complete(
            MySqlGraphMutationScope scope
        ) => _unit.Complete(scope);

        public ValueTask DisposeAsync() => _unit.DisposeAsync();
    }

    /// <summary>Retains native scope creation and its exact boundary type behind the shared runner.</summary>
    private sealed class ScopeFactory : IGraphRelationalMutationScopeFactory<MySqlGraphMutationScope>
    {
        internal static ScopeFactory Instance { get; } = new();

        public ValueTask<MySqlGraphMutationScope> OpenAsync(
            GraphBinding binding,
            GraphExecutionScope execution,
            GraphRelationalMutationBoundary boundary,
            CancellationToken cancellationToken
        ) => MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            (MySqlGraphMutationBoundary)boundary,
            cancellationToken);
    }
}
