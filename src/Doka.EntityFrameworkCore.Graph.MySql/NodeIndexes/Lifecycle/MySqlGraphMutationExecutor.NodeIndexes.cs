namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor : IGraphNodeIndexLifecycleExecutor
{
    /// <inheritdoc />
    public Task<TResult> RunNodeIndexAsync<TGraphKey, TResult>(
        GraphMutationBinding<TGraphKey> binding,
        GraphNodeIndexDescriptor index,
        Func<GraphRelationalReadSession, GraphRelationalMutationBoundary, CancellationToken, ValueTask<TResult>> action,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new NodeIndexUnit<TGraphKey, TResult>(binding, index, action, cancellationToken),
        cancellationToken);

    /// <summary>Uses the existing native unit to retain source and private index ranges through rollback.</summary>
    private sealed class NodeIndexUnit<TGraphKey, TResult> : MySqlGraphLifecycleUnit<TGraphKey, TResult>
        where TGraphKey : notnull
    {
        private readonly Func<GraphRelationalReadSession, GraphRelationalMutationBoundary, CancellationToken,
            ValueTask<TResult>> _action;

        private readonly GraphNodeIndexDescriptor _index;
        private readonly List<MySqlGraphPhysicalSource.Range> _ranges = [];

        internal NodeIndexUnit(
            GraphMutationBinding<TGraphKey> binding,
            GraphNodeIndexDescriptor index,
            Func<GraphRelationalReadSession, GraphRelationalMutationBoundary, CancellationToken,
                ValueTask<TResult>> action,
            CancellationToken cancellationToken
        ) : base(binding, cancellationToken)
        {
            _index = index;
            _action = action;
        }

        /// <inheritdoc />
        public override async ValueTask<TResult> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            using var preparation = scope.Lease.ObserveNodeIndexReads(scope.Execution);
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            OwnProtection(
                await MySqlGraphWriteProtection
                    .NodeIndexAsync(
                        scope,
                        Binding,
                        OperationBinding.GraphInstance,
                        _index,
                        SourceGuard,
                        cancellationToken)
                    .ConfigureAwait(false));

            // WHY: Inspection acquisition already verifies the current graph; this callback has no Host transition.
            await ProtectPrivateRowsAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            SealSourceBefore();
            var session = await MySqlGraphNodeIndexReadSession
                .BorrowAsync(
                    scope,
                    Binding,
                    cancellationToken)
                .ConfigureAwait(false);

            await using var sessionDisposal = session.ConfigureAwait(false);

            var result = await _action(session, scope.Boundary, cancellationToken)
                .ConfigureAwait(false);

            // WHY: A callback cannot publish on another native epoch or release its protection early.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _ranges.Count; index++)
            {
                _ranges[index]
                    .RequireCurrent(scope);
            }

            await VerifyFeatureProofsAsync(changed: false, cancellationToken)
                .ConfigureAwait(false);

            return result;
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private async ValueTask ProtectPrivateRowsAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var graphColumns = _index.Tables?.GraphColumns ?? _index.RevisionOwner?.GraphColumns;

            if (graphColumns is null)
            {
                return;
            }

            var graphKey = Binding
                .Descriptor
                .Sources
                .Select(source => source.GraphKey)
                .FirstOrDefault(key => key is not null);

            var graphParts = graphKey is null
                ? []
                : MySqlGraphProjection.Split(graphKey, OperationBinding.Graph.Key);

            foreach (var entity in _index.StorageEntities(Binding.Context.Model))
            {
                var prefix = new Dictionary<IProperty, object?>();

                if (entity.FindProperty("IndexSlot") is { } slot)
                {
                    prefix.Add(slot, 0);
                }

                // WHY: Match the already typed canonical graph components in their fixed storage order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var component = 0; component < graphColumns.Count; component++)
                {
                    prefix.Add(entity.FindProperty(graphColumns[component])!, graphParts[component]);
                }

                var range = await MySqlGraphPhysicalSource
                    .AcquireAsync(scope, entity, prefix, cancellationToken)
                    .ConfigureAwait(false);

                Own(range);
                _ranges.Add(range);
            }
        }
    }
}
