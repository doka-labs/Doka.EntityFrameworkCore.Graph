namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Coordinates one frozen Host save through shared native protection and derived-state owners.</summary>
internal sealed class GraphRelationalHostSaveCoordinator : GraphHostSaveCoordinator
{
    private readonly GraphRelationalReadPlatform _platform;
    private readonly IServiceProvider _services;

    private bool _executing;

    public GraphRelationalHostSaveCoordinator(
        IServiceProvider services,
        GraphRelationalReadPlatform platform
    )
    {
        _services = services;
        _platform = platform;
    }

    internal override GraphExecutionScope? BorrowExecution(
        DbContext context
    ) => Executor()
        .BorrowExecution(context);

    internal override Task<int> ExecuteAsync(
        DbContext context,
        GraphExecutionScope execution,
        Func<CancellationToken, Task<int>> saveChanges,
        CancellationToken cancellationToken
    )
    {
        if (_executing)
        {
            throw GraphHostProofSavePlan.Invalid("Await the current coordinated Host save before starting another.");
        }

        _executing = true;
        GraphHostMutationPlan? plan = null;

        try
        {
            var active = Executor()
                .BorrowHostStore(context);

            execution = active?.Execution ?? execution;
            plan = GraphHostMutationPlan.Create(context, execution, active?.Binding.Descriptor);
            plan.CaptureEntries();

            if (!plan.HasSelectedWrites
                && active is null)
            {
                plan.Dispose();
                _executing = false;

                return saveChanges(cancellationToken);
            }

            if (!plan.HasSelectedWrites
                && active is not null)
            {
                return ExecuteUnselectedAsync(plan, active, saveChanges, cancellationToken);
            }

            return ExecutePreparedAsync(plan, active, saveChanges, cancellationToken);
        }
        catch
        {
            _executing = false;
            plan?.Dispose();

            throw;
        }
    }

