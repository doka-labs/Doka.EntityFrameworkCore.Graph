namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphEdgeWriter
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    private sealed class AddUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphMutationValues.IInput? _input;
        private readonly GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal AddUnit(
            GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphMutationValues.IInput? input,
            CancellationToken cancellationToken
        )
            : base(request.Binding, cancellationToken)
        {
            _request = request;
            _input = input;
        }

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        public override async ValueTask<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            Protection = SourceGuard is { } guard
                ? await MySqlGraphWriteProtection
                    .LocalAsync(scope, _request, guard, cancellationToken, OwnProtection)
                    .ConfigureAwait(false)
                : await MySqlGraphWriteProtection
                    .LocalAsync(scope, _request, cancellationToken, OwnProtection)
                    .ConfigureAwait(false);

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    Protection,
                    OperationBinding,
                    GraphVersionRole.Edge,
                    _request.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false);

            var kind = OperationBinding.ResolveKind(_request.Structure);
            var original = Protection.Originals.Count == 0
                ? null
                : Protection.Originals[0];

            await Protection
                .RequireClaimedStructureAsync(original, kind, cancellationToken)
                .ConfigureAwait(false);

            if (original is not null)
            {
                Claims = _input?.Read(original.Source, Execution);

                if (Claims is not null)
                {
                    await Claims
                        .RequireMatchAsync(Protection, original, cancellationToken)
                        .ConfigureAwait(false);
                }

                var existingReceipt = await ReceiptAsync(
                        Protection,
                        original,
                        GraphAddOutcome.AlreadyPresent,
                        cancellationToken)
                    .ConfigureAwait(false);

                SealSourceBefore();
                await VerifyProofsAsync(null, cancellationToken)
                    .ConfigureAwait(false);

                return existingReceipt;
            }

            GraphSourceDescriptor? selected = null;
            MySqlGraphWriteProtection.CreationAddress? creation = null;

            // WHY: ExecuteAsync walks Binding.Descriptor.Sources in stored order, completing each native operation
            // before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Binding.Descriptor.Sources.Count; index++)
            {
                var source = Binding.Descriptor.Sources[index];

                if (source.Kind is not GraphSourceKind.Edge
                    || (_input is not null && !_input.IsMapped(source)))
                {
                    continue;
                }

                var candidate = await Protection
                    .BindOriginalCreationValuesAsync(source, kind, cancellationToken)
                    .ConfigureAwait(false);

                if (candidate is null)
                {
                    continue;
                }

                if (selected is not null)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "More than one mapped source owns this complete original-edge creation.");
                }

                selected = source;
                creation = candidate;
            }

            if (selected is null
                || creation is null)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "No mapped original source can represent this complete creation request.");
            }

            Claims = _input?.Read(selected, Execution);
            var values = GraphMutationValues.CreationValues(selected, creation.Values, Claims?.Values);
            var affectedProofs = await RequireAffectedAsync(
                    selected,
                    values,
                    static (input, property) =>
                        input.TryGetValue(property, out var value)
                            ? value
                            : throw UnprotectedDomain(),
                    cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            SealSourceBefore();
            var table = new MySqlGraphMutationTable(
                selected.Metadata,
                Binding.Context.GetService<ISqlGenerationHelper>());

            var affected = await table
                .InsertAsync(Protection, values, cancellationToken)
                .ConfigureAwait(false);

            if (affected != 1)
            {
                throw Invalid("Original insertion did not produce exactly one authoritative row.");
            }

            original = await Protection
                .ReadInsertedOriginalAsync(selected, creation, cancellationToken)
                .ConfigureAwait(false);

            if (Claims is not null)
            {
                await Claims
                    .RequireMatchAsync(Protection, original, cancellationToken)
                    .ConfigureAwait(false);
            }

            await MySqlGraphVersions
                .RefreshPrivateAsync(Protection, original, inserted: true, cancellationToken)
                .ConfigureAwait(false);

            if (Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .PutOriginalAsync(
                        Protection,
                        original.Source,
                        original.Root,
                        original.Values,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var receipt = await ReceiptAsync(Protection, original, GraphAddOutcome.Added, cancellationToken)
                .ConfigureAwait(false);

            await VerifyProofsAsync(affectedProofs, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphMutationGroup
                .Record(
                    scope,
                    new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                        0,
                        GraphDirectEdgeChangeKind.Added,
                        receipt.Edge),
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return receipt;
        }

        private async ValueTask<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> ReceiptAsync(
            MySqlGraphWriteProtection protection,
            MySqlGraphWriteProtection.ProtectedRow original,
            GraphAddOutcome outcome,
            CancellationToken cancellationToken
        )
        {
            var endpoints = await protection
                .ReadOriginalEndpointsAsync(
                    original.Source,
                    original.Root,
                    original.Values,
                    cancellationToken)
                .ConfigureAwait(false);

            GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>? receipt = null;
            Exception? failure = null;

            try
            {
                var from = Canonical<TNodeKey>(endpoints.From);
                var to = Canonical<TNodeKey>(endpoints.To);
                var key = Binding.Descriptor.IsMultigraph
                    ? Canonical<TEdgeKey>(original)
                    : GraphRelationalSimpleEdgeIdentity<TNodeKey, TEdgeKey>.Constructor(from, to, endpoints.Kind);

                receipt = new GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                    outcome,
                    new EdgeReference<TGraphKey, TNodeKey, TEdgeKey>(
                        OperationBinding.Graph,
                        key,
                        from,
                        to,
                        endpoints.Kind));
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = endpoints.Release(failure);
            GraphReadCleanup.Throw(failure);

            return receipt ?? throw Invalid("The actual inserted edge produced no canonical receipt.");
        }
    }
}
