namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalAdjacencyState
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>Builds and validates native rows before publishing a new active generation.</summary>
    internal static async ValueTask<long> RebuildAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        await store
            .PrepareDatabaseBeforeImagesAsync(cancellationToken)
            .ConfigureAwait(false);

        var header = Table(store, GraphAdjacencyTableRole.Scope);
        using var existing = await FindAsync(store, header, Scope(store, header), cancellationToken)
            .ConfigureAwait(false);

        GraphRelationalMutationRow? inserted = null;

        try
        {
            var current = existing;

            if (current is null)
            {
                var initial = Scope(store, header);
                initial.Add(Property(header, "NextGeneration"), 1UL);
                _ = await store
                    .InsertAsync(header, initial, [], cancellationToken)
                    .ConfigureAwait(false);

                inserted = await FindAsync(store, header, Scope(store, header), cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A newly created scope could not be read back by its complete native key.");

                current = inserted;
            }

            if (current.Value(Property(header, "TargetGeneration")) is not null)
            {
                throw Invalid("An unfinished target requires its coordinated rebuild recovery.");
            }

            var next = Number(current, "NextGeneration");

            GraphAdjacencyMaintenance.RequireGenerationCounter(
                next,
                CounterMaximum(Property(header, "NextGeneration")));

            await foreach (var retained in GenerationsAsync(store, cancellationToken, false)

                // WHY: GenerationsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (retained)
                {
                    GraphAdjacencyMaintenance.RequireAllocationAfterRetained(Number(retained, "Generation"), next);
                }
            }

            var shape = Expected(store);
            var generations = Table(store, GraphAdjacencyTableRole.Generation);
            var values = GraphAdjacencyMaintenance.GenerationRow(
                Scope(store, generations),
                new RelationalRowValues(null, generations, null),
                next,
                shape);

            _ = await store
                .InsertAsync(generations, values, [], cancellationToken)
                .ConfigureAwait(false);

            var allocation = GraphAdjacencyMaintenance.TargetAllocation(
                new RelationalRowValues(null, header, null),
                next,
                shape,
                store.Binding.Descriptor.Adjacency!.Declaration.OnlineRebuild);

            await UpdateOneAsync(store, current, allocation, cancellationToken)
                .ConfigureAwait(false);

            await ClearAllAsync(store, cancellationToken)
                .ConfigureAwait(false);

            long entries = 0;

            await foreach (var generation in GenerationsAsync(store, cancellationToken, false)

                // WHY: GenerationsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (generation)
                {
                    var number = Number(generation, "Generation");
                    entries = checked(entries
                        + await PopulateAsync(store, number, cancellationToken)
                            .ConfigureAwait(false));

                    await RequirePopulationAsync(store, number, cancellationToken)
                        .ConfigureAwait(false);

                    await UpdateOneAsync(
                            store,
                            generation,
                            new Dictionary<IProperty, object?>
                            {
                                [Property(generations, "CoverageValidated")] = (byte)1,
                            },
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            // WHY: The publication update follows complete population and both-direction validation.
            // A caller's earlier preview never authorizes this fresh native transition.
            using var publish = await FindAsync(store, header, Scope(store, header), cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("The protected adjacency scope disappeared before publication.");

            await UpdateOneAsync(
                    store,
                    publish,
                    GraphAdjacencyMaintenance.ActivePublication(
                        new RelationalRowValues(null, header, null),
                        next,
                        shape.Digest,
                        false),
                    cancellationToken)
                .ConfigureAwait(false);

            return entries;
        }
        finally
        {
            inserted?.Dispose();
        }
    }

    private static ulong CounterMaximum(
        IProperty property
    )
    {
        var mapping = property.GetRelationalTypeMapping();
        var type = mapping.Converter?.ProviderClrType ?? mapping.ClrType;

        if (type == typeof(long))
        {
            return long.MaxValue;
        }

        if (type == typeof(ulong)
            || (type == typeof(decimal) && mapping is { Precision: >= 20, Scale: 0 }))
        {
            return ulong.MaxValue;
        }

        throw Invalid("The private generation allocator has no qualified exact native counter capacity.");
    }

    private static async Task ClearAllAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        await GraphAdjacencyMaintenance
            .RetireAsync(
                new RelationalRetirementRows(store),
                GraphAdjacencyRetirementScope.DerivedRows,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask<long> PopulateAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        if (await store
                .TryPopulateAdjacencyAsync(generation, cancellationToken)
                .ConfigureAwait(false) is { } populated)
        {
            return populated;
        }

        var sources = store.Binding.Descriptor.Sources;
        long count = 0;

        // WHY: Keep ordered index access to populate node sources before the separate edge pass in frozen source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    if (Has(store, GraphAdjacencyTableRole.CompactNode))
                    {
                        _ = await NodeAsync(store, generation, row, true, cancellationToken)
                            .ConfigureAwait(false);

                        count = checked(count + 1);
                    }
                }
            }
        }

        // WHY: Keep ordered index access to populate node sources before the separate edge pass in frozen source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    count = checked(count
                        + await PutOriginalAsync(store, generation, row, cancellationToken)
                            .ConfigureAwait(false));
                }
            }
        }

        return count;
    }

    private static async Task UpdateOneAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        if (await store
                .UpdateAsync(row, values, cancellationToken)
                .ConfigureAwait(false)
            != 1)
        {
            throw Invalid("A protected private adjacency transition did not affect exactly its retained row.");
        }
    }

    private static async Task DeleteMatchingAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        IReadOnlyDictionary<IProperty, object?>? identity,
        CancellationToken cancellationToken,
        bool scan = false
    ) => _ = await DeleteRowsAsync(store, table, identity, cancellationToken, scan)
        .ConfigureAwait(false);

    private static async ValueTask<long> DeleteRowsAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        IReadOnlyDictionary<IProperty, object?>? identity,
        CancellationToken cancellationToken,
        bool scan = false
    )
    {
        long count = 0;
        var values = identity ?? Scope(store, table);
        var rows = scan
            ? store.ReadScanRowsAsync(table, values, cancellationToken)
            : store.ReadRowsAsync(table, null, null, values, cancellationToken);

        await foreach (var row in rows
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (row)
            {
                if (await store
                        .DeleteAsync(row, cancellationToken)
                        .ConfigureAwait(false)
                    != 1)
                {
                    throw Invalid("A protected private adjacency row could not be removed exactly once.");
                }

                count++;
            }
        }

        return count;
    }
}