    private async Task<int> ExecuteUnselectedAsync(
        GraphHostMutationPlan plan,
        GraphRelationalMutationStore active,
        Func<CancellationToken, Task<int>> saveChanges,
        CancellationToken cancellationToken
    )
    {
        using (plan)
        {
            try
            {
                // WHY: Effects consumers may persist Host representation counters and journals.
                // The frozen plan proves that no graph source/feature needs maintenance here.
                return await Executor()
                    .ExecuteHostSaveAsync(
                        active.Binding,
                        active.GraphKey,
                        plan.Execution,
                        plan,
                        (store, currentCancellationToken) =>
                            PersistAsync(plan, store, null, null, saveChanges, currentCancellationToken),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                _executing = false;
            }
        }
    }

    private async Task<int> ExecutePreparedAsync(
        GraphHostMutationPlan plan,
        GraphRelationalMutationStore? active,
        Func<CancellationToken, Task<int>> saveChanges,
        CancellationToken cancellationToken
    )
    {

        using (plan)
        using (var targets = new GraphRelationalHostSaveTargets(plan))
        {
            try
            {
                await targets
                    .ResolveAsync(_platform, active, cancellationToken)
                    .ConfigureAwait(false);


                var first = targets.Targets.Count != 0
                    ? targets.Targets[0]
                    : throw GraphHostProofSavePlan.Invalid(
                        "The selected Host save has no complete native graph domain.");

                return await Executor()
                    .ExecuteHostSaveAsync(
                        first.Binding,
                        first.GraphKey,
                        plan.Execution,
                        plan,
                        async (store, currentCancellationToken) =>
                        {
                            // WHY: Both Host-save paths await this callback before releasing the outer targets.
                            // ReSharper disable once AccessToDisposedClosure
                            await store
                                .BindHostDefinitionsAsync(targets.Targets, currentCancellationToken)
                                .ConfigureAwait(false);


                            // WHY: This work owner is disposed before its callback and the outer targets scope end.
                            // ReSharper disable once AccessToDisposedClosure
                            var owner = new GraphRelationalHostSaveWork(plan, targets, store, Executor());
                            await using var ownerDisposal = owner.ConfigureAwait(false);
                            await owner
                                .PrepareAsync(currentCancellationToken)
                                .ConfigureAwait(false);


                            // WHY: Both callbacks finish before the targets and frozen Host plan are released.
                            using var indexes = plan.Index.Definitions.Any(GraphNodeIndexImpact.HasSynchronous)
                                ? GraphNodeIndexHostSave.Create(
                                    plan,

                                    // WHY: The synchronous index callback reads targets.Binding before the targets are
                                    // released.
                                    // ReSharper disable once AccessToDisposedClosure
                                    targets.Binding,
                                    (change, _, _) => ValueTask.FromResult<IReadOnlyList<GraphInstanceKey>>(

                                        // WHY: The synchronous index callback reads targets before the targets are
                                        // released.
                                        // ReSharper disable once AccessToDisposedClosure
                                        targets
                                            .ForEntry(change.Entry)
                                            .Where(target => ReferenceEquals(
                                                target.Binding.Descriptor,
                                                change.Binding.Definition))
                                            .Select(target => target.GraphKey)
                                            .ToArray()))
                                : null;

                            if (indexes is not null)
                            {
                                await indexes
                                    .PrepareAsync(currentCancellationToken)
                                    .ConfigureAwait(false);
                            }

                            return await PersistAsync(
                                    plan,
                                    store,
                                    owner,
                                    indexes,
                                    saveChanges,
                                    currentCancellationToken)
                                .ConfigureAwait(false);
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            finally
            {
                _executing = false;
            }
        }
    }

    private static async Task<int> PersistAsync(
        GraphHostMutationPlan plan,
        GraphRelationalMutationStore store,
        GraphRelationalHostSaveWork? work,
        GraphNodeIndexHostSave? indexes,
        Func<CancellationToken, Task<int>> saveChanges,
        CancellationToken cancellationToken
    )
    {
        var state = plan.Rental.Context.GetService<GraphHostProofScopeState>();
        var native = store as GraphRelationalDbMutationStore
            ?? throw GraphHostProofSavePlan.Invalid(
                "The Host save requires its actual native row store.");

        var persistence = new SaveOwner(native);
        using var attempt = new GraphHostProofSaveAttempt(plan.CreateSavePlan(), persistence, plan.Execution);
        state.Install(attempt);
        var confirmationAttempted = false;

        try
        {
            await store
                .BeforeHostEffectsAsync(cancellationToken)
                .ConfigureAwait(false);

            var result = await saveChanges(cancellationToken)
                .ConfigureAwait(false);


            if ((!attempt.HasCapturedOutputs && (plan.HasSelectedWrites || attempt.HasObservedBatch || result != 0))
                || (plan.HasSelectedWrites && persistence.Receipt is null))
            {
                throw GraphHostProofSavePlan.Invalid(
                    "The Host delegate did not complete its genuine admitted EF save.");
            }

            if (persistence.Receipt is { } receipt)
            {
                confirmationAttempted = true;
                native.ConfirmHostEffects(receipt);
            }

            if (work is not null)
            {
                await work
                    .FinishAsync(attempt, cancellationToken)
                    .ConfigureAwait(false);

            }

            if (indexes is not null)
            {
                await indexes
                    .CompleteAsync(attempt, store.ReadSession, cancellationToken)
                    .ConfigureAwait(false);
            }

            return result;
        }
        catch (Exception primary)
        {
            if (!confirmationAttempted
                && persistence.Receipt is { } completed)
            {
                // WHY: A Host validator may fail after its one awaited EF save completed. Its
                // real completed receipt still proves that native child; failure is not proof itself.
                if (store.Boundary.PrimaryFailure is null)
                {
                    store.Boundary.RecordPrimary(primary);
                }

                try
                {
                    native.ConfirmHostEffects(completed);
                }
                catch (Exception cleanup)
                {
                    if (!ReferenceEquals(cleanup, primary))
                    {
                        store.Boundary.RecordCleanup(cleanup);
                    }
                }
            }

            throw;
        }
        finally
        {
            state.Release(attempt);
        }
    }

    private GraphRelationalMutationExecutor Executor() => _services
        .GetServices<GraphMutationExecutor>()
        .OfType<GraphRelationalMutationExecutor>()
        .Single();

    /// <summary>Connects the existing EF admission owner to the actual shared native frame.</summary>
    private sealed class SaveOwner : GraphHostProofSaveOwner
    {
        private readonly GraphRelationalDbMutationStore _store;
        private bool _failed;

        private GraphRelationalHostCommandDiagnostics.Loan? _loan;

        public SaveOwner(
            GraphRelationalDbMutationStore store
        )
        {
            _store = store;
        }

        internal GraphRelationalHostCommandDiagnostics.Receipt? Receipt { get; private set; }

        internal override void ValidateFrame(
            GraphContextRental rental,
            GraphExecutionScope execution,
            IRelationalConnection connection
        ) => _store.ValidateHostFrame(rental.Context, execution, connection, execution.CancellationToken);

        internal override void BeginEfChild()
        {
            var observer = _store.Binding.Context.GetService<IRelationalCommandDiagnosticsLogger>()
                    as GraphRelationalHostCommandDiagnostics
                ?? throw GraphHostProofSavePlan.Invalid("The actual native Host command observer was replaced.");

            _loan = observer.Observe(_store);
        }

        internal override void EndEfChild()
        {
            var loan = _loan;
            _loan = null;

            if (loan is null)
            {
                return;
            }

            try
            {
                if (!_failed)
                {
                    Receipt = loan.Finish();
                }
            }
            finally
            {
                loan.Dispose();
            }
        }

        internal override void RecordPrimary(
            Exception primary
        )
        {
            _failed = true;

            if (_store.Boundary.PrimaryFailure is null)
            {
                _store.Boundary.RecordPrimary(primary);
            }
            else if (!ReferenceEquals(_store.Boundary.PrimaryFailure, primary))
            {
                _store.Boundary.RecordCleanup(primary);
            }
        }

        internal override void RecordCleanup(
            Exception cleanup
        ) => _store.Boundary.RecordCleanup(cleanup);
    }
}
