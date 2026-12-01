namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphAdjacencyRebuild
{
    /// <summary>Rebuilds within an existing operation without opening another frame or publishing a failure.</summary>
    private static async Task BuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection.MaintenanceScope acquisition,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = acquisition.Protection;
        var target = protection.GenerationState.TargetGeneration
            ?? throw Invalid("The rebuild acquisition has no actual owned target.");

        acquisition.RequireRebuildGeneration(target);

        // WHY: Every compatible retained generation remains a required writer/reader relation.
        // A valid new active generation cannot leave an older required generation damaged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < protection.GenerationState.Generations.Count; index++)
        {
            var generation = protection.GenerationState.Generations[index];
            await ClearAsync(acquisition, generation, cancellationToken)
                .ConfigureAwait(false);

            await PopulateNodesAsync(acquisition, generation, cancellationToken)
                .ConfigureAwait(false);

            await PopulateOriginalsAsync(acquisition, generation, cancellationToken)
                .ConfigureAwait(false);
        }

        using var inspection = await MySqlGraphAdjacencyValidation
            .ValidateRebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                acquisition,
                cancellationToken)
            .ConfigureAwait(false);

        inspection.RequireCandidate(acquisition);
        await acquisition
            .RecheckInstanceAsync(cancellationToken)
            .ConfigureAwait(false);

        inspection.ClaimCandidate(acquisition);
        await PublishAsync(acquisition, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task ClearAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        await MySqlGraphAdjacencyStore
            .ClearGenerationRowsAsync(scope.Protection, generation, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task PopulateNodesAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;

        if (protection.Descriptor.Adjacency!.Tables.All(table => !(table.Role is GraphAdjacencyTableRole.CompactNode)))
        {
            return;
        }

        // WHY: PopulateNodesAsync walks protection.Descriptor.Sources in stored order, completing each native
        // operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < protection.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = protection.Descriptor.Sources[sourceIndex];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                continue;
            }

            using var current = scope.OpenSource(source);

            while (true)
            {
                using var page = await current
                    .ReadAsync(MySqlGraphAdjacencyValidation.BatchSize, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                for (var row = 0; row < page.Count; row++)
                {
                    await MySqlGraphCompactReferences
                        .ResolveRebuildNodeAsync(
                            scope,
                            generation,
                            page,
                            page[row],
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task PopulateOriginalsAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        if (await MySqlGraphSetPopulation
            .TryPopulateAsync(scope, generation, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        var protection = scope.Protection;

        // WHY: PopulateOriginalsAsync walks protection.Descriptor.Sources in stored order, completing each native
        // operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < protection.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = protection.Descriptor.Sources[sourceIndex];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            using var current = scope.OpenSource(source);

            while (true)
            {
                using var page = await current
                    .ReadAsync(MySqlGraphAdjacencyValidation.BatchSize, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                for (var row = 0; row < page.Count; row++)
                {
                    await MySqlGraphAdjacencyStore
                        .PutRebuildOriginalAsync(
                            scope,
                            generation,
                            page,
                            page[row],
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }
}
