namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalVersions
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static async Task FinishOwnerAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken cancellationToken
    )
    {
        if (before is not null
            && after is not null)
        {
            var version = RoleProperty(before.Source, static role => role.Kind is GraphRoleKind.Version);
            var incarnation = RoleProperty(before.Source, static role => role.Kind is GraphRoleKind.Incarnation);

            if (version is not null
                && await store
                    .MatchAsync(
                        after,
                        new Dictionary<IProperty, object?> { [version] = before.Value(version) },
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invalid("The affected Host-owned version did not advance; Graph cannot guess its generator.");
            }

            if (incarnation is not null
                && !ReferenceEquals(version, incarnation)
                && !await store
                    .MatchAsync(
                        after,
                        new Dictionary<IProperty, object?>
                        {
                            [incarnation] = before.Value(incarnation),
                        },
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invalid("An ordinary data mutation changed its surviving owner's stable incarnation.");
            }
        }

        if (before is not null
            && after is not null
            && before.Source.PrivateProofs is not null
            && await IdentityMovedAsync(store, before, after, cancellationToken)
                .ConfigureAwait(false))
        {
            // WHY: A changed canonical owner address withdraws one logical lifetime and admits another.
            // Its old proof must not remain orphaned or be reused at the new identity.
            if (!before.PrivateRetired)
            {
                using var oldProof = await PrivateAsync(store, before, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A moved logical owner lost its original initialized private proof.");

                if (await store
                        .DeleteAsync(oldProof, cancellationToken)
                        .ConfigureAwait(false)
                    != 1)
                {
                    throw Invalid("A moved logical owner lost its protected old private address.");
                }
            }

            if (!await InitializeAsync(store, after, cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("A moved logical owner cannot inherit an existing destination lifetime proof.");
            }

            return;
        }

        var currentSource = (before ?? after)?.Source;

        if (currentSource?.Kind is GraphSourceKind.Instance
            && store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            if (before is null
                && after is not null)
            {
                if (!await InitializeAsync(store, null, cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("A new graph instance cannot inherit an earlier lifetime's private proof.");
                }
            }
            else if (after is null)
            {
                await RetireInstanceAsync(store, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if ((before ?? after)?.Source.PrivateProofs is null)
        {
            return;
        }

        if (before is null
            && after is not null)
        {
            // WHY: Every new lifetime gets a new private incarnation, even when its public key is reused.
            if (!await InitializeAsync(store, after, cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("A newly inserted owner cannot inherit an earlier lifetime's private proof.");
            }

            return;
        }

        if (after is null
            && before is { PrivateRetired: true })
        {
            return;
        }

        using var proof = await PrivateAsync(store, before, cancellationToken)
                .ConfigureAwait(false)
            ?? throw Invalid("An existing private owner lost its initialized proof.");

        if (after is null)
        {
            if (await store
                    .DeleteAsync(proof, cancellationToken)
                    .ConfigureAwait(false)
                != 1)
            {
                throw Invalid("Retiring a private lifetime lost its protected proof owner.");
            }

            return;
        }

        await AdvanceAsync(store, proof, cancellationToken)
            .ConfigureAwait(false);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Compares canonical owner coordinates using captured before-keys and actual native equality.</summary>
    private static async ValueTask<bool> IdentityMovedAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow before,
        GraphRelationalMutationRow after,
        CancellationToken cancellationToken
    )
    {
        var source = before.Source;

        if (source.Kind is not (GraphSourceKind.Instance
            or GraphSourceKind.Node
            or GraphSourceKind.HostNode
            or GraphSourceKind.Edge))
        {
            return false;
        }

        for (var index = 0; index < 4; index++)
        {
            var key = index switch
            {
                0 => source.GraphKey,
                1 => source.Key,
                2 when source.Kind is GraphSourceKind.Edge && !store.Binding.Descriptor.IsMultigraph =>
                    source.SourceKey,
                3 when source.Kind is GraphSourceKind.Edge && !store.Binding.Descriptor.IsMultigraph =>
                    source.TargetKey,
                _ => null,
            };

            if (key is null)
            {
                continue;
            }

            if (!before.TryGetKey(key, out var original)
                || original is null)
            {
                throw Invalid("An existing owner's canonical before-identity was not captured before native effects.");
            }

            if (!await GraphRelationalMutationRows
                .KeyMatchesAsync(
                    store,
                    after,
                    key,
                    GraphKeyValue.FromTracked(before.Source, key, original),
                    cancellationToken)
                .ConfigureAwait(false))
            {
                return true;
            }
        }

        return source.Kind is GraphSourceKind.Edge
            && !store.Binding.Descriptor.IsMultigraph
            && source.EdgeKind is { } kind
            && !await store
                .MatchAsync(
                    after,
                    new Dictionary<IProperty, object?> { [kind.Metadata] = before.Value(kind.Metadata) },
                    cancellationToken)
                .ConfigureAwait(false);
    }
}
