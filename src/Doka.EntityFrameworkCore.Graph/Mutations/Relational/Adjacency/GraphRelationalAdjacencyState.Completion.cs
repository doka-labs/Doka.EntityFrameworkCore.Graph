namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>
    /// Applies one actual structural before/after transition to every compatible retained generation.
    /// </summary>
    internal static async Task FinishAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null
            || Suspended(store))
        {
            return;
        }

        if ((after ?? before)?.Source.Kind is GraphSourceKind.Instance)
        {
            if (before is null
                && after is not null)
            {
                _ = await EnsureAsync(store, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (before is not null
                && after is null)
            {
                await RequireRetiredPopulationAsync(store, cancellationToken)
                    .ConfigureAwait(false);

                await EndAsync(store, cancellationToken)
                    .ConfigureAwait(false);
            }

            return;
        }

        if (!Structural((after ?? before)?.Source))
        {
            return;
        }

        // WHY: First publication is a complete-protected population, including this actual inserted
        // row. Replaying the same insertion afterward would manufacture duplicate derived owners.
        if (await EnsureAsync(store, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        if (before is not null
            && after is not null
            && await SameStructureAsync(store, before, after, cancellationToken)
                .ConfigureAwait(false))
        {
            return;
        }

        await foreach (var generation in GenerationsAsync(store, cancellationToken)

            // WHY: GenerationsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (generation)
            {
                var number = Number(generation, "Generation");

                if (before?.Source.Kind is GraphSourceKind.Edge)
                {
                    await RemoveOriginalAsync(store, number, before, cancellationToken)
                        .ConfigureAwait(false);
                }
                else if (before is not null
                    && after is null
                    && Has(store, GraphAdjacencyTableRole.CompactNode))
                {
                    await RemoveNodeAsync(store, number, before, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (after?.Source.Kind is GraphSourceKind.Edge)
                {
                    await PutOriginalAsync(store, number, after, cancellationToken, Partial(generation))
                        .ConfigureAwait(false);
                }
                else if (after is not null
                    && Has(store, GraphAdjacencyTableRole.CompactNode))
                {
                    _ = await NodeAsync(store, number, after, before is null || Partial(generation), cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task RequireRetiredPopulationAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        // WHY: Use indexed traversal of the source list to check retired populations in their stored source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < store.Binding.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = store.Binding.Descriptor.Sources[sourceIndex];

            if (!Structural(source))
            {
                continue;
            }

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
                throw Invalid("A retired graph instance still has participating node or original owners.");
            }
        }
    }

    /// <summary>Validates the complete before relation for a nonlocal controlled Host transition.</summary>
    internal static async Task PrepareDefinitionAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null)
        {
            return;
        }

        _ = await EnsureAsync(store, cancellationToken)
            .ConfigureAwait(false);

        await foreach (var generation in GenerationsAsync(store, cancellationToken)

            // WHY: GenerationsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (generation)
            {
                if (Partial(generation))
                {
                    continue;
                }

                await RequirePopulationAsync(store, Number(generation, "Generation"), cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async Task PopulateRetainedAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        await foreach (var generation in GenerationsAsync(store, cancellationToken)

            // WHY: GenerationsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (generation)
            {
                var number = Number(generation, "Generation");
                _ = await PopulateAsync(store, number, cancellationToken)
                    .ConfigureAwait(false);

                await RequirePopulationAsync(store, number, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    private static async ValueTask<bool> SameStructureAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow before,
        GraphRelationalMutationRow after,
        CancellationToken cancellationToken
    )
    {
        if (!ReferenceEquals(before.Source, after.Source)
            || !await GraphRelationalMutationRows
                .SamePhysicalAsync(store, before, after, cancellationToken)
                .ConfigureAwait(false))
        {
            return false;
        }

        return !await GraphRelationalMutationRows
            .StructureChangedAsync(store, before, after, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Clears derived instance storage only after the authoritative lifecycle has retired its owners.
    /// </summary>
    internal static async Task EndAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null)
        {
            return;
        }

        await GraphAdjacencyMaintenance
            .RetireAsync(
                new RelationalRetirementRows(store),
                GraphAdjacencyRetirementScope.Instance,
                cancellationToken)
            .ConfigureAwait(false);
    }
}
