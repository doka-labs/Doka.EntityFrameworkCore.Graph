namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Runs shared graph mutation semantics through one provider-owned protected row store.</summary>
internal abstract partial class GraphRelationalMutationExecutor : GraphMutationExecutor
{
    private readonly GraphRelationalMutationStoreFactory _factory;
    private Frame? _active;

    protected GraphRelationalMutationExecutor(
        GraphRelationalMutationStoreFactory factory
    )
    {
        _factory = factory;
    }

    /// <inheritdoc />
    internal override string ProviderName => _factory.ProviderName;

    /// <inheritdoc />
    protected override GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    ) => new(
        GraphSupportStatus.Conditional,
        [new GraphSupportRequirement("CompatibleProtectedNativeHostMutationTransactionRequired")]);

    /// <summary>Runs an actual mutation or borrows the current awaited group's original native owner.</summary>
    private Task<TResult> RunAsync<TGraphKey, TResult>(
        GraphMutationBinding<TGraphKey> binding,
        Func<GraphRelationalMutationStore, CancellationToken, ValueTask<TResult>> work,
        CancellationToken cancellationToken,
        bool allowChildren = false,
        GraphExecutionScope? sharedExecution = null
    )
        where TGraphKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        binding.HostBinding.ValidateReferenceAddress();

        if (_active is { } frame)
        {
            return ChildAsync(frame, binding, work, cancellationToken);
        }

        var execution = sharedExecution ?? new GraphExecutionScope(binding.Options, cancellationToken);
        var boundary = _factory.CreateBoundary();
        var unit = new Unit<TResult>(this, binding.HostBinding, binding, execution, work, allowChildren);
        var factory = new ScopeFactory(_factory, binding.GraphInstance);

        return GraphRelationalMutationBoundaryRunner
            .RunAsync<Unit<TResult>, GraphRelationalMutationStore, GraphRelationalMutationStoreWitness, TResult>(
                unit,
                boundary,
                factory,
                cancellationToken);
    }

    private static async Task<TResult> ChildAsync<TGraphKey, TResult>(
        Frame frame,
        GraphMutationBinding<TGraphKey> binding,
        Func<GraphRelationalMutationStore, CancellationToken, ValueTask<TResult>> work,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        if (!frame.AllowChildren
            || frame.Busy
            || frame.Handing
            || frame.Closed)
        {
            var failure = new InvalidOperationException("Await the current mutation before starting another child.");
            frame.Failure ??= failure;

            throw failure;
        }

        if (frame.Failure is { } previous)
        {
            GraphReadCleanup.Throw(previous);
        }

        if (frame.TypedBinding is not GraphMutationBinding<TGraphKey> original)
        {
            throw new ArgumentException("A mutation group must retain its complete typed graph identity.");
        }

        original.RequireSameGraph(binding);
        frame.Busy = true;

        try
        {
            frame.Store.Execution.Checkpoint(cancellationToken);
            var result = await work(frame.Store, cancellationToken)
                .ConfigureAwait(false);

            frame.Store.Execution.Checkpoint(cancellationToken);
            frame.Completed++;

            return result;
        }
        catch (Exception failure)
        {
            frame.Failure ??= failure;

            throw;
        }
        finally
        {
            frame.Busy = false;
        }
    }

    internal void Changed() => (_active
            ?? throw GraphRelationalMutationRows.Invariant("A direct graph change has no owning mutation frame."))
        .Changed =
        true;

    private sealed class Frame
    {
        public Frame(
            GraphRelationalMutationStore store,
            GraphMutationBinding? binding,
            bool allowChildren
        )
        {
            Store = store;
            TypedBinding = binding;
            AllowChildren = allowChildren;
        }

        internal GraphRelationalMutationStore Store { get; }
        internal GraphMutationBinding? TypedBinding { get; }
        internal bool AllowChildren { get; }
        internal bool Busy { get; set; }
        internal bool Handing { get; set; }
        internal bool SavingHost { get; set; }
        internal bool Closed { get; set; }
        internal bool Ended { get; set; }
        internal long Completed { get; set; }
        internal bool Changed { get; set; }
        internal Exception? Failure { get; set; }
        internal List<IAsyncDisposable>? Resources { get; set; }
        internal GraphRelationalDirectEffects? Direct { get; set; }
        internal GraphEffectLifetime? EffectLifetime { get; set; }
    }

    private sealed class ScopeFactory : IGraphRelationalMutationScopeFactory<GraphRelationalMutationStore>
    {
        private readonly GraphRelationalMutationStoreFactory _factory;
        private readonly GraphInstanceKey _graphKey;

        public ScopeFactory(
            GraphRelationalMutationStoreFactory factory,
            GraphInstanceKey graphKey
        )
        {
            _factory = factory;
            _graphKey = graphKey;
        }

        public ValueTask<GraphRelationalMutationStore> OpenAsync(
            GraphBinding binding,
            GraphExecutionScope execution,
            GraphRelationalMutationBoundary boundary,
            CancellationToken cancellationToken
        ) => _factory.OpenAsync(binding, _graphKey, execution, boundary, cancellationToken);
    }

    private sealed class Unit<TResult> : IGraphRelationalMutationUnit<GraphRelationalMutationStore,
        GraphRelationalMutationStoreWitness, TResult>
    {
        private readonly bool _allowChildren;
        private readonly GraphRelationalMutationExecutor _executor;
        private readonly bool _requireInstance;
        private readonly GraphMutationBinding? _typedBinding;
        private readonly Func<GraphRelationalMutationStore, CancellationToken, ValueTask<TResult>> _work;

        private Frame? _frame;

        public Unit(
            GraphRelationalMutationExecutor executor,
            GraphBinding binding,
            GraphMutationBinding? typedBinding,
            GraphExecutionScope execution,
            Func<GraphRelationalMutationStore, CancellationToken, ValueTask<TResult>> work,
            bool allowChildren,
            bool requireInstance = true
        )
        {
            _executor = executor;
            _typedBinding = typedBinding;
            _work = work;
            _allowChildren = allowChildren;
            _requireInstance = requireInstance;
            Binding = binding;
            Execution = execution;
        }

        public GraphBinding Binding { get; }
        public GraphExecutionScope Execution { get; }

        public async ValueTask<TResult> ExecuteAsync(
            GraphRelationalMutationStore scope,
            CancellationToken cancellationToken
        )
        {
            if (_executor._active is not null)
            {
                throw new InvalidOperationException("The actual scoped executor already owns a mutation frame.");
            }

            _frame = new Frame(scope, _typedBinding, _allowChildren);
            _executor._active = _frame;
            await scope
                .ProtectDefinitionAsync(scope.GraphKey, cancellationToken)
                .ConfigureAwait(false);

            if (_requireInstance)
            {
                await GraphRelationalMutationRows
                    .RequireInstanceAsync(scope, cancellationToken)
                    .ConfigureAwait(false);
            }

            var result = await _work(scope, cancellationToken)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(_frame.Failure);

            return result;
        }

        public async ValueTask QuiesceAsync(
            Exception? primary
        )
        {
            if (_frame is { } frame)
            {
                frame.Closed = true;

                if (frame.EffectLifetime is { } lifetime)
                {
                    await lifetime
                        .CloseAsync()
                        .ConfigureAwait(false);
                }
            }
        }

        public ValueTask<GraphRelationalMutationReconciliation> ReconcileRollbackAsync(
            GraphRelationalMutationStore scope,
            GraphRelationalMutationStoreWitness witness,
            CancellationToken cleanupCancellationToken
        ) => scope.ReconcileAsync(witness, cleanupCancellationToken);

        public void Complete(
            GraphRelationalMutationStore scope
        ) { }

        public async ValueTask DisposeAsync()
        {
            if (_frame is { Resources: { } resources } frame)
            {
                for (var index = resources.Count - 1; index >= 0; index--)
                {
                    try
                    {
                        await resources[index]
                            .DisposeAsync()
                            .ConfigureAwait(false);
                    }
                    catch (Exception cleanup)
                    {
                        frame.Store.Boundary.RecordCleanup(cleanup);
                    }
                }

                frame.Store.Execution.Release(resources.Count);
                resources.Clear();
            }

            if (ReferenceEquals(_executor._active, _frame))
            {
                _executor._active = null;
            }
        }
    }
}
