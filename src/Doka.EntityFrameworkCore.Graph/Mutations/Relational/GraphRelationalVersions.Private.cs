namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares optimistic proof ownership and native comparisons across relational providers.</summary>
internal static partial class GraphRelationalVersions
{
    internal static async ValueTask<GraphRelationalMutationRow?> PrivateAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? owner,
        CancellationToken token
    )
    {
        var binding = GraphPrivateProofSchema.Bind(store.Binding.Descriptor, owner?.Source);
        var address = await AddressAsync(store, binding, owner, token)
            .ConfigureAwait(false);

        var source = GraphRelationalMutationPhysicalSources.Get(store.Binding.Descriptor, binding.Source.Metadata);
        GraphRelationalMutationRow? selected = null;

        try
        {
            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    store.GraphKey,
                    null,
                    null,
                    address,
                    token,
                    maximumRows: 2)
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

    internal static async ValueTask<bool> InitializeAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? owner,
        CancellationToken token
    )
    {
        var binding = GraphPrivateProofSchema.Bind(store.Binding.Descriptor, owner?.Source);
        using var existing = await PrivateAsync(store, owner, token)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            RequireComponents(binding, existing);

            return false;
        }

        var address = await AddressAsync(store, binding, owner, token)
            .ConfigureAwait(false);

        var values = new Dictionary<IProperty, object?>(address);

        for (var index = 0; index < binding.Components.Count; index++)
        {
            values.Add(binding.Components[index], Guid.NewGuid());
        }

        var source = GraphRelationalMutationPhysicalSources.Get(store.Binding.Descriptor, binding.Source.Metadata);
        _ = await store
            .InsertAsync(source, values, binding.Address, token)
            .ConfigureAwait(false);

        using var inserted = await PrivateAsync(store, owner, token)
                .ConfigureAwait(false)
            ?? throw Invalid("The actual private proof insertion produced no owner.");

        if (!await store
            .MatchAsync(inserted, values, token)
            .ConfigureAwait(false))
        {
            throw Invalid("The inserted private proof differs from the actual supplied stamps.");
        }

        return true;
    }

    internal static async ValueTask RequirePrivateInitializedAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? owner,
        CancellationToken token
    )
    {
        var binding = GraphPrivateProofSchema.Bind(store.Binding.Descriptor, owner?.Source);
        using var existing = await PrivateAsync(store, owner, token)
                .ConfigureAwait(false)
            ?? throw Invalid("Initialize the complete existing private proof state before ordinary operations.");

        RequireComponents(binding, existing);
    }

    /// <summary>Retires the actual private FK owner before deleting its protected authoritative principal.</summary>
    internal static async ValueTask PrepareDeleteAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow owner,
        CancellationToken token
    )
    {
        if (owner.Source.PrivateProofs is null
            || owner.PrivateRetired)
        {
            return;
        }

        await GraphRelationalMutationRows
            .CaptureKeysAsync(store, owner, token)
            .ConfigureAwait(false);

        using var proof = await PrivateAsync(store, owner, token)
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
                .DeleteAsync(proof, token)
                .ConfigureAwait(false)
            != 1)
        {
            throw Invalid("Private lifetime retirement lost its actual protected native owner.");
        }

        using var remaining = await PrivateAsync(store, owner, token)
            .ConfigureAwait(false);

        if (remaining is not null)
        {
            throw Invalid("The private lifetime owner remained after its explicit retirement.");
        }

        owner.MarkPrivateRetired();
        GraphRelationalMutationState.RecordPrivateRetirement(store, owner);
    }

    internal static async ValueTask FinishOwnerAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken token
    )
    {
        if (before is not null
            && after is not null)
        {
            var version = before
                .Source
                .Roles
                .SingleOrDefault(role => role.Kind is GraphRoleKind.Version)
                ?.Properties
                .Single()
                .Metadata;

            var incarnation = before
                .Source
                .Roles
                .SingleOrDefault(role => role.Kind is GraphRoleKind.Incarnation)
                ?.Properties
                .Single()
                .Metadata;

            if (version is not null
                && await store
                    .MatchAsync(
                        after,
                        new Dictionary<IProperty, object?> { [version] = before.Value(version) },
                        token)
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
                        token)
                    .ConfigureAwait(false))
            {
                throw Invalid("An ordinary data mutation changed its surviving owner's stable incarnation.");
            }
        }

        if (before is not null
            && after is not null
            && before.Source.PrivateProofs is not null
            && await IdentityMovedAsync(store, before, after, token)
                .ConfigureAwait(false))
        {
            // WHY: A changed canonical owner address withdraws one logical lifetime and admits another.
            // Its old proof must not remain orphaned or be reused at the new identity.
            if (!before.PrivateRetired)
            {
                using var oldProof = await PrivateAsync(store, before, token)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A moved logical owner lost its original initialized private proof.");

                if (await store
                        .DeleteAsync(oldProof, token)
                        .ConfigureAwait(false)
                    != 1)
                {
                    throw Invalid("A moved logical owner lost its protected old private address.");
                }
            }

            if (!await InitializeAsync(store, after, token)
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
                if (!await InitializeAsync(store, null, token)
                    .ConfigureAwait(false))
                {
                    throw Invalid("A new graph instance cannot inherit an earlier lifetime's private proof.");
                }
            }
            else if (after is null)
            {
                await RetireInstanceAsync(store, token)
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
            if (!await InitializeAsync(store, after, token)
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

        using var proof = await PrivateAsync(store, before, token)
                .ConfigureAwait(false)
            ?? throw Invalid("An existing private owner lost its initialized proof.");

        if (after is null)
        {
            if (await store
                    .DeleteAsync(proof, token)
                    .ConfigureAwait(false)
                != 1)
            {
                throw Invalid("Retiring a private lifetime lost its protected proof owner.");
            }

            return;
        }

        await AdvanceAsync(store, proof, token)
            .ConfigureAwait(false);
    }

    /// <summary>Compares canonical owner coordinates using captured before-keys and actual native equality.</summary>
    private static async ValueTask<bool> IdentityMovedAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow before,
        GraphRelationalMutationRow after,
        CancellationToken token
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
                .KeyMatchesAsync(store, after, key, original, token)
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
                    token)
                .ConfigureAwait(false);
    }

    internal static async ValueTask AdvanceInstanceAsync(
        GraphRelationalMutationStore store,
        CancellationToken token
    )
    {
        if (store.Binding.Descriptor.PrivateInstanceProofs is null
            && !store.Binding.Descriptor.Sources.Any(source => source.Kind is GraphSourceKind.Instance
                && source.PrivateProofs is not null))
        {
            return;
        }

        if (store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            using var proof = await PrivateAsync(store, null, token)
                .ConfigureAwait(false);

            if (proof is null)
            {
                using var current = await InstanceAsync(store, token)
                    .ConfigureAwait(false);

                if (current is not null
                    || !store.Binding.Descriptor.Sources.Any(source =>
                        source.Kind is GraphSourceKind.Instance))
                {
                    throw Invalid("An ordinary mutation cannot initialize a missing private instance proof.");
                }
            }
            else
            {
                await AdvanceAsync(store, proof, token)
                    .ConfigureAwait(false);
            }
        }

        using var instance = await InstanceAsync(store, token)
            .ConfigureAwait(false);

        if (instance?.Source.PrivateProofs is not null)
        {
            using var proof = await PrivateAsync(store, instance, token)
                    .ConfigureAwait(false)
                ?? throw Invalid("An existing instance lost its private proof owner.");

            await AdvanceAsync(store, proof, token)
                .ConfigureAwait(false);
        }
    }

    internal static async ValueTask RetireInstanceAsync(
        GraphRelationalMutationStore store,
        CancellationToken token
    )
    {
        if (store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            using var proof = await PrivateAsync(store, null, token)
                .ConfigureAwait(false);

            if (proof is not null
                && await store
                    .DeleteAsync(proof, token)
                    .ConfigureAwait(false)
                != 1)
            {
                throw Invalid("Ending the instance lost its protected private proof owner.");
            }
        }
    }

    private static async ValueTask AdvanceAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow proof,
        CancellationToken token
    )
    {
        var version = proof.Source.Metadata.FindProperty("PrivateVersion");

        if (version is null)
        {
            return;
        }

        var values = new Dictionary<IProperty, object?> { [version] = Guid.NewGuid() };

        if (await store
                .UpdateAsync(proof, values, token)
                .ConfigureAwait(false)
            != 1
            || !await store
                .MatchAsync(proof, values, token)
                .ConfigureAwait(false))
        {
            throw Invalid("The private version update did not produce its actual requested successor.");
        }
    }

    private static void RequireComponents(
        GraphPrivateProofSchema.Binding binding,
        GraphRelationalMutationRow row
    )
    {
        for (var index = 0; index < binding.Components.Count; index++)
        {
            if (row.Value(binding.Components[index]) is not Guid)
            {
                throw Invalid("A configured private proof component is uninitialized.");
            }
        }
    }

    private static async ValueTask<Dictionary<IProperty, object?>> AddressAsync(
        GraphRelationalMutationStore store,
        GraphPrivateProofSchema.Binding binding,
        GraphRelationalMutationRow? owner,
        CancellationToken token
    )
    {
        var address = new Dictionary<IProperty, object?>(binding.Address.Count);

        for (var index = 0; index < binding.Origins.Count; index++)
        {
            var coordinate = binding.Origins[index];
            var origin = coordinate.Uses[0];
            object? value;

            switch (origin)
            {
                case GraphPrivateProofSchema.GraphOrigin graph:
                    var graphValue = owner?.Source.GraphKey is { } actual
                        ? await store
                            .ReadKeyAsync(owner, actual, token)
                            .ConfigureAwait(false)
                        : store.GraphKey;

                    value = graph.Key is null
                        ? graphValue
                        : GraphRelationalProjection
                            .Split(graph.Key, graphValue)[graph.Component!.Index];

                    break;
                case GraphPrivateProofSchema.LiteralOrigin literal:
                    value = literal.Literal.Value;

                    break;
                case GraphPrivateProofSchema.OwnerPropertyOrigin property:
                    value = owner?.Value(property.Property)
                        ?? throw Invalid("A private owner coordinate has no actual protected source value.");

                    break;
                case GraphPrivateProofSchema.ForeignKeyOrigin foreign:
                    value = owner?.Value(foreign.Dependent)
                        ?? throw Invalid("A private endpoint coordinate has no actual foreign-key witness.");

                    break;
                case GraphPrivateProofSchema.EndpointOrigin endpoint:
                    var canonical = await store
                        .ReadKeyAsync(
                            owner
                            ?? throw Invalid("A private endpoint coordinate has no protected owner."),
                            endpoint.Key,
                            token)
                        .ConfigureAwait(false);

                    value = GraphRelationalProjection
                        .Split(endpoint.Key, canonical)[endpoint.Component.Index];

                    break;
                case GraphPrivateProofSchema.EdgeKindOrigin kind:
                    value = owner?.Value(kind.Property)
                        ?? throw Invalid("A private edge-kind coordinate has no actual owner.");

                    break;
                default:
                    throw Invalid("A private address has an unknown configured coordinate origin.");
            }

            address.Add(coordinate.Stored, value);
        }

        return address;
    }

    internal static async ValueTask<GraphRelationalMutationRow?> InstanceAsync(
        GraphRelationalMutationStore store,
        CancellationToken token
    )
    {
        for (var index = 0; index < store.Binding.Descriptor.Sources.Count; index++)
        {
            var source = store.Binding.Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Instance)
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
                    token,
                    maximumRows: 1)
                .ConfigureAwait(false))
            {
                return row;
            }
        }

        return null;
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) =>
        new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
