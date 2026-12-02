namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
    internal static async Task PrepareInsertAsync(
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
    internal static async Task PrepareAsync(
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
    internal static async Task PrepareDeleteAsync(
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
    internal static async Task WithdrawPreparedAsync(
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
    internal static async Task PublishPreparedOriginalAsync(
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
                await PutOriginalAsync(
                        store,
                        Number(generation, "Generation"),
                        after,
                        cancellationToken,
                        Partial(generation))
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>Allocates the new compact node address after a checked old address was withdrawn.</summary>
    internal static async Task PublishPreparedNodeAsync(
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
}
