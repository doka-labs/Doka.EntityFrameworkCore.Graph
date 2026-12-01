namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNodeWriter
{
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

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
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
}
