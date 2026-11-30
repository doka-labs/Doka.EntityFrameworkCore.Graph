namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns actual node participation writes and explicit Host lifecycle callbacks.</summary>
internal static partial class MySqlGraphNodeWriter
{
    internal static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphNodeMutationOperation operation,
        string? dataName,
        Type? dataType
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var support = GraphQueryQualification.Combine(
            GraphMutationExecutor.InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                GraphEdgeMutationOperation.Ensure,
                null,
                null),
            MySqlGraphEdgeWriter.Inspect(
                binding,
                requireOriginalSource: false));

        if (dataName is not null
            && (operation is not GraphNodeMutationOperation.Ensure
                || binding.Descriptor.Sources.All(source => !(source.Kind is GraphSourceKind.Node
                        or GraphSourceKind.HostNode
                    && source.Roles.Any(role => role.Kind is GraphRoleKind.DataAssignment
                        && role.Name == dataName
                        && role.ValueType == dataType)))))
        {
            return GraphQueryQualification.Combine(
                support,
                new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MappedNodeDataRequired")]));
        }

        if (binding.Descriptor.Sources.All(source =>
            source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)))
        {
            return GraphQueryQualification.Combine(
                support,
                new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MappedNodePopulationRequired")]));
        }

        return support;
    }

    internal static Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphMutationValues.IInput? input,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        GraphQueryQualification.EnsureExecutable(
            Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                request.Binding,
                request.Operation,
                input?.Name,
                input?.DataType));

        return MySqlGraphMutationBoundaryRunner.RunAsync(
            new AddUnit<TGraphKey, TNodeKey, TEdgeKey>(
                request,
                input,
                cancellationToken),
            cancellationToken);
    }

    internal static Task<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> RemoveAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        GraphQueryQualification.EnsureExecutable(
            Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                request.Binding,
                request.Operation,
                null,
                null));

        return MySqlGraphMutationBoundaryRunner.RunAsync(
            new RemoveUnit<TGraphKey, TNodeKey, TEdgeKey>(
                request,
                cancellationToken),
            cancellationToken);
    }

    private sealed class AddUnit<TGraphKey, TNodeKey, TEdgeKey>
        : MySqlGraphLifecycleUnit<TGraphKey, GraphNodeAddReceipt<TGraphKey, TNodeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphMutationValues.IInput? _input;
        private readonly GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal AddUnit(
            GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphMutationValues.IInput? input,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
            _input = input;
        }

        public override async ValueTask<GraphNodeAddReceipt<TGraphKey, TNodeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ProtectAsync(scope, _request, cancellationToken)
                .ConfigureAwait(false);

            var protection = Protection!;
            var before = await protection
                .LifecycleNodeAsync(_request.KeyCarrier, true, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    protection,
                    OperationBinding,
                    GraphVersionRole.Node,
                    _request.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false);

            if (_request.HostChange is { } hostChange)
            {
                RequireAtomicEffects(scope);
                SealSourceBefore();
                await MySqlGraphHostSaveCoordinator
                    .ExecuteHostCallbackAsync(scope, hostChange, cancellationToken)
                    .ConfigureAwait(false);

                var current = await protection
                        .LifecycleNodeAsync(_request.KeyCarrier, false, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("The Host addition callback did not establish the addressed node.");

                await MySqlGraphAdjacencyStore
                    .PutLifecycleNodeAsync(
                        protection,
                        current,
                        cancellationToken,
                        inserted: before is null)
                    .ConfigureAwait(false);

                await MySqlGraphVersions
                    .RefreshPrivateAsync(
                        protection,
                        current,
                        before is null,
                        cancellationToken)
                    .ConfigureAwait(false);

                await VerifyLifecycleProofsAsync(false, cancellationToken)
                    .ConfigureAwait(false);

                if (before is null)
                {
                    MySqlGraphMutationGroup.MarkChanged(scope);
                }

                await PublishIndexesAsync(
                        scope,
                        Binding,
                        OperationBinding.GraphInstance,
                        current.Source,
                        null,
                        cancellationToken)
                    .ConfigureAwait(false);

                return Receipt(
                    current,
                    before is null
                        ? GraphAddOutcome.Added
                        : GraphAddOutcome.AlreadyPresent);
            }

            if (before is not null)
            {
                Claims = _input?.Read(before.Source, Execution);

                if (Claims is not null)
                {
                    await Claims
                        .RequireMatchAsync(protection, before, cancellationToken)
                        .ConfigureAwait(false);
                }

                SealSourceBefore();
                await VerifyLifecycleProofsAsync(false, cancellationToken)
                    .ConfigureAwait(false);

                return Receipt(before, GraphAddOutcome.AlreadyPresent);
            }

            GraphSourceDescriptor? selected = null;
            IReadOnlyDictionary<IProperty, object?>? address = null;

            // WHY: ExecuteAsync walks Binding.Descriptor.Sources in stored order, completing each native operation
            // before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Binding.Descriptor.Sources.Count; index++)
            {
                var source = Binding.Descriptor.Sources[index];

                if (source.Kind is not GraphSourceKind.Node
                    || (_input is not null && !_input.IsMapped(source)))
                {
                    continue;
                }

                var candidate = await protection
                    .LifecycleNodeValuesAsync(source, _request.KeyCarrier, cancellationToken)
                    .ConfigureAwait(false);

                if (candidate is null)
                {
                    continue;
                }

                if (selected is not null)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "More than one participation source owns this complete node creation.");
                }

                selected = source;
                address = candidate;
            }

            if (selected is null
                || address is null)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.HostLifecycleRequired,
                    "An absent Host population node requires an explicit Host lifecycle callback.");
            }

            Claims = _input?.Read(selected, Execution);
            var values = GraphMutationValues.CreationValues(selected, address, Claims?.Values);
            await AffectAsync(selected, values, cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            SealSourceBefore();
            var table = new MySqlGraphMutationTable(
                selected.Metadata,
                Binding.Context.GetService<ISqlGenerationHelper>());

            if (await table
                    .InsertAsync(protection, values, cancellationToken)
                    .ConfigureAwait(false)
                != 1)
            {
                throw Invalid("Node insertion did not produce exactly one authoritative participation row.");
            }

            var inserted = await protection
                    .LifecycleNodeAsync(_request.KeyCarrier, false, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("The inserted node did not enter its declared current participation.");

            if (Claims is not null)
            {
                await Claims
                    .RequireMatchAsync(protection, inserted, cancellationToken)
                    .ConfigureAwait(false);
            }

            await MySqlGraphVersions
                .RefreshPrivateAsync(protection, inserted, true, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphAdjacencyStore
                .PutLifecycleNodeAsync(
                    protection,
                    inserted,
                    cancellationToken,
                    inserted: true)
                .ConfigureAwait(false);

            await VerifyLifecycleProofsAsync(true, cancellationToken)
                .ConfigureAwait(false);

            await PublishIndexesAsync(
                    scope,
                    Binding,
                    OperationBinding.GraphInstance,
                    inserted.Source,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphMutationGroup.MarkChanged(scope);

            return Receipt(inserted, GraphAddOutcome.Added);
        }

        private GraphNodeAddReceipt<TGraphKey, TNodeKey> Receipt(
            MySqlGraphWriteProtection.ProtectedRow row,
            GraphAddOutcome outcome
        )
        {
            var key = row.Source.Key ?? throw Invalid("An actual node has no canonical identity.");
            var canonical = MySqlGraphProjection.Compose<TNodeKey>(key, row.Root.Components(key, row.Values));

            return new GraphNodeAddReceipt<TGraphKey, TNodeKey>(
                outcome,
                new NodeReference<TGraphKey, TNodeKey>(OperationBinding.Graph, canonical));
        }
    }

    private sealed class RemoveUnit<TGraphKey, TNodeKey, TEdgeKey>
        : MySqlGraphLifecycleUnit<TGraphKey, GraphNodeRemoveReceipt<TGraphKey, TNodeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal RemoveUnit(
            GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
        }

        public override async ValueTask<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ProtectAsync(scope, _request, cancellationToken)
                .ConfigureAwait(false);

            var protection = Protection!;
            var node = await protection
                .LifecycleNodeAsync(_request.KeyCarrier, true, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    protection,
                    OperationBinding,
                    GraphVersionRole.Node,
                    _request.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false);

            if (node is null)
            {
                SealSourceBefore();

                if (_request.HostChange is { } absentChange)
                {
                    RequireAtomicEffects(scope);
                    await MySqlGraphHostSaveCoordinator
                        .ExecuteHostCallbackAsync(
                            scope,
                            absentChange,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (await protection
                        .LifecycleNodeAsync(_request.KeyCarrier, false, cancellationToken)
                        .ConfigureAwait(false) is not null)
                    {
                        throw Invalid("The Host removal callback left the addressed node participating.");
                    }
                }

                await VerifyLifecycleProofsAsync(false, cancellationToken)
                    .ConfigureAwait(false);

                return Receipt(GraphRemoveOutcome.AlreadyAbsent);
            }

            if (_request.HostChange is null
                && node.Source.Kind is GraphSourceKind.HostNode)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.HostLifecycleRequired,
                    "Host population removal requires the supplied Host lifecycle callback.");
            }

            var originals = await protection
                .LifecycleIncidentAsync(node, cancellationToken)
                .ConfigureAwait(false);

            var detach = _request.Operation is GraphNodeMutationOperation.Detach
                or GraphNodeMutationOperation.DetachUsingHost;

            if (!detach
                && originals.Count != 0)
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.NodeHasEdges,
                    "Restrict removal requires the node to have no participating incident original.");
            }

            await AffectAsync(node, cancellationToken)
                .ConfigureAwait(false);

            // WHY: ExecuteAsync walks originals in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                await AffectAsync(originals[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            var retiring = new List<MySqlGraphWriteProtection.ProtectedRow>(originals.Count + 1) { node };
            retiring.AddRange(originals);
            await PrepareLifecycleRetirementsAsync(retiring, cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            SealSourceBefore();

            // WHY: ExecuteAsync walks originals in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                await DeleteOriginalAsync<TNodeKey, TEdgeKey>(originals[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            await MySqlGraphAdjacencyStore
                .RemoveLifecycleNodeAsync(protection, node, cancellationToken)
                .ConfigureAwait(false);

            if (_request.HostChange is { } hostChange)
            {
                await MySqlGraphVersions
                    .RetirePrivateAsync(protection, node, cancellationToken)
                    .ConfigureAwait(false);

                await MySqlGraphHostSaveCoordinator
                    .ExecuteHostCallbackAsync(scope, hostChange, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await DeleteAsync(node, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (await protection
                    .LifecycleNodeAsync(_request.KeyCarrier, false, cancellationToken)
                    .ConfigureAwait(false)
                is not null)
            {
                throw Invalid("The node still participates after its actual lifecycle removal.");
            }

            await VerifyLifecycleProofsAsync(true, cancellationToken)
                .ConfigureAwait(false);

            await PublishIndexesAsync(
                    scope,
                    Binding,
                    OperationBinding.GraphInstance,
                    node.Source,
                    null,
                    cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphMutationGroup.MarkChanged(scope);

            return Receipt(GraphRemoveOutcome.Removed);
        }

        private GraphNodeRemoveReceipt<TGraphKey, TNodeKey> Receipt(
            GraphRemoveOutcome outcome
        ) => new(outcome, new NodeReference<TGraphKey, TNodeKey>(OperationBinding.Graph, _request.Key));
    }
}
