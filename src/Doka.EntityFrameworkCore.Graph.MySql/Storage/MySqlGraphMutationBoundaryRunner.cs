namespace Doka.EntityFrameworkCore.Graph.MySql;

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

        return GraphRelationalMutationBoundaryRunner
            .RunAsync<UnitAdapter<T>, MySqlGraphMutationScope, MySqlGraphMutationWitness, T>(
                adapter,
                new MySqlGraphMutationBoundary(),
                ScopeFactory.Instance,
                cancellationToken,
                preparationFailure);
    }

    /// <summary>Bridges native witnesses without exporting MySQL transport or protection assumptions.</summary>
    private readonly struct
        UnitAdapter<T> : IGraphRelationalMutationUnit<MySqlGraphMutationScope, MySqlGraphMutationWitness, T>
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
                MySqlGraphMutationReconciliation.ProtectedPrefixRestored => GraphRelationalMutationReconciliation
                    .ProtectedPrefixRestored,
                MySqlGraphMutationReconciliation.NativeHostAborted => GraphRelationalMutationReconciliation
                    .NativeHostAborted,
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
