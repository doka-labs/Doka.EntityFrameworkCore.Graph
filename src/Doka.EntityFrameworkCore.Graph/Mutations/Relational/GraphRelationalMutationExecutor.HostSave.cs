namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor
{
    /// <summary>Gets whether the current group records the edge changes of this graph instance.</summary>
    /// <remarks>
    /// One Host save can change several graphs and instances. The effect relation belongs to the instance of the group
    /// and has no column for another one.
    /// </remarks>
    internal bool CapturesHostDirect(
        GraphRelationalMutationStore store
    ) => _active is { Direct: not null } frame && ReferenceEquals(frame.Store, store);

    /// <summary>Borrows only the actual active frame's execution; another Host context cannot inherit it.</summary>
    internal GraphExecutionScope? BorrowExecution(
        DbContext context
    )
    {
        var frame = _active;

        if (frame is null)
        {
            return null;
        }

        if (frame.Closed
            || !ReferenceEquals(frame.Store.Binding.Context, context))
        {
            throw new InvalidOperationException("The active graph frame belongs to another Host rental.");
        }

        return frame.Store.Execution;
    }

    /// <summary>Borrows only the actual active native owner for coordinated Host domain preparation.</summary>
    internal GraphRelationalMutationStore? BorrowHostStore(
        DbContext context
    )
    {
        _ = BorrowExecution(context);

        return _active?.Store;
    }

    /// <summary>Runs the explicit Host delegate on its original frame and preserves failure identity.</summary>
    internal Task<int> ExecuteHostSaveAsync(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        GraphExecutionScope execution,
        GraphHostMutationPlan plan,
        [InstantHandle(RequireAwait = true)] Func<GraphRelationalMutationStore, CancellationToken, Task<int>> work,
        CancellationToken cancellationToken,
        Exception? preparationFailure = null
    )
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(work);

        if (_active is { } frame)
        {
            return BorrowAsync(
                frame,
                binding,
                execution,
                plan,
                work,
                preparationFailure,
                cancellationToken);
        }

        ValidatePlan(binding, execution, plan);
        var unit = new Unit<int>(
            this,
            binding,
            null,
            execution,
            (store, currentCancellationToken) => new ValueTask<int>(work(store, currentCancellationToken)),
            allowChildren: false,
            requireInstance: false);

        return GraphRelationalMutationBoundaryRunner
            .RunAsync<Unit<int>, GraphRelationalMutationStore, GraphRelationalMutationStoreWitness, int>(
                unit,
                _factory.CreateBoundary(),
                new ScopeFactory(_factory, graphKey),
                cancellationToken,
                preparationFailure);
    }

    private static void ValidatePlan(
        GraphBinding binding,
        GraphExecutionScope execution,
        GraphHostMutationPlan plan
    )
    {
        plan.Validate();

        if (!ReferenceEquals(plan.Rental.Context, binding.Context)
            || !ReferenceEquals(plan.Execution, execution))
        {
            throw GraphHostProofSavePlan.Invalid(
                "The coordinated Host save must retain its captured plan rental and execution.");
        }
    }

    private static async Task<int> BorrowAsync(
        Frame active,
        GraphBinding binding,
        GraphExecutionScope execution,
        GraphHostMutationPlan plan,
        Func<GraphRelationalMutationStore, CancellationToken, Task<int>> work,
        Exception? preparationFailure,
        CancellationToken cancellationToken
    )
    {
        var countsAsChild = active is { AllowChildren: true, Busy: false, Handing: false };
        var ownsSave = false;

        try
        {
            ValidatePlan(binding, execution, plan);

            if (active.Closed
                || active.SavingHost
                || !ReferenceEquals(active.Store.Binding.Context, binding.Context)
                || !ReferenceEquals(active.Store.Execution, execution))
            {
                throw new InvalidOperationException("The coordinated Host save must retain its original frame.");
            }

            if (active.Handing
                && plan.HasSelectedWrites)
            {
                throw GraphHostProofSavePlan.Invalid(
                    "An effects consumer cannot change selected graph originals or feature rows.");
            }

            // WHY: The actual frozen plan can authorize unselected Host counters and journals
            // during effect consumption; those writes do not create another graph mutation child.
            GraphReadCleanup.Throw(active.Failure);
            GraphReadCleanup.Throw(preparationFailure);
            active.SavingHost = true;
            ownsSave = true;

            if (countsAsChild)
            {
                active.Busy = true;
            }

            active.Store.Execution.Checkpoint(cancellationToken);
            var result = await work(active.Store, cancellationToken)
                .ConfigureAwait(false);

            active.Store.Execution.Checkpoint(cancellationToken);

            if (countsAsChild)
            {
                // WHY: A direct Host-save group child has its own receipt slot. A Host callback
                // inside a node/instance operation is already counted by that enclosing child.
                active.Completed++;
            }

            return result;
        }
        catch (Exception primary)
        {
            active.Failure ??= primary;

            throw;
        }
        finally
        {
            if (ownsSave)
            {
                active.SavingHost = false;

                if (countsAsChild)
                {
                    active.Busy = false;
                }
            }
        }
    }
}
