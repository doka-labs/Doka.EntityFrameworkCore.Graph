namespace Doka.EntityFrameworkCore.Graph.MySql;

internal interface IMySqlGraphHostSaveUnit
{
    bool HasSelectedWrites { get; }
}

/// <summary>Coordinates one explicit Host save through real native domain protection and the shared boundary.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed partial class MySqlGraphHostSaveCoordinator : GraphHostSaveCoordinator
{
    private bool _executing;

    internal override GraphExecutionScope? BorrowExecution(
        DbContext context
    ) => FindGroup(context)
        ?.Execution;

    /// <inheritdoc />
    internal override Task<int> ExecuteAsync(
        DbContext context,
        GraphExecutionScope execution,
        Func<CancellationToken, Task<int>> saveChanges,
        CancellationToken cancellationToken
    )
    {
        if (_executing)
        {
            throw GraphHostProofSavePlan.Invalid("Await the existing coordinated Host save before starting another.");
        }

        _executing = true;
        GraphHostMutationPlan? plan = null;
        var group = FindGroup(context);
        execution = group?.Execution ?? execution;

        try
        {
            plan = GraphHostMutationPlan.Create(
                context,
                execution,
                group is { CaptureDirect: true }
                    ? group.Scope.Binding.Descriptor
                    : null);

            Exception? preparationFailure = null;

            try
            {
                plan.CaptureEntries();
            }
            catch (Exception primary)
            {
                // WHY: A partially captured plan already owns charged snapshots. Its failure enters
                // the same runner before Open, rather than escaping a second cleanup/publication path.
                preparationFailure = primary;
            }

            if (preparationFailure is null
                && !plan.HasSelectedWrites
                && group is null)
            {
                plan.Dispose();
                _executing = false;

                return saveChanges(cancellationToken);
            }

            if (group is not null
                && plan is { HasSelectedWrites: false, Index.IsEmpty: true })
            {
                plan.Dispose();

                return ExecuteUnselectedAsync(group, saveChanges, preparationFailure, cancellationToken);
            }

            var unit = new SaveUnit(plan, saveChanges);

            return ExecuteUnitAsync(unit, group, preparationFailure, cancellationToken);
        }
        catch
        {
            _executing = false;
            plan?.Dispose();

            throw;
        }
    }

    private async Task<int> ExecuteUnselectedAsync(
        MySqlGraphMutationGroup group,
        Func<CancellationToken, Task<int>> saveChanges,
        Exception? preparationFailure,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await group
                .ExecuteChildAsync(
                    new UnselectedSaveUnit(group, saveChanges),
                    cancellationToken,
                    preparationFailure,
                    hostSave: true)
                .ConfigureAwait(false);
        }
        finally
        {
            _executing = false;
        }
    }

    internal static MySqlGraphMutationGroup? FindGroup(
        DbContext context
    ) => ((IInfrastructure<IServiceProvider>)context)
        .Instance
        .GetServices<GraphMutationExecutor>()
        .OfType<MySqlGraphMutationExecutor>()
        .SingleOrDefault()
        ?.ActiveGroup;

    /// <summary>Runs the explicit Host callback while its actual outer frame remains the save owner.</summary>
    internal static async Task ExecuteHostCallbackAsync(
        MySqlGraphMutationScope scope,
        Func<CancellationToken, Task> hostChange,
        CancellationToken cancellationToken
    )
    {
        var group = FindGroup(scope.Lease.Context)
            ?? throw new InvalidOperationException("The Host callback requires its actual outer mutation owner.");

        if (!ReferenceEquals(group.Scope, scope))
        {
            throw new InvalidOperationException("The Host callback belongs to another native mutation frame.");
        }

        scope.Validate(cancellationToken);
        await hostChange(cancellationToken)
            .ConfigureAwait(false);

        group.ThrowIfFailed();
        scope.Validate(cancellationToken);
    }

    private async Task<int> ExecuteUnitAsync(
        SaveUnit unit,
        MySqlGraphMutationGroup? group,
        Exception? preparationFailure,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return group is not null
                ? await group
                    .ExecuteChildAsync(unit, cancellationToken, preparationFailure, hostSave: true)
                    .ConfigureAwait(false)
                : await MySqlGraphMutationBoundaryRunner
                    .RunAsync(unit, cancellationToken, preparationFailure)
                    .ConfigureAwait(false);
        }
        finally
        {
            _executing = false;
        }
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Lends a native command child when the immutable model selects no graph proof footprint.</summary>
    private sealed class UnselectedSaveUnit : IMySqlGraphMutationUnit<int>, IMySqlGraphHostSaveUnit
    {
        private readonly MySqlGraphMutationGroup _group;
        private readonly Func<CancellationToken, Task<int>> _saveChanges;

        private MySqlGraphRuntimeFacts? _runtime;

        public UnselectedSaveUnit(
            MySqlGraphMutationGroup group,
            Func<CancellationToken, Task<int>> saveChanges
        )
        {
            _group = group;
            _saveChanges = saveChanges;
        }

        public bool HasSelectedWrites => false;
        public GraphBinding Binding => _group.Scope.Binding;
        public GraphExecutionScope Execution => _group.Execution;

        public async ValueTask<int> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(scope, _group.Scope)
                || !GraphModelMapping.GetHostProofIndex(Binding.Context.Model)
                    .IsEmpty)
            {
                throw new InvalidOperationException("The unselected native save lost its exact empty model footprint.");
            }

            scope.Validate(cancellationToken);
            _runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            scope.Boundary.RecordPossibleEffect();
            using var loan = scope.Lease.ObserveEfQueryExecution();
            var result = await _saveChanges(cancellationToken)
                .ConfigureAwait(false);

            scope.Validate(cancellationToken);

            return result;
        }

        public ValueTask QuiesceAsync(
            Exception? primary
        ) => ValueTask.CompletedTask;

        public ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cancellationToken
        )
        {
            // WHY: This unselected unit only interprets the cleanup witness; other contract branches perform IO.

            witness.RequireFor(scope);

            if (_runtime is { } runtime
                && MySqlGraphMutationBoundaryRunner.IsQualifiedNativeHostAbort(
                    scope,
                    boundary,
                    witness,
                    runtime))
            {
                return ValueTask.FromResult(MySqlGraphMutationReconciliation.NativeHostAborted);
            }

            var restored = ReferenceEquals(scope, _group.Scope)
                && witness is { Active: true, AddressFailure: null }
                && boundary is
                {
                    HasQualifiedRollbackMarker: true,
                    MarkerRolledBack: true,
                    MarkerReleased: true,
                    FinalIdentityVerified: true,
                    CleanupFailures.Count: 0,
                };

            return ValueTask.FromResult(
                restored
                    ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                    : MySqlGraphMutationReconciliation.Unverified);
        }

        public void Complete(
            MySqlGraphMutationScope scope
        )
        {
            if (!ReferenceEquals(scope, _group.Scope)
                || !scope.Boundary.CompletionValidated)
            {
                throw new InvalidOperationException("The unselected native save has not completed its actual frame.");
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>Owns only this save's actual plan, protection, attempt and provisional native journal.</summary>
    /// <summary>Lends exactly one native EF child; lifecycle and proof meaning remain with their owners.</summary>
    private sealed class NativeSaveOwner
        : GraphHostProofSaveOwner
    {
        private readonly MySqlGraphAdjacencyHostSave _adjacency;
        private readonly MySqlGraphNativeProofGuard? _guard;
        private readonly MySqlGraphHostProofAuthority.Participation? _participation;
        private readonly GraphContextRental _rental;
        private readonly MySqlGraphMutationScope _scope;
        private IDisposable? _commandObservation;

        private MySqlGraphHostProofAuthority.EfLoan? _loan;

        public NativeSaveOwner(
            MySqlGraphMutationScope scope,
            GraphContextRental rental,
            MySqlGraphHostProofAuthority.Participation? participation,
            MySqlGraphNativeProofGuard? guard,
            MySqlGraphAdjacencyHostSave adjacency
        )
        {
            _scope = scope;
            _rental = rental;
            _participation = participation;
            _guard = guard;
            _adjacency = adjacency;
        }

        internal override void ValidateFrame(
            GraphContextRental actualRental,
            GraphExecutionScope execution,
            IRelationalConnection connection
        )
        {
            // WHY: Rental is a value capture. Both full lease stamps must still validate;
            // comparing their live context references then identifies the same borrowed rental.
            _rental.Validate();
            actualRental.Validate();

            if (!ReferenceEquals(_rental.Context, actualRental.Context)
                || !ReferenceEquals(_scope.Execution, execution)
                || !ReferenceEquals(_scope.Lease.Connection, connection))
            {
                throw GraphHostProofSavePlan.Invalid("The Host save does not borrow this exact protected frame.");
            }

            _scope.Validate(execution.CancellationToken);
            _guard?.Validate();
            _adjacency.Validate();
            _participation?.Validate();
        }

        internal override void BeginEfChild()
        {
            if (_participation is null)
            {
                _commandObservation = _scope.Lease.ObserveEfQueryExecution();

                return;
            }

            var loan = _scope.NativeFrame!.BeginEfChild(_participation);
            _loan = loan;

            try
            {
                var logger = _scope.Lease.Context.GetService<IRelationalCommandDiagnosticsLogger>()
                        as MySqlGraphHostProofCommandDiagnostics
                    ?? throw GraphHostProofSavePlan.Invalid("The actual native Host command observer was replaced.");

                _commandObservation = logger.ObserveEfCommands(_scope.Lease);
            }
            catch
            {
                _loan = null;

                try
                {
                    loan.Dispose();
                }
                catch (Exception cleanup)
                {
                    _scope.Boundary.RecordCleanup(cleanup);
                }

                throw;
            }
        }

        internal override void EndEfChild()
        {
            var loan = _loan;
            _loan = null;
            var observation = _commandObservation;
            _commandObservation = null;
            Exception? failure = null;
            Dispose(observation);
            Dispose(loan);
            GraphReadCleanup.Throw(failure);

            return;

            void Dispose(
                IDisposable? owner
            )
            {
                try
                {
                    owner?.Dispose();
                }
                catch (Exception cleanup)
                {
                    if (_scope.Boundary.PrimaryFailure is not null)
                    {
                        _scope.Boundary.RecordCleanup(cleanup);
                    }
                    else
                    {
                        failure = cleanup;
                        _scope.Boundary.RecordPrimary(cleanup);
                    }
                }
            }
        }

        internal override void RecordPrimary(
            Exception primary
        ) => _scope.Boundary.RecordPrimary(primary);

        internal override void RecordCleanup(
            Exception cleanup
        ) => _scope.Boundary.RecordCleanup(cleanup);
    }
}
