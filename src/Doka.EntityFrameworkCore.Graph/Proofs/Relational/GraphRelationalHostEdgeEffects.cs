namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
    internal abstract ValueTask<Reference> CaptureAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    );

    /// <summary>Publishes actual structure/data transitions into the already requested group relation.</summary>
    internal abstract Task PublishAsync(
        GraphRelationalMutationExecutor executor,
        GraphRelationalMutationStore store,
        Reference? beforeReference,
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken cancellationToken
    );

    /// <summary>Holds one captured original edge reference of the graph's actual key types.</summary>
    internal abstract class Reference
    {
        private protected Reference() { }
    }

    private sealed class Reference<TGraphKey, TNodeKey, TEdgeKey> : Reference
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        internal Reference(
            EdgeReference<TGraphKey, TNodeKey, TEdgeKey> value
        )
        {
            Value = value;
        }

        internal EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Value { get; }
    }

    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Typed<TGraphKey, TNodeKey, TEdgeKey> : GraphRelationalHostEdgeEffects
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        internal override async ValueTask<Reference> CaptureAsync(
            GraphRelationalMutationStore store,
            GraphRelationalMutationRow row,
            CancellationToken cancellationToken
        ) => new Reference<TGraphKey, TNodeKey, TEdgeKey>(
            await CaptureTypedAsync(store, row, cancellationToken)
                .ConfigureAwait(false));

        private static async ValueTask<EdgeReference<TGraphKey, TNodeKey, TEdgeKey>> CaptureTypedAsync(
            GraphRelationalMutationStore store,
            GraphRelationalMutationRow row,
            CancellationToken cancellationToken
        )
        {
            var host = store.Binding;
            var identity = new GraphReferenceBinding<TGraphKey>(
                host.ReferenceDomain,
                store.GraphKey.Require<TGraphKey>(),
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

        internal override async Task PublishAsync(
            GraphRelationalMutationExecutor executor,
            GraphRelationalMutationStore store,
            Reference? beforeReference,
            GraphRelationalMutationRow? before,
            GraphRelationalMutationRow? after,
            CancellationToken cancellationToken
        )
        {
            var previous = beforeReference is Reference<TGraphKey, TNodeKey, TEdgeKey> { Value: var reference }
                ? GraphValue.Specified(reference)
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
                var current = await CaptureTypedAsync(store, after, cancellationToken)
                    .ConfigureAwait(false);

                await executor
                    .RecordDirectAsync(GraphDirectEdgeChangeKind.Added, current, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }
}
