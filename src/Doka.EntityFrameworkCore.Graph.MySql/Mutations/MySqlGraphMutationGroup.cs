namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains child owners on the actual EF scoped executor and its original native rental.</summary>
internal sealed class MySqlGraphMutationGroup
{
    private readonly List<IChild> _children = [];
    private readonly MySqlGraphMutationExecutor _executor;
    private bool _busy;
    private bool _changed;
    private bool _closed;
    private long _completed;
    private int _compositeDepth;
    private HashSet<GraphVersionState>? _consumedVersions;
    private IMySqlGraphDirectEffects? _direct;
    private GraphEffectLifetime? _effectLifetime;
    private ExceptionDispatchInfo? _failure;
    private object? _graph;
    private bool _handing;

    private MySqlGraphMutationGroup(
        MySqlGraphMutationExecutor executor,
        MySqlGraphMutationScope scope,
        bool captureDirect
    )
    {
        _executor = executor;
        Scope = scope;
        CaptureDirect = captureDirect;
    }

    internal MySqlGraphMutationScope Scope { get; }
    internal GraphExecutionScope Execution => Scope.Execution;
    internal GraphGroupReceipt Receipt => new(_completed, _changed);
    internal bool CaptureDirect { get; }

    internal GraphEffectLifetime EffectLifetime => _effectLifetime ??= new GraphEffectLifetime();
    internal IMySqlGraphHostChangePublisher? HostPublisher => _direct as IMySqlGraphHostChangePublisher;

    internal GraphMutationBinding<TGraphKey> BindingFor<TGraphKey>()
        where TGraphKey : notnull => _graph as GraphMutationBinding<TGraphKey>
        ?? throw new InvalidOperationException("The requested effect belongs to another typed group binding.");

    internal bool IsVersionConsumed(
        GraphVersionState state
    ) => _consumedVersions?.Contains(state) is true;

    internal void MarkVersionConsumed(
        GraphVersionState state
    )
    {
        if (_consumedVersions?.Contains(state) is true)
        {
            return;
        }

        Execution.Retain(1);

        try
        {
            (_consumedVersions ??= new HashSet<GraphVersionState>(ReferenceEqualityComparer.Instance)).Add(state);
        }
        catch
        {
            Execution.Release(1);

            throw;
        }
    }

    internal static MySqlGraphMutationGroup? Find(
        GraphBinding binding
    )
    {
        binding.Validate();
        var executor = ((IInfrastructure<IServiceProvider>)binding.Context)
            .Instance
            .GetServices<GraphMutationExecutor>()
            .OfType<MySqlGraphMutationExecutor>()
            .SingleOrDefault();

        var group = executor?.ActiveGroup;

        if (group is not null)
        {
            group.Scope.Lease.ValidateChildRental(binding.Rental);

            if (!ReferenceEquals(group.Scope.Lease.Context, binding.Context))
            {
                throw new InvalidOperationException("The mutation group belongs to another actual context rental.");
            }
        }

        return group;
    }

    internal static IMySqlGraphMutationUnit<T> Compose<T>(
        IMySqlGraphMutationUnit<T> unit
    ) => new Composition<T>(unit);

    internal void RequireGraph<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
    {
        Scope.Validate(CancellationToken.None);

        if (_graph is null)
        {
            _graph = binding;
        }
        else if (_graph is GraphMutationBinding<TGraphKey> original)
        {
            original.RequireSameGraph(binding);
        }
        else
        {
            throw new ArgumentException("A child operation must retain its group's complete graph identity.");
        }
    }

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
            Execution.Retain(1);

            try
            {
                _children.Add(new Child<T>(unit));
                registered = true;
            }
            catch
            {
                Execution.Release(1);

                throw;
            }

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

    internal static async Task<TResult> RunCompositeAsync<TGraphKey, TResult>(
        GraphMutationBinding<TGraphKey> binding,
        Func<CancellationToken, Task<TResult>> work,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        if (Find(binding.HostBinding) is { } current)
        {
            current.RequireGraph(binding);
            current.ThrowIfFailed();

            var outermost = current._compositeDepth == 0;
            current._compositeDepth++;

            try
            {
                var result = await work(cancellationToken)
                    .ConfigureAwait(false);

                if (outermost)
                {
                    current._completed++;
                }

                return result;
            }
            catch (Exception failure)
            {
                current._failure ??= ExceptionDispatchInfo.Capture(failure);

                throw;
            }
            finally
            {
                current._compositeDepth--;
            }
        }

        return await MySqlGraphMutationBoundaryRunner
            .RunAsync(
                new CallbackUnit<TGraphKey, TResult>(binding, work, cancellationToken),
                cancellationToken)
            .ConfigureAwait(false);
    }

