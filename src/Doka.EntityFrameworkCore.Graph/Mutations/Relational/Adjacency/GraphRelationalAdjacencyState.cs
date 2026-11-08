namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Maintains configured derived rows inside the original protected Host mutation boundary.</summary>
internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>Detects first coverage before any private effect can make broad bootstrap capture too late.</summary>
    internal static async ValueTask<bool> RequiresBootstrapAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null)
        {
            return false;
        }

        var header = Table(store, GraphAdjacencyTableRole.Scope);
        using var row = await FindAsync(store, header, Scope(store, header), cancellationToken)
            .ConfigureAwait(false);

        return row is null;
    }

    /// <summary>Initializes missing coverage before a first original insertion can consume its effect marker.</summary>
    internal static async ValueTask PrepareInsertAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null
            || Suspended(store))
        {
            return;
        }

        _ = await EnsureAsync(store, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Checks existing coverage before destructive original DML can cascade away its evidence.</summary>
    internal static async ValueTask PrepareAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken,
        bool deleting = false
    )
    {
        if (store.Binding.Descriptor.Adjacency is null
            || !Structural(row.Source)
            || Suspended(store))
        {
            return;
        }

        _ = await EnsureAsync(store, cancellationToken)
            .ConfigureAwait(false);

        await GraphRelationalMutationRows
            .CaptureKeysAsync(store, row, cancellationToken)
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

                var number = Number(generation, "Generation");

                if (row.Source.Kind is GraphSourceKind.Edge)
                {
                    await RequireOriginalAsync(store, number, row, cancellationToken)
                        .ConfigureAwait(false);
                }
                else if (Has(store, GraphAdjacencyTableRole.CompactNode))
                {
                    _ = await NodeAsync(store, number, row, false, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }

        // WHY: Retired compact maps still carry native relationships to authoritative rows.
        // Withdraw only this addressed before-row's remaining dependencies; their partial
        // generations are no longer coverage targets and must never be repopulated.
        await foreach (var generation in WithdrawnGenerationsAsync(store, cancellationToken)

            // WHY: WithdrawnGenerationsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            using (generation)
            {
                var number = Number(generation, "Generation");

                if (row.Source.Kind is GraphSourceKind.Edge)
                {
                    await RemoveOriginalAsync(
                            store,
                            number,
                            row,
                            cancellationToken,
                            GraphAdjacencyGenerationParticipation.Retiring)
                        .ConfigureAwait(false);
                }
                else
                {
                    await WithdrawRetiredNodeAsync(store, number, row, deleting, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>
    /// Withdraws dependent witnesses before native restrict relationships can block owner retirement.
    /// </summary>
    internal static async ValueTask PrepareDeleteAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null
            || !Structural(row.Source)
            || Suspended(store))
        {
            return;
        }

        await PrepareAsync(store, row, cancellationToken, deleting: true)
            .ConfigureAwait(false);

        await WithdrawPreparedAsync(store, row, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Withdraws one previously checked before-image after all affected images have been captured.</summary>
    internal static async ValueTask WithdrawPreparedAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null
            || !Structural(row.Source)
            || Suspended(store))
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

                if (row.Source.Kind is GraphSourceKind.Edge)
                {
                    await RemoveOriginalAsync(store, number, row, cancellationToken)
                        .ConfigureAwait(false);
                }
                else if (Has(store, GraphAdjacencyTableRole.CompactNode))
                {
                    await RemoveNodeAsync(store, number, row, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    /// <summary>Restores an explicitly withdrawn original even when its authoritative columns did not change.</summary>
    internal static async ValueTask PublishPreparedOriginalAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow after,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null
            || Suspended(store))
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
                await PutOriginalAsync(store,
                        Number(generation, "Generation"),
                        after,
                        cancellationToken,
                        Partial(generation))
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>Allocates the new compact node address after a checked old address was withdrawn.</summary>
    internal static async ValueTask PublishPreparedNodeAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow after,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null
            || Suspended(store)
            || !Has(store, GraphAdjacencyTableRole.CompactNode))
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
                _ = await NodeAsync(store, Number(generation, "Generation"), after, true, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Applies one actual structural before/after transition to every compatible retained generation.
    /// </summary>
    internal static async ValueTask FinishAsync(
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

    private static async ValueTask RequireRetiredPopulationAsync(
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
                    store.GraphKey,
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
    internal static async ValueTask PrepareDefinitionAsync(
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

    /// <summary>Reconciles a nonlocal controlled Host impact under its existing complete write protection.</summary>
    internal static async ValueTask SynchronizeAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null)
        {
            return;
        }

        await store
            .PrepareDatabaseBeforeImagesAsync(cancellationToken)
            .ConfigureAwait(false);

        if (await EnsureAsync(store, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        await ClearAllAsync(store, cancellationToken)
            .ConfigureAwait(false);

        await PopulateRetainedAsync(store, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask PopulateRetainedAsync(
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
    internal static async ValueTask EndAsync(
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

    /// <summary>
    /// Gets an authorized private role from the finalized descriptor, never from caller-supplied names.
    /// </summary>
    internal static GraphSourceDescriptor Table(
        GraphRelationalMutationStore store,
        GraphAdjacencyTableRole role
    )
    {
        var descriptor = store.Binding.Descriptor;
        var table = descriptor.Adjacency!.Tables.Single(item => item.Role == role);
        var entity = descriptor
                .Sources[0]
                .Metadata
                .Model
                .FindEntityType(table.EntityName)
            ?? throw Invalid("A configured adjacency role is absent from the actual captured model.");

        return GraphRelationalMutationPhysicalSources.Get(descriptor, entity);
    }

    internal static IProperty Property(
        GraphSourceDescriptor table,
        string name
    ) => table.Metadata.FindProperty(name) ?? throw Invalid("A configured adjacency coordinate is absent.");

    /// <summary>Uses canonical graph components for the copied native scope columns.</summary>
    internal static Dictionary<IProperty, object?> Scope(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        ulong? generation = null
    ) => Scope(store.Binding.Descriptor, store.GraphKey, table, generation);

    /// <summary>Shares the exact copied native scope tuple with lifecycle protection.</summary>
    internal static Dictionary<IProperty, object?> Scope(
        GraphModelDescriptor definition,
        object graphKey,
        GraphSourceDescriptor table,
        ulong? generation = null
    )
    {
        var key = definition.Sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey;

        var values = new Dictionary<IProperty, object?>();

        if (key is null)
        {
            values.Add(Property(table, "ScopeSlot"), (byte)1);
        }
        else
        {
            var parts = GraphRelationalProjection.Split(key, graphKey);

            for (var index = 0; index < parts.Length; index++)
            {
                values.Add(Property(table, "S" + index.ToString(CultureInfo.InvariantCulture)), parts[index]);
            }
        }

        if (generation is { } number)
        {
            values.Add(Property(table, "Generation"), number);
        }

        return values;
    }

    internal static async ValueTask<GraphRelationalMutationRow?> FindAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor table,
        IReadOnlyDictionary<IProperty, object?> identity,
        CancellationToken cancellationToken
    )
    {
        GraphRelationalMutationRow? found = null;

        try
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    table,
                    store.GraphKey,
                    null,
                    null,
                    identity,
                    cancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (found is not null)
                {
                    row.Dispose();
                    throw Invalid("A complete derived identity resolves to multiple physical rows.");
                }

                found = row;
            }

            return found;
        }
        catch
        {
            found?.Dispose();

            throw;
        }
    }

    internal static bool Has(
        GraphRelationalMutationStore store,
        GraphAdjacencyTableRole role
    ) => store.Binding.Descriptor.Adjacency!.Tables.Any(table => table.Role == role);

    internal static ulong Number(
        GraphRelationalMutationRow row,
        string name
    ) => row.Value(Property(row.Source, name)) is ulong value and > 0
        ? value
        : throw Invalid("A stored private adjacency reference is not a positive mapped counter.");

    private static bool Structural(
        GraphSourceDescriptor? source
    ) => source?.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode or GraphSourceKind.Edge;

    internal static GraphMutationRejectedException Invalid(
        string message
    ) => GraphRelationalMutationRows.Invariant(message);

    private static GraphRelationalAdjacencyShape Expected(
        GraphRelationalMutationStore store
    ) => GraphRelationalAdjacencyShape.For(
        store.Binding.Descriptor.Adjacency!.StorageShape
        ?? throw Invalid("A configured adjacency generation lacks its complete storage shape."));
}
