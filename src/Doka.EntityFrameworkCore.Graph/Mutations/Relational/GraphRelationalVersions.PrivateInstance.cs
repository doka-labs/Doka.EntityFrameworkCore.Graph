namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalVersions
{
    internal static async Task AdvanceInstanceAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.PrivateInstanceProofs is null
            && store.Binding.Descriptor.Sources.All(source => !(source.Kind is GraphSourceKind.Instance
                && source.PrivateProofs is not null)))
        {
            return;
        }

        if (store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            using var proof = await PrivateAsync(store, null, cancellationToken)
                .ConfigureAwait(false);

            if (proof is null)
            {
                using var current = await InstanceAsync(store, cancellationToken)
                    .ConfigureAwait(false);

                if (current is not null
                    || store.Binding.Descriptor.Sources.All(source =>
                        source.Kind is not GraphSourceKind.Instance))
                {
                    throw Invalid("An ordinary mutation cannot initialize a missing private instance proof.");
                }
            }
            else
            {
                await AdvanceAsync(store, proof, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        using var instance = await InstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);

        if (instance?.Source.PrivateProofs is not null)
        {
            using var proof = await PrivateAsync(store, instance, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw Invalid("An existing instance lost its private proof owner.");

            await AdvanceAsync(store, proof, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    internal static async Task RetireInstanceAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            using var proof = await PrivateAsync(store, null, cancellationToken)
                .ConfigureAwait(false);

            if (proof is not null
                && await store
                    .DeleteAsync(proof, cancellationToken)
                    .ConfigureAwait(false)
                != 1)
            {
                throw Invalid("Ending the instance lost its protected private proof owner.");
            }
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static async Task AdvanceAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow proof,
        CancellationToken cancellationToken
    )
    {
        var version = proof.Source.Metadata.FindProperty("PrivateVersion");

        if (version is null)
        {
            return;
        }

        var values = new Dictionary<IProperty, object?> { [version] = Guid.NewGuid() };

        if (await store
                .UpdateAsync(proof, values, cancellationToken)
                .ConfigureAwait(false)
            != 1
            || !await store
                .MatchAsync(proof, values, cancellationToken)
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
        // WHY: Keep ordered index access to stop at the first private proof coordinate lacking an initialized GUID.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < binding.Components.Count; index++)
        {
            if (row.Value(binding.Components[index]) is not Guid)
            {
                throw Invalid("A configured private proof component is uninitialized.");
            }
        }
    }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    private static async ValueTask<Dictionary<IProperty, object?>> AddressAsync(
        GraphRelationalMutationStore store,
        GraphPrivateProofSchema.Binding binding,
        GraphRelationalMutationRow? owner,
        CancellationToken cancellationToken
    )
    {
        var address = new Dictionary<IProperty, object?>(binding.Address.Count);

        // WHY: Keep ordered index access to bind private address origins in their stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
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
                            .ReadGraphKeyAsync(owner, actual, cancellationToken)
                            .ConfigureAwait(false)
                        : store.GraphKey;

                    value = graph.Key is null
                        ? graphValue.UntypedValue
                        : graphValue
                            .Split(graph.Key)[graph.Component!.Index];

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
                            cancellationToken)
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
        CancellationToken cancellationToken
    )
    {
        // WHY: Keep ordered index access to resolve configured instance proofs in their frozen source order.
        // ReSharper disable once ForCanBeConvertedToForeach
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
                return row;
            }
        }

        return null;
    }
}