    internal static async Task HandAsync(
        GraphBinding binding,
        Func<CancellationToken, Task> consume,
        CancellationToken cancellationToken
    )
    {
        var group = Find(binding)
            ?? throw new InvalidOperationException("Correlated results require their actual mutation owner.");

        group.BeginHanding();
        Exception? failure = null;

        try
        {
            await consume(cancellationToken)
                .ConfigureAwait(false);

            group.Scope.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
            group._failure ??= ExceptionDispatchInfo.Capture(primary);
        }

        try
        {
            await group
                .EndHandingAsync()
                .ConfigureAwait(false);
        }
        catch (Exception cleanup)
        {
            if (failure is null)
            {
                failure = cleanup;
                group._failure ??= ExceptionDispatchInfo.Capture(cleanup);
            }
            else
            {
                group.Scope.Boundary.RecordCleanup(cleanup);
            }
        }

        GraphReadCleanup.Throw(failure);
    }

    internal static ValueTask Record<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope scope,
        GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey> change,
        CancellationToken operationCancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        scope.Execution.Checkpoint(operationCancellationToken);

        var group = Find(scope.Binding)
            ?? throw new InvalidOperationException("A direct effect requires its actual mutation owner.");

        if (!ReferenceEquals(group.Scope, scope)
            || group._handing
            || group._closed)
        {
            throw new InvalidOperationException("A direct effect cannot escape its actual mutation frame.");
        }

        group._changed = true;

