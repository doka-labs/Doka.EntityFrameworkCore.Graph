namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor
{
    protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAddCoreAsync<TGraphKey, TNodeKey,
        TEdgeKey>(
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) => EnsureAsync(store, request, null, callbackCancellationToken),
        cancellationToken);

    protected override Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAddCoreAsync<TGraphKey, TNodeKey,
        TEdgeKey, TData>(
        GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Operation.Binding,
        (store, callbackCancellationToken) => EnsureAsync(
            store,
            request.Operation,
            new GraphMutationValues.Input<TData>(request.Mapping, request.Values),
            callbackCancellationToken),
        cancellationToken);

    protected override Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteRemoveCoreAsync<TGraphKey,
        TNodeKey, TEdgeKey>(
        GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) => RemoveAsync(store, request, callbackCancellationToken),
        cancellationToken);

    protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ExecuteCreateCoreAsync<TGraphKey, TNodeKey,
        TEdgeKey>(
        GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) => CreateAsync(store, request, null, callbackCancellationToken),
        cancellationToken);

    protected override Task<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> ExecuteCreateCoreAsync<TGraphKey, TNodeKey,
        TEdgeKey, TData>(
        GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphData<TData> mapping,
        TData values,
        CancellationToken cancellationToken
    ) => RunAsync(
        request.Binding,
        (store, callbackCancellationToken) => CreateAsync(
            store,
            request,
            new GraphMutationValues.Input<TData>(mapping, values),
            callbackCancellationToken),
        cancellationToken);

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

    internal static async ValueTask<GraphRelationalMutationRow> RequiredNodeAsync(
        GraphRelationalMutationStore store,
        GraphInstanceKey graphKey,
        GraphSourceKey key,
        CancellationToken cancellationToken
    ) => await GraphRelationalMutationRows
            .FindNodeAsync(store, graphKey, key, cancellationToken)
            .ConfigureAwait(false)
        ?? throw new GraphReferenceException(GraphReferenceRole.Node, "A required endpoint node is absent.");

    private static async ValueTask RequireStructureAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow original,
        GraphSourceKey first,
        GraphSourceKey second,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        if (await GraphRelationalMutationRows
                .KindAsync(store, original, cancellationToken)
                .ConfigureAwait(false)
            != kind)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.IdentityConflict,
                "The named edge already has another structural direction.");
        }

        var forward = await Match(first, second, cancellationToken)
            .ConfigureAwait(false);

        var reverse = !forward
            && kind is EdgeKind.Undirected
            && await Match(second, first, cancellationToken)
                .ConfigureAwait(false);

        if (!forward
            && !reverse)
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.IdentityConflict,
                "The named edge already has different endpoints.");
        }

        return;

        async ValueTask<bool> Match(
            GraphSourceKey from,
            GraphSourceKey to,
            CancellationToken operationCancellationToken
        ) => await GraphRelationalMutationRows
                .KeyMatchesAsync(store, original, original.Source.SourceKey!, from, operationCancellationToken)
                .ConfigureAwait(false)
            && await GraphRelationalMutationRows
                .KeyMatchesAsync(store, original, original.Source.TargetKey!, to, operationCancellationToken)
                .ConfigureAwait(false);
    }

    private static async ValueTask<GraphRelationalMutationRow> InsertEdgeAsync(
        GraphRelationalMutationStore store,
        GraphInstanceKey graphKey,
        GraphSourceKey? key,
        GraphSourceKey first,
        GraphSourceKey second,
        EdgeKind kind,
        GraphMutationValues.IInput? input,
        CancellationToken cancellationToken
    )
    {
        var prepared = await PrepareEdgeValuesAsync(
                store,
                graphKey,
                key,
                first,
                second,
                kind,
                input,
                cancellationToken)
            .ConfigureAwait(false);

        using var claims = prepared.Claims;
        var selected = prepared.Source;
        var locator = selected.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw GraphRelationalMutationRows.Invariant("An original edge has no complete physical locator.");

        var output = await store
            .InsertAsync(selected, prepared.Values, locator, cancellationToken)
            .ConfigureAwait(false);

        return await ReadInsertedEdgeAsync(store, selected, claims, output, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Closes one common creation plan before either rowwise or bundled generated readback.</summary>
    private static async ValueTask<PreparedEdge> PrepareEdgeAsync(
        GraphRelationalMutationStore store,
        GraphInstanceKey graphKey,
        GraphSourceKey? key,
        GraphSourceKey first,
        GraphSourceKey second,
        EdgeKind kind,
        GraphMutationValues.IInput? input,
        CancellationToken cancellationToken
    )
    {
        var prepared = await PrepareEdgeValuesAsync(
                store,
                graphKey,
                key,
                first,
                second,
                kind,
                input,
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            return new PreparedEdge(prepared.Source, prepared.Values, prepared.Claims, store.Execution);
        }
        catch
        {
            prepared.Claims?.Dispose();

            throw;
        }
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    private static async ValueTask<(GraphSourceDescriptor Source, IReadOnlyDictionary<IProperty, object?> Values,
        GraphMutationValues.Claims? Claims)> PrepareEdgeValuesAsync(
        GraphRelationalMutationStore store,
        GraphInstanceKey graphKey,
        GraphSourceKey? key,
        GraphSourceKey first,
        GraphSourceKey second,
        EdgeKind kind,
        GraphMutationValues.IInput? input,
        CancellationToken cancellationToken
    )
    {
        GraphSourceDescriptor? selected = null;
        Dictionary<IProperty, object?>? structure = null;

        // WHY: Keep ordered index access to prepare mapped edge claims in their frozen source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < store.Binding.Descriptor.Sources.Count; index++)
        {
            var source = store.Binding.Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Edge
                || (input is not null && !input.IsMapped(source)))
            {
                continue;
            }

            var candidate = await GraphRelationalMutationRows
                .StructureAsync(
                    store,
                    source,
                    graphKey,
                    key,
                    first,
                    second,
                    kind,
                    cancellationToken)
                .ConfigureAwait(false);

            if (candidate is null)
            {
                continue;
            }

            if (selected is not null)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "More than one mapped original source owns this complete edge creation.");
            }

            selected = source;
            structure = candidate;
        }

        if (selected is null
            || structure is null)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "No mapped original source can represent the complete edge creation.");
        }

        var claims = input?.Read(selected, store.Execution);

        try
        {
            return (selected, GraphMutationValues.CreationValues(selected, structure, claims?.Values), claims);
        }
        catch
        {
            claims?.Dispose();

            throw;
        }
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    private static async ValueTask<GraphRelationalMutationRow> ReadInsertedEdgeAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor selected,
        GraphMutationValues.Claims? claims,
        IReadOnlyDictionary<IProperty, object?> output,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? inserted = null;

        try
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    selected,
                    null,
                    null,
                    output,
                    cancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (inserted is not null)
                {
                    row.Dispose();

                    throw GraphRelationalMutationRows.Invariant("Native generated output is not an exact owner.");
                }

                inserted = row;
            }

            if (inserted is null
                || (claims is not null
                    && !await store
                        .MatchAsync(inserted, claims.Values, cancellationToken)
                        .ConfigureAwait(false)))
            {
                throw GraphRelationalMutationRows.Invariant("The inserted edge does not satisfy its mapped claims.");
            }

            return inserted;
        }
        catch
        {
            inserted?.Dispose();

            throw;
        }
    }

    /// <summary>Owns stable creation scalars and their claims until complete generated output is verified.</summary>
    private sealed class PreparedEdge : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly long _reserved;
        private bool _disposed;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal PreparedEdge(
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, object?> values,
            GraphMutationValues.Claims? claims,
            GraphExecutionScope execution
        )
        {
            Source = source;
            Claims = claims;
            _execution = execution;

            // WHY: CreationValues already owns its scalar dictionary; endpoint and input values
            // are detached snapshots. Retaining a bounded batch needs accounting, not a second copy.
            Values = values;
            _reserved = values.Count + 1L;
            execution.Retain(_reserved);
        }

        internal GraphSourceDescriptor Source { get; }

        internal GraphMutationValues.Claims? Claims { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal IReadOnlyDictionary<IProperty, object?> Values { get; }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Claims?.Dispose();
            _execution.Release(_reserved);
        }
    }
}
