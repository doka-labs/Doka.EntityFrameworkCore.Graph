namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphTemporalWritePlan
{
    /// <summary>
    /// Plans the deletion of every graph-owned feature row of an owner that is about to be removed; a Host-owned
    /// feature row requires explicit Host coordination and rejects the removal.
    /// </summary>
    internal static async ValueTask<MySqlGraphTemporalWritePlan> CreateOwnerRemovalAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow owner,
        CancellationToken cancellationToken
    )
    {
        var plan = new MySqlGraphTemporalWritePlan(protection);

        if (protection.Descriptor.Sources.All(source =>
            !StringComparer.Ordinal.Equals(source.OwnerPath, owner.Source.Path)))
        {
            return plan;
        }

        try
        {
            await protection
                .PrepareOwnerFeaturesAsync(owner, cancellationToken)
                .ConfigureAwait(false);

            using var borrowed = protection.BorrowVersionScope();
            using var features = new MySqlGraphFeatureSource(borrowed);
            using var current = protection.OpenFeatureOwner(borrowed, owner);
            using var page = await current
                .ReadAsync(2, cancellationToken)
                .ConfigureAwait(false);

            if (page is null
                || page.Count != 1)
            {
                throw Invalid("The removed feature owner is no longer one actual persisted row.");
            }

            await plan
                .RemoveOwnedAsync(features, owner.Source, page, 0, cancellationToken)
                .ConfigureAwait(false);

            return plan;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(plan, primary));

            throw;
        }
    }

    // WHY: Children are planned before their parent row so a recurrence rule loses its exceptions first.
    private async Task RemoveOwnedAsync(
        MySqlGraphFeatureSource features,
        GraphSourceDescriptor parent,
        MySqlGraphWriteProtection.CurrentPage parentPage,
        int ordinal,
        CancellationToken cancellationToken
    )
    {
        var children = _protection
            .Descriptor
            .Sources
            .Where(child => StringComparer.Ordinal.Equals(child.OwnerPath, parent.Path))
            .ToArray();

        foreach (var child in children)
        {
            using var current = await features
                .OpenOwnedAsync(child, parentPage, ordinal, cancellationToken, FeatureProperties(child))
                .ConfigureAwait(false);

            while (true)
            {
                using var page = await current
                    .ReadAsync(64, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                for (var index = 0; index < page.Count; index++)
                {
                    if (!child.GraphOwned)
                    {
                        throw new GraphMutationRejectedException(
                            GraphMutationRejectionReason.HostLifecycleRequired,
                            "Removing the owner requires explicit coordination of its Host-owned feature rows.");
                    }

                    await RemoveOwnedAsync(features, child, page, index, cancellationToken)
                        .ConfigureAwait(false);

                    Add(child, Row(page, index), null);
                }
            }
        }
    }
}
