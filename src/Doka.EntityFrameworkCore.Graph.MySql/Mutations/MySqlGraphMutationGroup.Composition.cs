namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationGroup
{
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

            List<GraphBinding> bindings = [Binding];

            // WHY: An explicit child Host save can also select feature-only definitions with
            // no version proof or adjacency. Admit that finite model footprint before effects,
            // rather than widening the closed envelope when the child save discovers it.
            var definitions = GraphModelMapping.GetHostSaveIndex(Binding.Context.Model)
                .Definitions;

            // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
            // are not arrays.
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
}
