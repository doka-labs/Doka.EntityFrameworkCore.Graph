namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphEdgeWriter
{
    internal static Task<GraphChangeReceipt> ChangeDataAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new DataUnit<TGraphKey, TNodeKey, TEdgeKey, TData>(
            request,
            cancellationToken),
        cancellationToken);

    private sealed partial class DataUnit<TGraphKey, TNodeKey, TEdgeKey, TData> : Unit<TGraphKey, GraphChangeReceipt>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> _operation;
        private readonly Func<GraphSourceDescriptor, GraphExecutionScope, GraphMutationValues.Claims> _readClaims;

        internal DataUnit(
            GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        ) : base(request.Operation.Binding, cancellationToken)
        {
            _operation = request.Operation;
            _readClaims = (source, execution) =>
            {
                var input = new GraphMutationValues.Input<TData>(request.Mapping, request.Values);

                if (!input.IsMapped(source))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "The actual original source does not declare this typed edge-data role.");
                }

                return request.Changes is { } change
                    ? GraphMutationValues.ReadChanges(
                        source,
                        request.Mapping,
                        change(new GraphDataChanges<TData>())
                        ?? throw new ArgumentException("The data change callback returned null."),
                        execution)
                    : input.Read(source, execution);
            };
        }

        private static void RequireWritableClaims(
            GraphSourceDescriptor source,
            GraphMutationValues.Claims claims
        )
        {
            var structural = (source.Key?.Properties ?? [])
                .Concat(source.SourceKey!.Properties)
                .Concat(source.TargetKey!.Properties)
                .Concat(source.GraphKey?.Properties ?? [])
                .Select(property => property.Metadata);

            if (claims.Values.Keys.Any(property => property.IsPrimaryKey()
                || structural.Contains(property)
                || property.GetAfterSaveBehavior() is not PropertySaveBehavior.Save))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "Data updates cannot change structural identity or a nonwritable stored destination.");
            }
        }

        // WHY: Locator values carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as
        // object.
        private (MySqlGraphMutationTable Table, Dictionary<IProperty, object?> Address) UpdateTarget(
            MySqlGraphWriteProtection.ProtectedRow original
        )
        {
            var table = new MySqlGraphMutationTable(
                original.Source.Metadata,
                Binding.Context.GetService<ISqlGenerationHelper>());

            var address = MySqlGraphSourceQuery
                .Locator(original.Source)
                .ToDictionary(property => property, original.Value);

            return (table, address);
        }

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        public override async ValueTask<GraphChangeReceipt> ExecuteAsync(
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
                    .LocalAsync(
                        scope,
                        _operation,
                        guard,
                        cancellationToken,
                        OwnProtection)
                    .ConfigureAwait(false)
                : await MySqlGraphWriteProtection
                    .LocalAsync(
                        scope,
                        _operation,
                        cancellationToken,
                        OwnProtection)
                    .ConfigureAwait(false);

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    Protection,
                    OperationBinding,
                    GraphVersionRole.Edge,
                    _operation.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false);

            if (Protection.Originals.Count != 1)
            {
                throw new GraphReferenceException(GraphReferenceRole.Edge, "The addressed edge is absent.");
            }

            var original = Protection.Originals[0];

            Claims = _readClaims(original.Source, Execution);

            RequireWritableClaims(original.Source, Claims);

            if (await Claims
                .MatchesAsync(Protection, original, cancellationToken)
                .ConfigureAwait(false))
            {
                SealSourceBefore();
                await VerifyProofsAsync(null, cancellationToken)
                    .ConfigureAwait(false);

                return new GraphChangeReceipt(GraphChangeOutcome.Unchanged);
            }

            var affectedProofs = await RequireAffectedAsync(
                    original.Source,
                    original,
                    static (row, property) => row.Value(property),
                    cancellationToken)
                .ConfigureAwait(false);

            _ = await RequireAffectedAsync(
                    original.Source,
                    (Row: original, Claims.Values),
                    static (input, property) => input.Values.TryGetValue(property, out var value)
                        ? value
                        : input.Row.Value(property),
                    cancellationToken)
                .ConfigureAwait(false);

            var reference = await ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    OperationBinding,
                    Protection,
                    original,
                    cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            await Protection
                .PrepareOwnerFeaturesAsync(original, cancellationToken)
                .ConfigureAwait(false);

            SealSourceBefore();

            if (Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .RemoveOriginalAsync(
                        Protection,
                        original.Source,
                        original.Root,
                        original.Values,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var current = await MySqlGraphVersions
                .WithPrivateChangeAsync(
                    Protection,
                    original,
                    async operationCancellationToken =>
                    {
                        var (table, address) = UpdateTarget(original);

                        var affected = await table
                            .UpdateAsync(Protection, address, Claims.Values, operationCancellationToken)
                            .ConfigureAwait(false);

                        if (affected != 1)
                        {
                            throw Invalid("The data update did not affect exactly its protected original.");
                        }

                        if (!await Claims
                            .MatchesAsync(Protection, original, operationCancellationToken)
                            .ConfigureAwait(false))
                        {
                            throw Invalid("The authoritative original does not contain the requested updated data.");
                        }

                        return await Protection
                            .ReloadOriginalAsync(original, operationCancellationToken)
                            .ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphConfiguredValueValidation
                .ValidateOriginalAsync(
                    Protection,
                    current ?? original,
                    cancellationToken)
                .ConfigureAwait(false);

            if (current is not null
                && Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .PutOriginalAsync(
                        Protection,
                        current.Source,
                        current.Root,
                        current.Values,
                        cancellationToken,
                        republish: true)
                    .ConfigureAwait(false);
            }

            await VerifyProofsAsync(affectedProofs, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphMutationGroup
                .Record(
                    scope,
                    new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                        0,
                        current is null
                            ? GraphDirectEdgeChangeKind.Removed
                            : GraphDirectEdgeChangeKind.DataChanged,
                        reference),
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            return new GraphChangeReceipt(GraphChangeOutcome.Changed);
        }
    }
}
