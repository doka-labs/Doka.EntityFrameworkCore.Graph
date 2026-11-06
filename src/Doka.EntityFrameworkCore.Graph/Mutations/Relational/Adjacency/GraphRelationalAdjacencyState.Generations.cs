namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>Builds first coverage only inside the already protected original mutation boundary.</summary>
    private static async ValueTask<bool> EnsureAsync(
        GraphRelationalMutationStore store,
        CancellationToken token
    )
    {
        var header = Table(store, GraphAdjacencyTableRole.Scope);
        using var row = await FindAsync(store, header, Scope(store, header), token)
            .ConfigureAwait(false);

        if (row is null)
        {
            _ = await RebuildAsync(store, token)
                .ConfigureAwait(false);

            return true;
        }

        await RequireHeaderAsync(store, row, token)
            .ConfigureAwait(false);

        return false;
    }

    /// <summary>Checks the complete current publication tuple and its exact retained generation.</summary>
    internal static async ValueTask RequireHeaderAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow header,
        CancellationToken token
    )
    {
        var expected = Expected(store);
        var target = header.Value(Property(header.Source, "TargetGeneration"));
        var active = header.Value(Property(header.Source, "ActiveGeneration"));

        if (active is not ulong { } number
            || number == 0
            || header.Value(Property(header.Source, "ActiveProof")) is not byte proof
            || proof != 1
            || header.Value(Property(header.Source, "ActiveShape")) is not byte[] digest
            || !digest
                .AsSpan()
                .SequenceEqual(expected.Digest))
        {
            throw Invalid("The graph has no complete active coverage tuple for the configured storage shape.");
        }

        if (target is not null
            || header.Value(Property(header.Source, "TargetShape")) is not null)
        {
            _ = RequireOnlineCapture(store, header);
        }

        var table = Table(store, GraphAdjacencyTableRole.Generation);
        using var generation = await FindAsync(store, table, Scope(store, table, number), token)
                .ConfigureAwait(false)
            ?? throw Invalid("The active adjacency generation is absent from the retained relation.");

        RequireShape(store, generation, true);
    }

    internal static async IAsyncEnumerable<GraphRelationalMutationRow> GenerationsAsync(
        GraphRelationalMutationStore store,
        [EnumeratorCancellation] CancellationToken token,
        bool requireCoverage = true
    )
    {
        var table = Table(store, GraphAdjacencyTableRole.Generation);
        ulong? partial = null;
        ulong? cleaningActive = null;

        if (requireCoverage && store.Binding.Descriptor.Adjacency!.Declaration.OnlineRebuild)
        {
            var header = Table(store, GraphAdjacencyTableRole.Scope);
            using var owner = await FindAsync(store, header, Scope(store, header), token)
                .ConfigureAwait(false);

            if (owner?.Value(Property(header, "TargetGeneration")) is not null)
            {
                partial = RequireOnlineCapture(store, owner);
            }

            cleaningActive = CleaningActive(owner);
        }

        await foreach (var row in store
            .ReadRowsAsync(table, store.GraphKey, null, null, Scope(store, table), token)
            .ConfigureAwait(false))
        {
            var participation = GraphAdjacencyMaintenance.ClassifyGeneration(
                Number(row, "Generation"),
                partial,
                cleaningActive);

            if (participation is GraphAdjacencyGenerationParticipation.Retiring)
            {
                row.Dispose();

                continue;
            }

            try
            {
                RequireShape(
                    store,
                    row,
                    requireCoverage
                    && participation is GraphAdjacencyGenerationParticipation.Complete);
            }
            catch
            {
                row.Dispose();

                throw;
            }

            yield return row;
        }
    }

    /// <summary>Recognizes only the exact durable retirement owner before skipping complete maintenance.</summary>
    private static ulong? CleaningActive(
        GraphRelationalMutationRow? owner
    )
    {
        if (owner?.Value(Property(owner.Source, "OnlinePhase")) is not (byte)GraphOnlineRebuildStage.Cleaning)
        {
            return null;
        }

        var observed = ObserveOnline(owner, null);

        if (!GraphAdjacencyMaintenance.IsRetiringOnlineOwnership(observed))
        {
            throw Invalid("Retiring partial generations requires coherent committed replacement ownership.");
        }

        // WHY: Cleanup has withdrawn obsolete generations from complete writer ownership.
        // Requiring before coverage would reject writes; repopulation would reverse cleanup.
        return observed.ActiveGeneration;
    }

    /// <summary>Enumerates retirement storage only for targeted dependency withdrawal, never publication.</summary>
    private static async IAsyncEnumerable<GraphRelationalMutationRow> WithdrawnGenerationsAsync(
        GraphRelationalMutationStore store,
        [EnumeratorCancellation] CancellationToken token
    )
    {
        if (!store.Binding.Descriptor.Adjacency!.Declaration.OnlineRebuild)
        {
            yield break;
        }

        var header = Table(store, GraphAdjacencyTableRole.Scope);
        using var owner = await FindAsync(store, header, Scope(store, header), token)
            .ConfigureAwait(false);

        if (CleaningActive(owner) is not { } active)
        {
            yield break;
        }

        await foreach (var row in GenerationsAsync(store, token, false)
            .ConfigureAwait(false))
        {
            if (Number(row, "Generation") == active)
            {
                row.Dispose();

                continue;
            }

            yield return row;
        }
    }

    private static void RequireShape(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        bool requireCoverage
    )
    {
        var expected = Expected(store);
        _ = Number(row, "Generation");

        if (row.Value(Property(row.Source, "ShapeFormat")) is not int format
            || format != expected.Format
            || row.Value(Property(row.Source, "ShapeDigest")) is not byte[] digest
            || !digest
                .AsSpan()
                .SequenceEqual(expected.Digest)
            || row.Value(Property(row.Source, "ShapeDocument")) is not byte[] document
            || !document
                .AsSpan()
                .SequenceEqual(expected.Document)
            || (requireCoverage && row.Value(Property(row.Source, "CoverageValidated")) is not (byte)1))
        {
            throw Invalid("A retained generation has an incompatible complete shape or missing coverage proof.");
        }
    }

    /// <summary>Builds and validates native rows before publishing a new active generation.</summary>
    internal static async ValueTask<long> RebuildAsync(
        GraphRelationalMutationStore store,
        CancellationToken token
    )
    {
        await store
            .PrepareDatabaseBeforeImagesAsync(token)
            .ConfigureAwait(false);

        var header = Table(store, GraphAdjacencyTableRole.Scope);
        using var existing = await FindAsync(store, header, Scope(store, header), token)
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
                    .InsertAsync(header, initial, [], token)
                    .ConfigureAwait(false);

                inserted = await FindAsync(store, header, Scope(store, header), token)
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

            await foreach (var retained in GenerationsAsync(store, token, false)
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
                .InsertAsync(generations, values, [], token)
                .ConfigureAwait(false);

            var allocation = GraphAdjacencyMaintenance.TargetAllocation(
                new RelationalRowValues(null, header, null),
                next,
                shape,
                store.Binding.Descriptor.Adjacency!.Declaration.OnlineRebuild);

            await UpdateOneAsync(store, current, allocation, token)
                .ConfigureAwait(false);

            await ClearAllAsync(store, token)
                .ConfigureAwait(false);

            long entries = 0;

            await foreach (var generation in GenerationsAsync(store, token, false)
                .ConfigureAwait(false))
            {
                using (generation)
                {
                    var number = Number(generation, "Generation");
                    entries = checked(entries
                        + await PopulateAsync(store, number, token)
                            .ConfigureAwait(false));

                    await RequirePopulationAsync(store, number, token)
                        .ConfigureAwait(false);

                    await UpdateOneAsync(
                            store,
                            generation,
                            new Dictionary<IProperty, object?>
                            {
                                [Property(generations, "CoverageValidated")] = (byte)1,
                            },
                            token)
                        .ConfigureAwait(false);
                }
            }

            // WHY: The publication update follows complete population and both-direction validation.
            // A caller's earlier preview never authorizes this fresh native transition.
            using var publish = await FindAsync(store, header, Scope(store, header), token)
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
                    token)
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
            || (type == typeof(decimal) && mapping.Precision >= 20 && mapping.Scale is 0))
        {
            return ulong.MaxValue;
        }

        throw Invalid("The private generation allocator has no qualified exact native counter capacity.");
    }

    private static async ValueTask ClearAllAsync(
        GraphRelationalMutationStore store,
        CancellationToken token
    )
    {
        await GraphAdjacencyMaintenance
            .RetireAsync(
                new RelationalRetirementRows(store),
                GraphAdjacencyRetirementScope.DerivedRows,
                token)
            .ConfigureAwait(false);
    }

    private static async ValueTask<long> PopulateAsync(
        GraphRelationalMutationStore store,
        ulong generation,
        CancellationToken token
    )
    {
        if (await store
                .TryPopulateAdjacencyAsync(generation, token)
                .ConfigureAwait(false) is { } populated)
        {
            return populated;
        }

        var sources = store.Binding.Descriptor.Sources;
        long count = 0;

        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, store.GraphKey, null, token)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    if (Has(store, GraphAdjacencyTableRole.CompactNode))
                    {
                        _ = await NodeAsync(store, generation, row, true, token)
                            .ConfigureAwait(false);

                        count = checked(count + 1);
                    }
                }
            }
        }

        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, store.GraphKey, null, token)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    count = checked(count
                        + await PutOriginalAsync(store, generation, row, token)
                            .ConfigureAwait(false));
                }
            }
        }

        return count;
    }

    private static async ValueTask UpdateOneAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken token
    )
    {
        if (await store
                .UpdateAsync(row, values, token)
                .ConfigureAwait(false)
            != 1)
        {
            throw Invalid("A protected private adjacency transition did not affect exactly its retained row.");
        }
    }

    private static async ValueTask DeleteMatchingAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        IReadOnlyDictionary<IProperty, object?>? identity,
        CancellationToken token,
        bool scan = false
    ) => _ = await DeleteRowsAsync(store, table, identity, token, scan)
        .ConfigureAwait(false);

    private static async ValueTask<long> DeleteRowsAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        IReadOnlyDictionary<IProperty, object?>? identity,
        CancellationToken token,
        bool scan = false
    )
    {
        long count = 0;
        var values = identity ?? Scope(store, table);
        var rows = scan
            ? store.ReadScanRowsAsync(table, store.GraphKey, values, token)
            : store.ReadRowsAsync(table, store.GraphKey, null, null, values, token);

        await foreach (var row in rows
            .ConfigureAwait(false))
        {
            using (row)
            {
                if (await store
                        .DeleteAsync(row, token)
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
