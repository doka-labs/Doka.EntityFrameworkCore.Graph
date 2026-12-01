namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Shares optimistic proof ownership and native comparisons across relational providers.</summary>
internal static partial class GraphRelationalVersions
{
    private static async ValueTask<GraphRelationalMutationRow?> PrivateAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? owner,
        CancellationToken cancellationToken
    )
    {
        var binding = GraphPrivateProofSchema.Bind(store.Binding.Descriptor, owner?.Source);
        var address = await AddressAsync(store, binding, owner, cancellationToken)
            .ConfigureAwait(false);

        var source = GraphRelationalMutationPhysicalSources.Get(store.Binding.Descriptor, binding.Source.Metadata);
        GraphRelationalMutationRow? selected = null;

        try
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    null,
                    null,
                    address,
                    cancellationToken,
                    maximumRows: 2)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                if (selected is not null)
                {
                    row.Dispose();

                    throw Invalid("A private proof address has more than one actual native owner.");
                }

                selected = row;
            }

            return selected;
        }
        catch
        {
            selected?.Dispose();

            throw;
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static async ValueTask<bool> InitializeAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? owner,
        CancellationToken cancellationToken
    )
    {
        var binding = GraphPrivateProofSchema.Bind(store.Binding.Descriptor, owner?.Source);
        using var existing = await PrivateAsync(store, owner, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            RequireComponents(binding, existing);

            return false;
        }

        var address = await AddressAsync(store, binding, owner, cancellationToken)
            .ConfigureAwait(false);

        var values = new Dictionary<IProperty, object?>(address);

        // WHY: Keep ordered index access to initialize private proof components in their stored coordinate order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < binding.Components.Count; index++)
        {
            values.Add(binding.Components[index], Guid.NewGuid());
        }

        var source = GraphRelationalMutationPhysicalSources.Get(store.Binding.Descriptor, binding.Source.Metadata);
        _ = await store
            .InsertAsync(source, values, binding.Address, cancellationToken)
            .ConfigureAwait(false);

        using var inserted = await PrivateAsync(store, owner, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Invalid("The actual private proof insertion produced no owner.");

        return await store
            .MatchAsync(inserted, values, cancellationToken)
            .ConfigureAwait(false)
            ? true
            : throw Invalid("The inserted private proof differs from the actual supplied stamps.");
    }

    private static async Task RequirePrivateInitializedAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? owner,
        CancellationToken cancellationToken
    )
    {
        var binding = GraphPrivateProofSchema.Bind(store.Binding.Descriptor, owner?.Source);
        using var existing = await PrivateAsync(store, owner, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Invalid("Initialize the complete existing private proof state before ordinary operations.");

        RequireComponents(binding, existing);
    }

    /// <summary>Retires the actual private FK owner before deleting its protected authoritative principal.</summary>
    internal static async Task PrepareDeleteAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner,
        CancellationToken cancellationToken
    )
    {
        if (owner.Source.PrivateProofs is null
            || owner.PrivateRetired)
        {
            return;
        }

        await GraphRelationalMutationRows
            .CaptureKeysAsync(store, owner, cancellationToken)
            .ConfigureAwait(false);

        using var proof = await PrivateAsync(store, owner, cancellationToken)
            .ConfigureAwait(false);

        if (proof is null)
        {
            if (GraphRelationalMutationState.ReusePrivateRetirement(store, owner))
            {
                return;
            }

            throw Invalid("An owner cannot be deleted with an uninitialized configured private proof.");
        }

        if (await store
                .DeleteAsync(proof, cancellationToken)
                .ConfigureAwait(false)
            != 1)
        {
            throw Invalid("Private lifetime retirement lost its actual protected native owner.");
        }

        using var remaining = await PrivateAsync(store, owner, cancellationToken)
            .ConfigureAwait(false);

        if (remaining is not null)
        {
            throw Invalid("The private lifetime owner remained after its explicit retirement.");
        }

        owner.MarkPrivateRetired();
        GraphRelationalMutationState.RecordPrivateRetirement(store, owner);
    }

    private static IProperty? RoleProperty(
        GraphSourceDescriptor source,
        Func<GraphRoleDescriptor, bool> predicate
    ) => source
        .Roles
        .SingleOrDefault(predicate)
        ?.Properties
        .Single()
        .Metadata;

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