        return group.CaptureDirect
            ? (group._direct ?? throw new InvalidOperationException("The requested native direct relation is absent."))
            .RecordAsync(change with { OperationIndex = group._completed }, operationCancellationToken)
            : ValueTask.CompletedTask;
    }

    internal static void MarkChanged(
        MySqlGraphMutationScope scope
    )
    {
        var group = Find(scope.Binding)
            ?? throw new InvalidOperationException("A graph effect requires its actual mutation owner.");

        group._changed = true;
    }

    internal void AttachDirect(
        IMySqlGraphDirectEffects direct
    )
    {
        if (!CaptureDirect
            || _direct is not null
            || !ReferenceEquals(direct.Scope, Scope))
        {
            throw new InvalidOperationException("The requested native direct relation belongs to another scope.");
        }

        _direct = direct;
    }

    internal void BeginHanding()
    {
        ThrowIfFailed();
        Scope.Validate(CancellationToken.None);

        if (_busy || _handing)
        {
            throw new InvalidOperationException("Await the current operation before consuming correlated results.");
        }

        _handing = true;
    }

    internal async ValueTask EndHandingAsync()
    {
        _handing = false;

        if (_effectLifetime is { } lifetime)
        {
            try
            {
                await lifetime
                    .CloseAsync()
                    .ConfigureAwait(false);
            }
            finally
            {
                _effectLifetime = null;
            }
        }
    }

    internal void ValidateEffects(
        CancellationToken cancellationToken
    )
    {
        if (!_handing || _closed)
        {
            throw new ObjectDisposedException(
                "Graph mutation effects",
                "Borrowed effect sources expire when their consume callback ends.");
        }

        Scope.Validate(cancellationToken);
    }

    internal void ThrowIfFailed() => _failure?.Throw();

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

    private sealed class Composition<T> : IMySqlGraphMutationUnit<T>
    {
        private readonly IMySqlGraphMutationUnit<T> _root;
        private bool _disposed;

        private MySqlGraphMutationGroup? _group;

        public Composition(
            IMySqlGraphMutationUnit<T> root
        )
        {
            _root = root;
        }

        public GraphBinding Binding => _root.Binding;
        public GraphExecutionScope Execution => _root.Execution;

        public async ValueTask<T> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var executor = ((IInfrastructure<IServiceProvider>)Binding.Context)
                .Instance
                .GetServices<GraphMutationExecutor>()
                .OfType<MySqlGraphMutationExecutor>()
                .Single();

            if (executor.ActiveGroup is not null)
            {
                throw new InvalidOperationException("The scoped executor already owns an active mutation.");
            }

            var bindings = new List<GraphBinding> { Binding };

            // WHY: An explicit child Host save can also select feature-only definitions with
            // no version proof or adjacency. Admit that finite model footprint before effects,
            // rather than widening the closed envelope when the child save discovers it.
            var definitions = GraphModelMapping.GetHostSaveIndex(Binding.Context.Model)
                .Definitions;

            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
            {
                var definition = definitions[definitionIndex];

                if (!ReferenceEquals(definition, Binding.Descriptor))
                {
                    bindings.Add(GraphBinding.Create(Binding.Context, definition.AccessType));
                }
            }

            scope.BindHostDefinitions(bindings);
            _group = new MySqlGraphMutationGroup(executor, scope, _root is ICapture { CaptureDirect: true });
            executor.ActiveGroup = _group;
            var result = await _root
                .ExecuteAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            _group.ThrowIfFailed();

            return result;
        }

        public async ValueTask QuiesceAsync(
            Exception? primary
        )
        {
            if (_group is { } group)
            {
                for (var index = group._children.Count - 1; index >= 0; index--)
                {
                    try
                    {
                        await group
                            ._children[index]
                            .QuiesceAsync(primary)
                            .ConfigureAwait(false);
                    }
                    catch (Exception cleanup) when (primary is not null)
                    {
                        group.Scope.Boundary.RecordCleanup(cleanup);
                    }
                }
            }

            await _root
                .QuiesceAsync(primary)
                .ConfigureAwait(false);
        }

        public async ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cancellationToken
        )
        {
            var result = MySqlGraphMutationReconciliation.NoTouchedState;

            if (_group is { } group)
            {
                for (var index = group._children.Count - 1; index >= 0; index--)
                {
                    try
                    {
                        var child = await group
                            ._children[index]
                            .ReconcileAsync(scope, boundary, witness, cancellationToken)
                            .ConfigureAwait(false);

                        result = Combine(result, child);
                    }
                    catch (Exception cleanup)
                    {
                        boundary.RecordCleanup(cleanup);
                        result = MySqlGraphMutationReconciliation.Unverified;
                    }
                }
            }

            return Combine(
                result,
                await _root
                    .ReconcileRollbackAsync(scope, boundary, witness, cancellationToken)
                    .ConfigureAwait(false));
        }

        public void Complete(
            MySqlGraphMutationScope scope
        )
        {
            _root.Complete(scope);

            if (_group is { } group)
            {
                // WHY: Complete each captured child mutation before marking the enclosing mutation group complete.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < group._children.Count; index++)
                {
                    group
                        ._children[index]
                        .Complete(scope);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Exception? failure = null;

            if (_group is { } group)
            {
                group._closed = true;

                for (var index = group._children.Count - 1; index >= 0; index--)
                {
                    try
                    {
                        await group
                            ._children[index]
                            .DisposeAsync()
                            .ConfigureAwait(false);
                    }
                    catch (Exception cleanup)
                    {
                        failure = MySqlGraphMutationCleanup.Append(group.Scope.Boundary, failure, cleanup);
                    }
                }

                group.Execution.Release(
                    group._children.Count
                    + (group._consumedVersions?.Count ?? 0));

                group._consumedVersions?.Clear();
                group._children.Clear();
                group._direct = null;
                group._executor.ActiveGroup = null;
            }

            try
            {
                await _root
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                failure = _group is { } owner
                    ? MySqlGraphMutationCleanup.Append(owner.Scope.Boundary, failure, cleanup)
                    : cleanup;
            }

            GraphReadCleanup.Throw(failure);
        }

        private static MySqlGraphMutationReconciliation Combine(
            MySqlGraphMutationReconciliation first,
            MySqlGraphMutationReconciliation second
        ) => (first, second) switch
        {
            (MySqlGraphMutationReconciliation.Unverified, _) or (_, MySqlGraphMutationReconciliation.Unverified)
                => MySqlGraphMutationReconciliation.Unverified,
            (MySqlGraphMutationReconciliation.NativeHostAborted, _)
                or (_, MySqlGraphMutationReconciliation.NativeHostAborted)
                => MySqlGraphMutationReconciliation.NativeHostAborted,
            (MySqlGraphMutationReconciliation.ProtectedPrefixRestored, _)
                or (_, MySqlGraphMutationReconciliation.ProtectedPrefixRestored)
                => MySqlGraphMutationReconciliation.ProtectedPrefixRestored,
            _ => MySqlGraphMutationReconciliation.NoTouchedState,
        };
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
