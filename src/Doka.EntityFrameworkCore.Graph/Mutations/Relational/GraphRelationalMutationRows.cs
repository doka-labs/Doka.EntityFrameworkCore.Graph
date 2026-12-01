namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Shares canonical row resolution and creation binding while native equality remains in the store.</summary>
internal static partial class GraphRelationalMutationRows
{
    internal static async Task RequireInstanceAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        var mapped = false;

        // WHY: Keep ordered index access to check configured instance sources in their frozen order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < store.Binding.Descriptor.Sources.Count; index++)
        {
            var source = store.Binding.Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Instance)
            {
                continue;
            }

            mapped = true;

            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    null,
                    null,
                    null,
                    cancellationToken,
                    maximumRows: 1)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                row.Dispose();

                return;
            }
        }

        if (mapped)
        {
            throw new GraphReferenceException(GraphReferenceRole.Graph, "The required graph instance is absent.");
        }
    }

    internal static ValueTask<GraphRelationalMutationRow?> FindNodeAsync(
        GraphRelationalMutationStore store,
        GraphInstanceKey graphKey,
        GraphSourceKey key,
        CancellationToken cancellationToken
    ) => FindAsync(store, graphKey, GraphSourceKind.Node, key, cancellationToken);

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal static async ValueTask<GraphRelationalMutationRow?> FindAsync(
        GraphRelationalMutationStore store,
        GraphInstanceKey graphKey,
        GraphSourceKind kind,
        GraphSourceKey key,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? selected = null;

        try
        {
            // WHY: Keep ordered index access to resolve the first matching stored source before returning a row.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < store.Binding.Descriptor.Sources.Count; index++)
            {
                var source = store.Binding.Descriptor.Sources[index];

                if (source.Kind != kind
                    && !(kind is GraphSourceKind.Node && source.Kind is GraphSourceKind.HostNode))
                {
                    continue;
                }

                if (kind is GraphSourceKind.Edge
                    && !store.Binding.Descriptor.IsMultigraph)
                {
                    var simple = GraphRelationalCanonicalIdentity.ReadSimpleKey(key);
                    await SelectSimpleAsync(source, simple.First, simple.Second, simple.Kind, cancellationToken)
                        .ConfigureAwait(false);

                    if (simple.Kind is EdgeKind.Undirected)
                    {
                        await SelectSimpleAsync(source, simple.Second, simple.First, simple.Kind, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                else
                {
                    await SelectAsync(source, source.Key, key, null, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            return selected;
        }
        catch
        {
            selected?.Dispose();

            throw;
        }

        async ValueTask SelectSimpleAsync(
            GraphSourceDescriptor source,
            GraphSourceKey first,
            GraphSourceKey second,
            EdgeKind edgeKind,
            CancellationToken operationCancellationToken
        )
        {
            var values = await StructureAsync(
                    store,
                    source,
                    graphKey,
                    null,
                    first,
                    second,
                    edgeKind,
                    operationCancellationToken)
                .ConfigureAwait(false);

            if (values is not null)
            {
                await SelectAsync(source, null, null, values, operationCancellationToken)
                    .ConfigureAwait(false);
            }
        }

        async ValueTask SelectAsync(
            GraphSourceDescriptor source,
            GraphKeyDescriptor? identity,
            GraphKeyValue? value,
            IReadOnlyDictionary<IProperty, object?>? predicates,
            CancellationToken operationCancellationToken
        )
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    identity,
                    value,
                    predicates,
                    operationCancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(operationCancellationToken)
                .ConfigureAwait(false))
            {
                // WHY: SelectAsync is awaited inside the outer try; only its unwound catch can release selected.
                // ReSharper disable once AccessToDisposedClosure
                if (selected is null)
                {
                    selected = row;

                    continue;
                }

                using (row)
                {
                    // WHY: The comparison finishes before the outer catch can release selected or this row ends.
                    // ReSharper disable once AccessToDisposedClosure
                    if (!await SamePhysicalAsync(store, selected, row, operationCancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Invariant("A logical graph identity resolves to multiple physical owners.");
                    }
                }
            }
        }
    }

    internal static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
