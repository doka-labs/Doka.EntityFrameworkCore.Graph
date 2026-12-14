namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class GraphRelationalMutationExecutor
{
    private async ValueTask<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> EnsureAsync<TGraphKey, TNodeKey,
        TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphMutationValues.IInput? input,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var binding = request.Binding;
        var kind = binding.ResolveKind(request.Structure);
        using var from = await RequiredNodeAsync(store, binding.GraphInstance, request.SourceCarrier, cancellationToken)
            .ConfigureAwait(false);

        using var to = await RequiredNodeAsync(store, binding.GraphInstance, request.TargetCarrier, cancellationToken)
            .ConfigureAwait(false);

        var first = await store
            .ReadKeyAsync(from, from.Source.Key!, cancellationToken)
            .ConfigureAwait(false);

        var second = await store
            .ReadKeyAsync(to, to.Source.Key!, cancellationToken)
            .ConfigureAwait(false);

        var self = await GraphRelationalMutationRows
            .KeyMatchesAsync(store, to, to.Source.Key!, first, cancellationToken)
            .ConfigureAwait(false);

        binding.Descriptor.Rules.ValidateEdge(kind, self);
        await store
            .RequireVersionsAsync(
                binding.VersionPreconditions,
                GraphVersionRole.Edge,
                request.KeyCarrier,
                cancellationToken)
            .ConfigureAwait(false);

        using var original = await GraphRelationalMutationRows
            .FindAsync(store, binding.GraphInstance, GraphSourceKind.Edge, request.KeyCarrier, cancellationToken)
            .ConfigureAwait(false);

        if (original is not null)
        {
            await RequireStructureAsync(store, original, first, second, kind, cancellationToken)
                .ConfigureAwait(false);

            using var claims = input?.Read(original.Source, store.Execution);

            if (claims is not null
                && !await store
                    .MatchAsync(original, claims.Values, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.DataConflict,
                    "The existing edge does not satisfy its explicitly supplied data claim.");
            }

            return new GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                GraphAddOutcome.AlreadyPresent,
                await GraphRelationalMutationRows
                    .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(store, binding, original, cancellationToken)
                    .ConfigureAwait(false));
        }

        using var inserted = await InsertEdgeAsync(
                store,
                binding.GraphInstance,
                binding.Descriptor.IsMultigraph
                    ? request.KeyCarrier
                    : null,
                first,
                second,
                kind,
                input,
                cancellationToken)
            .ConfigureAwait(false);

        var reference = await GraphRelationalMutationRows
            .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(store, binding, inserted, cancellationToken)
            .ConfigureAwait(false);

        await store
            .FinishDerivedStateAsync(null, inserted, cancellationToken)
            .ConfigureAwait(false);

        await store
            .RecordChangedAsync<TEdgeKey>(GraphSourceKind.Edge, cancellationToken)
            .ConfigureAwait(false);

        Changed();
        await RecordDirectAsync(GraphDirectEdgeChangeKind.Added, reference, cancellationToken)
            .ConfigureAwait(false);

        return new GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>(GraphAddOutcome.Added, reference);
    }

    private async ValueTask<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> CreateAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphMutationValues.IInput? input,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var kind = request.Binding.ResolveKind(request.Structure);
        using var from = await RequiredNodeAsync(
                store,
                request.Binding.GraphInstance,
                request.SourceCarrier,
                cancellationToken)
            .ConfigureAwait(false);

        using var to = await RequiredNodeAsync(
                store,
                request.Binding.GraphInstance,
                request.TargetCarrier,
                cancellationToken)
            .ConfigureAwait(false);

        var first = await store
            .ReadKeyAsync(from, from.Source.Key!, cancellationToken)
            .ConfigureAwait(false);

        var second = await store
            .ReadKeyAsync(to, to.Source.Key!, cancellationToken)
            .ConfigureAwait(false);

        var self = await GraphRelationalMutationRows
            .KeyMatchesAsync(store, to, to.Source.Key!, first, cancellationToken)
            .ConfigureAwait(false);

        request.Binding.Descriptor.Rules.ValidateEdge(kind, self);
        await store
            .RequireVersionsAsync(
                request.Binding.VersionPreconditions,
                GraphVersionRole.Instance,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        using var inserted = await InsertEdgeAsync(
                store,
                request.Binding.GraphInstance,
                null,
                first,
                second,
                kind,
                input,
                cancellationToken)
            .ConfigureAwait(false);

        var reference = await GraphRelationalMutationRows
            .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(store, request.Binding, inserted, cancellationToken)
            .ConfigureAwait(false);

        await store
            .FinishDerivedStateAsync(null, inserted, cancellationToken)
            .ConfigureAwait(false);

        await store
            .RecordChangedAsync<TEdgeKey>(GraphSourceKind.Edge, cancellationToken)
            .ConfigureAwait(false);

        Changed();
        await RecordDirectAsync(GraphDirectEdgeChangeKind.Added, reference, cancellationToken)
            .ConfigureAwait(false);

        return reference;
    }

    private async ValueTask<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>> RemoveAsync<TGraphKey, TNodeKey,
        TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        await store
            .RequireVersionsAsync(
                request.Binding.VersionPreconditions,
                GraphVersionRole.Edge,
                request.KeyCarrier,
                cancellationToken)
            .ConfigureAwait(false);

        using var row = await GraphRelationalMutationRows
            .FindAsync(
                store,
                request.Binding.GraphInstance,
                GraphSourceKind.Edge,
                request.KeyCarrier,
                cancellationToken)
            .ConfigureAwait(false);

        if (row is null)
        {
            return new GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                GraphRemoveOutcome.AlreadyAbsent,
                request.Key);
        }

        var reference = await GraphRelationalMutationRows
            .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(store, request.Binding, row, cancellationToken)
            .ConfigureAwait(false);

        if (request.HostChange is { } hostChange)
        {
            await WithdrawHostFeaturesAsync(store, request, row, hostChange, cancellationToken)
                .ConfigureAwait(false);
        }

        await DeleteOwnerFeaturesAsync(store, row, GraphSourceKey.Of(reference.Key), cancellationToken)
            .ConfigureAwait(false);

        await GraphRelationalMutationRows
            .CaptureKeysAsync(store, row, cancellationToken)
            .ConfigureAwait(false);

        if (await store
                .DeleteAsync(row, cancellationToken)
                .ConfigureAwait(false)
            != 1)
        {
            throw GraphRelationalMutationRows.Invariant("A protected edge delete lost its exact physical owner.");
        }

        await store
            .FinishDerivedStateAsync(row, null, cancellationToken)
            .ConfigureAwait(false);

        await store
            .RecordChangedAsync<TEdgeKey>(GraphSourceKind.Edge, cancellationToken)
            .ConfigureAwait(false);

        Changed();
        await RecordDirectAsync(GraphDirectEdgeChangeKind.Removed, reference, cancellationToken)
            .ConfigureAwait(false);

        return new GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>(GraphRemoveOutcome.Removed, reference.Key);
    }

    // WHY: Keep Host-only rollback and readback state out of the ordinary edge removal state machine.
    private static async Task WithdrawHostFeaturesAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphRelationalMutationStore store,
        GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphRelationalMutationRow row,
        Func<CancellationToken, Task> hostChange,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        // WHY: The callback can dispatch before Graph deletes its first row. The original feature
        // population must already be restorable, even if the callback throws or cancels.
        await store
            .PrepareDatabaseBeforeImagesAsync(cancellationToken)
            .ConfigureAwait(false);

        await store
            .PreparePrivateEffectsAsync(cancellationToken)
            .ConfigureAwait(false);

        using var lifecycle = GraphRelationalMutationState.BeginHostLifecycle(store);
        store.Boundary.BeforePrivateEffect();
        await hostChange(cancellationToken)
            .ConfigureAwait(false);

        lifecycle.Complete();
        cancellationToken.ThrowIfCancellationRequested();
        using var current = await GraphRelationalMutationRows
            .FindAsync(
                store,
                request.Binding.GraphInstance,
                GraphSourceKind.Edge,
                request.KeyCarrier,
                cancellationToken)
            .ConfigureAwait(false);

        if (current is null
            || !ReferenceEquals(current.Source, row.Source))
        {
            throw GraphRelationalMutationRows.Invariant("The Host callback withdrew the protected edge.");
        }

        foreach (var (property, value) in row.Values)
        {
            if (!GraphRelationalMutationState.HostLifecycle.SameStoredValue(
                property,
                value,
                current.Value(property)))
            {
                throw GraphRelationalMutationRows.Invariant("The Host callback changed the protected edge.");
            }
        }
    }
}
