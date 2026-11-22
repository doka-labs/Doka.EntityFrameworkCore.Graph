namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Bridges frozen Host edge witnesses to the group's existing typed direct-effect relation.</summary>
internal abstract class GraphRelationalHostEdgeEffects
{
    private static readonly ConditionalWeakTable<GraphModelDescriptor, GraphRelationalHostEdgeEffects> s_cache = new();

    /// <summary>Closes key types once per immutable definition without retaining a Host rental.</summary>
    internal static GraphRelationalHostEdgeEffects For(
        GraphModelDescriptor definition
    ) => s_cache.GetValue(
        definition,
        static value => (GraphRelationalHostEdgeEffects)Activator.CreateInstance(
            typeof(Typed<,,>)
                .MakeGenericType(value.GraphKeyType, value.NodeKeyType, value.EdgeKeyType),
            nonPublic: true)!);

    /// <summary>Captures the genuine original reference before its endpoint/kind witnesses can disappear.</summary>
    internal abstract ValueTask<object> CaptureAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    );

    /// <summary>Publishes actual structure/data transitions into the already requested group relation.</summary>
    internal abstract ValueTask PublishAsync(
        GraphRelationalMutationExecutor executor,
        GraphRelationalMutationStore store,
        object? beforeReference,
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken cancellationToken
    );

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Typed<TGraphKey, TNodeKey, TEdgeKey> : GraphRelationalHostEdgeEffects
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        internal override async ValueTask<object> CaptureAsync(
            GraphRelationalMutationStore store,
            GraphRelationalMutationRow row,
            CancellationToken cancellationToken
        )
        {
            var host = store.Binding;
            var identity = new GraphReferenceBinding<TGraphKey>(
                host.ReferenceDomain,
                (TGraphKey)store.GraphKey,
                host.ReferenceProvider.GetGraphReferenceComparison<TGraphKey>(host.Descriptor));

            var binding = new GraphMutationBinding<TGraphKey>(
                host,
                identity,
                null,
                explicitStructural: true,
                restricted: false);

            return await GraphRelationalMutationRows
                .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    store,
                    binding,
                    row,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        internal override async ValueTask PublishAsync(
            GraphRelationalMutationExecutor executor,
            GraphRelationalMutationStore store,
            object? beforeReference,
            GraphRelationalMutationRow? before,
            GraphRelationalMutationRow? after,
            CancellationToken cancellationToken
        )
        {
            var previous = beforeReference is EdgeReference<TGraphKey, TNodeKey, TEdgeKey> reference
                ? GraphValue.Specified<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>>(reference)
                : default;

            if (before is not null
                && after is not null)
            {
                // WHY: Native collation and converted-key equality decide whether structure survived;
                // unchanged local FKs do not prove unchanged principal-derived endpoint identities.
                if (!await GraphRelationalMutationRows
                    .StructureChangedAsync(store, before, after, cancellationToken)
                    .ConfigureAwait(false))
                {
                    await executor
                        .RecordDirectAsync(GraphDirectEdgeChangeKind.DataChanged, previous.Value, cancellationToken)
                        .ConfigureAwait(false);

                    return;
                }
            }

            if (previous.IsSpecified)
            {
                await executor
                    .RecordDirectAsync(GraphDirectEdgeChangeKind.Removed, previous.Value, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (after is not null)
            {
                var current =
                    (EdgeReference<TGraphKey, TNodeKey, TEdgeKey>)await CaptureAsync(store, after, cancellationToken)
                        .ConfigureAwait(false);

                await executor
                    .RecordDirectAsync(GraphDirectEdgeChangeKind.Added, current, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }
}
