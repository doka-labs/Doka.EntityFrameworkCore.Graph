namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationGroup
{
    internal async Task<T> ExecuteChildAsync<T>(
        IMySqlGraphMutationUnit<T> unit,
        CancellationToken cancellationToken,
        Exception? preparationFailure = null,
        bool hostSave = false
    )
    {
        var unselectedHostSave = hostSave && unit is IMySqlGraphHostSaveUnit { HasSelectedWrites: false };

        if (_closed
            || (_handing && !unselectedHostSave)
            || (_busy && !hostSave))
        {
            var failure = new InvalidOperationException("Await the current mutation before starting another child.");
            _failure ??= ExceptionDispatchInfo.Capture(failure);
            await unit
                .DisposeAsync()
                .ConfigureAwait(false);

            throw failure;
        }

        if (_failure is { } previous)
        {
            try
            {
                await unit
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                Scope.Boundary.RecordCleanup(cleanup);
            }

            previous.Throw();
        }

        var wasBusy = _busy;
        _busy = true;
        var registered = false;

        try
        {
            Register(unit);
            registered = true;
            RequireChild(unit, preparationFailure);
            var result = await unit
                .ExecuteAsync(Scope, cancellationToken)
                .ConfigureAwait(false);

            await unit
                .QuiesceAsync(null)
                .ConfigureAwait(false);

            Scope.Validate(cancellationToken);
            if (_compositeDepth == 0
                && !wasBusy
                && (!hostSave || unit is IMySqlGraphHostSaveUnit { HasSelectedWrites: true }))
            {
                _completed++;
            }

            return result;
        }
        catch (Exception failure)
        {
            _failure ??= ExceptionDispatchInfo.Capture(failure);

            if (!registered)
            {
                try
                {
                    await unit
                        .DisposeAsync()
                        .ConfigureAwait(false);
                }
                catch (Exception cleanup)
                {
                    Scope.Boundary.RecordCleanup(cleanup);
                }
            }

            throw;
        }
        finally
        {
            _busy = wasBusy;
        }
    }

    private void Register<T>(
        IMySqlGraphMutationUnit<T> unit
    )
    {
        Execution.Retain(1);

        try
        {
            _children.Add(new Child<T>(unit));
        }
        catch
        {
            Execution.Release(1);

            throw;
        }
    }

    private void RequireChild<T>(
        IMySqlGraphMutationUnit<T> unit,
        Exception? preparationFailure
    )
    {
        if (!ReferenceEquals(unit.Execution, Execution))
        {
            throw new InvalidOperationException(
                "A mutation child must share the outer execution clock and budget.");
        }

        if (preparationFailure is not null)
        {
            GraphReadCleanup.Throw(preparationFailure);
        }

        unit.Binding.Validate();
        Scope.Lease.ValidateChildRental(unit.Binding.Rental);
    }

    // WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
    // when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000
    // calls): a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a
    // suspending call allocates 104 B against 96 B.
    private interface IChild
    {
        ValueTask QuiesceAsync(
            Exception? primary
        );

        ValueTask<MySqlGraphMutationReconciliation> ReconcileAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cancellationToken
        );

        void Complete(
            MySqlGraphMutationScope scope
        );

        ValueTask DisposeAsync();
    }

    private sealed class Child<T> : IChild
    {
        private readonly IMySqlGraphMutationUnit<T> _unit;

        public Child(
            IMySqlGraphMutationUnit<T> unit
        )
        {
            _unit = unit;
        }

        public ValueTask QuiesceAsync(
            Exception? primary
        ) => _unit.QuiesceAsync(primary);

        public ValueTask<MySqlGraphMutationReconciliation> ReconcileAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cancellationToken
        ) => _unit.ReconcileRollbackAsync(scope, boundary, witness, cancellationToken);

        public void Complete(
            MySqlGraphMutationScope scope
        ) => _unit.Complete(scope);

        public ValueTask DisposeAsync() => _unit.DisposeAsync();
    }

    internal interface ICapture
    {
        bool CaptureDirect { get; }
    }

    private sealed class CallbackUnit<TGraphKey, TResult> : MySqlGraphEdgeWriter.Unit<TGraphKey, TResult>
        where TGraphKey : notnull
    {
        private readonly Func<CancellationToken, Task<TResult>> _work;
        private MySqlGraphWriteProtection.MaintenanceScope? _protection;

        internal CallbackUnit(
            GraphMutationBinding<TGraphKey> binding,
            Func<CancellationToken, Task<TResult>> work,
            CancellationToken cancellationToken
        ) : base(binding, cancellationToken)
        {
            _work = work;
        }

        public override async ValueTask<TResult> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            _protection = await MySqlGraphWriteProtection
                .InspectAsync(
                    scope,
                    Binding,
                    OperationBinding.Graph.Key,
                    Binding.Descriptor.Sources,
                    SourceGuard,
                    cancellationToken)
                .ConfigureAwait(false);

            Protection = _protection.Protection;
            await RequireGroupVersionAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            SealSourceBefore();
            await VerifyProofsAsync(null, cancellationToken)
                .ConfigureAwait(false);

            return await _work(cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
