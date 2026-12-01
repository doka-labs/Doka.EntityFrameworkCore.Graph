namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
internal abstract partial class GraphRelationalMutationExecutor
{
    protected override Task<GraphChangeReceipt> ExecuteDataChangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphEdgeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Operation.Binding,
        async (store, callbackCancellationToken) =>
        {
            using var row = await GraphRelationalMutationRows
                    .FindAsync(
                        store,
                        request.Operation.Binding.GraphInstance,
                        GraphSourceKind.Edge,
                        request.Operation.KeyCarrier,
                        callbackCancellationToken)
                    .ConfigureAwait(false)
                ?? throw new GraphReferenceException(GraphReferenceRole.Edge, "The addressed edge is absent.");

            await store
                .RequireVersionsAsync(
                    request.Operation.Binding.VersionPreconditions,
                    GraphVersionRole.Edge,
                    request.Operation.KeyCarrier,
                    callbackCancellationToken)
                .ConfigureAwait(false);

            var input = new GraphMutationValues.Input<TData>(request.Mapping, request.Values);
            using var claims = request.Changes is { } changes
                ? GraphMutationValues.ReadChanges(
                    row.Source,
                    request.Mapping,
                    changes(new GraphDataChanges<TData>())
                    ?? throw new ArgumentException("The data change callback returned null."),
                    store.Execution)
                : input.Read(row.Source, store.Execution);

            return await AssignEdgeAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    store,
                    request.Operation.Binding,
                    row,
                    claims.Values,
                    request.Operation.Key,
                    GraphDirectEdgeChangeKind.DataChanged,
                    callbackCancellationToken)
                .ConfigureAwait(false);
        },
        cancellationToken);

    protected override GraphSupport QualifyCostChangeCore() => GraphSupport.Supported;

    protected override Task<GraphChangeReceipt> ExecuteCostChangeCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TCost>(
        GraphCostChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Operation.Binding,
        async (store, callbackCancellationToken) =>
        {
            using var row = await GraphRelationalMutationRows
                    .FindAsync(
                        store,
                        request.Operation.Binding.GraphInstance,
                        GraphSourceKind.Edge,
                        request.Operation.KeyCarrier,
                        callbackCancellationToken)
                    .ConfigureAwait(false)
                ?? throw new GraphReferenceException(GraphReferenceRole.Edge, "The addressed edge is absent.");

            await store
                .RequireVersionsAsync(
                    request.Operation.Binding.VersionPreconditions,
                    GraphVersionRole.Edge,
                    request.Operation.KeyCarrier,
                    callbackCancellationToken)
                .ConfigureAwait(false);

            if (GraphCostQualificationRules.Role(row.Source, request.Name, typeof(TCost), request.Signed) is null)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The actual original does not declare the selected cost type and sign contract.");
            }

            var roles = row
                .Source
                .Roles
                .Where(role => role.Kind is GraphRoleKind.CostWrite
                    && role.Name == request.Name
                    && role.ValueType == typeof(TCost))
                .ToArray();

            if (roles.Length != 1
                || roles[0].Properties.Count != 1)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The actual original requires one explicitly writable typed cost destination.");
            }

            return await AssignEdgeAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    store,
                    request.Operation.Binding,
                    row,
                    new Dictionary<IProperty, object?>
                    {
                        [roles[0]
                            .Properties[0].Metadata] = request.Value,
                    },
                    request.Operation.Key,
                    GraphDirectEdgeChangeKind.CostChanged,
                    callbackCancellationToken)
                .ConfigureAwait(false);
        },
        cancellationToken);

    private async ValueTask<GraphChangeReceipt> AssignEdgeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphMutationBinding<TGraphKey> binding,
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> values,
        TEdgeKey ownerKey,
        GraphDirectEdgeChangeKind kind,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        GraphValue<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> reference = default;

        if (_active?.Direct is not null)
        {
            reference = GraphValue.Specified(
                await GraphRelationalMutationRows
                    .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                        store,
                        binding,
                        row,
                        cancellationToken)
                    .ConfigureAwait(false));
        }

        var edgeKey = GraphSourceKey.Of(ownerKey);
        var receipt = await AssignAsync(store, row, values, edgeKey, cancellationToken)
            .ConfigureAwait(false);

        if (receipt.Outcome is GraphChangeOutcome.Changed
            && reference.IsSpecified)
        {
            using var after = await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    store.GraphKey,
                    GraphSourceKind.Edge,
                    edgeKey,
                    cancellationToken)
                .ConfigureAwait(false);

            await RecordDirectAsync(
                    after is null
                        ? GraphDirectEdgeChangeKind.Removed
                        : kind,
                    reference.Value,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        return receipt;
    }

    private async ValueTask<GraphChangeReceipt> AssignAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> values,
        GraphSourceKey ownerKey,
        CancellationToken cancellationToken
    )
    {
        var source = row.Source;
        var structural = (source.GraphKey?.Properties ?? [])
            .Concat(source.Key?.Properties ?? [])
            .Concat(source.SourceKey?.Properties ?? [])
            .Concat(source.TargetKey?.Properties ?? [])
            .Select(property => property.Metadata)
            .ToHashSet();

        // WHY: Reject the first protected or nonwritable destination before the mapped update runs.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var property in values.Keys)
        {
            if (property.IsPrimaryKey()
                || structural.Contains(property)
                || property.GetAfterSaveBehavior() is not PropertySaveBehavior.Save)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "A mapped update cannot replace structural identity or a nonwritable destination.");
            }
        }

        if (await store
            .MatchAsync(row, values, cancellationToken)
            .ConfigureAwait(false))
        {
            return new GraphChangeReceipt(GraphChangeOutcome.Unchanged);
        }

        await GraphRelationalMutationRows
            .CaptureKeysAsync(store, row, cancellationToken)
            .ConfigureAwait(false);

        if (await store
                .UpdateAsync(row, values, cancellationToken)
                .ConfigureAwait(false)
            != 1)
        {
            throw GraphRelationalMutationRows.Invariant("An update lost its exact protected physical owner.");
        }

        if (!await store
            .MatchAsync(row, values, cancellationToken)
            .ConfigureAwait(false))
        {
            throw GraphRelationalMutationRows.Invariant("The updated owner does not contain the requested values.");
        }

        using var after = await ReloadOptionalAsync(store, row, cancellationToken)
            .ConfigureAwait(false);

        await store
            .FinishDerivedStateAsync(row, after, cancellationToken)
            .ConfigureAwait(false);

        await store
            .RecordChangedAsync(source.Kind, ownerKey, cancellationToken)
            .ConfigureAwait(false);

        Changed();

        return new GraphChangeReceipt(GraphChangeOutcome.Changed);
    }

    private static async ValueTask<GraphRelationalMutationRow> ReloadAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow before,
        CancellationToken cancellationToken
    ) => await ReloadOptionalAsync(store, before, cancellationToken)
            .ConfigureAwait(false)
        ?? throw GraphRelationalMutationRows.Invariant("The updated owner left its graph source.");

    internal static async ValueTask<GraphRelationalMutationRow?> ReloadOptionalAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow before,
        CancellationToken cancellationToken
    )
    {
        var locator = before.Source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw GraphRelationalMutationRows.Invariant("An updated owner has no physical identity.");

        var predicates = locator.ToDictionary(property => property, before.Value);
        GraphRelationalMutationRow? result = null;

        try
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    before.Source,
                    null,
                    null,
                    predicates,
                    cancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (result is not null)
                {
                    row.Dispose();

                    throw GraphRelationalMutationRows.Invariant("An updated physical owner is no longer unique.");
                }

                result = row;
            }

            return result;
        }
        catch
        {
            result?.Dispose();

            throw;
        }
    }

    private static async Task DeleteOwnerFeaturesAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner,
        GraphSourceKey ownerKey,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Sources.Any(source => source.OwnerPath == owner.Source.Path))
        {
            await store
                .PrepareDatabaseBeforeImagesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Keep ordered index access to delete owned feature populations in their frozen source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < store.Binding.Descriptor.Sources.Count; index++)
        {
            var source = store.Binding.Descriptor.Sources[index];

            if (source.OwnerPath != owner.Source.Path)
            {
                continue;
            }

            var relation = source.Roles.SingleOrDefault(role => role.Kind is GraphRoleKind.WindowNodeOwner
                        or GraphRoleKind.WindowEdgeOwner
                        or GraphRoleKind.WindowRuleOwner
                        or GraphRoleKind.RecurrenceNodeOwner
                        or GraphRoleKind.RecurrenceEdgeOwner
                        or GraphRoleKind.DurationEdgeOwner)
                    ?.KeyBinding
                ?? throw GraphRelationalMutationRows.Invariant("A selected feature lost its complete owner binding.");

            var ownerAddress = await store
                .BindKeyAsync(source, relation, ownerKey, cancellationToken)
                .ConfigureAwait(false);

            if (ownerAddress is null)
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, ownerAddress, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    if (!source.GraphOwned)
                    {
                        throw new GraphMutationRejectedException(
                            GraphMutationRejectionReason.HostLifecycleRequired,
                            "Removing the owner requires explicit coordination of its Host-owned feature rows.");
                    }

                    if (source.Kind is GraphSourceKind.Recurrence)
                    {
                        var key = source.Roles.Single(role => role.Kind is GraphRoleKind.RecurrenceRuleKey)
                            .KeyBinding!;

                        var ruleKey = await store
                            .ReadKeyAsync(row, key, cancellationToken)
                            .ConfigureAwait(false);

                        await DeleteOwnerFeaturesAsync(store, row, ruleKey, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    if (await store
                            .DeleteAsync(row, cancellationToken)
                            .ConfigureAwait(false)
                        != 1)
                    {
                        throw GraphRelationalMutationRows.Invariant("A protected feature delete lost its exact owner.");
                    }
                }
            }
        }
    }
}
