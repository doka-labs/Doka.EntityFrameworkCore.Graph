namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalVersions
{
    /// <summary>Validates live proof owners and inverse private coverage without writing stamps.</summary>
    internal static ValueTask ValidateAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    ) => InspectAsync(store, message => throw Invalid(message), cancellationToken);

    /// <summary>Reports every inspected semantic violation without hiding later selected proof owners.</summary>
    internal static async ValueTask InspectAsync(
        GraphRelationalMutationStore store,
        Action<string> issue,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            await CheckAsync(operationCancellationToken =>
                        RequirePrivateInitializedAsync(store, null, operationCancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Keep ordered index access to inspect frozen source bindings in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < store.Binding.Descriptor.Sources.Count; index++)
        {
            var source = store.Binding.Descriptor.Sources[index];

            if (source.PrivateProofs is null
                && source.Roles.All(role =>
                    role.Kind is not (GraphRoleKind.Version or GraphRoleKind.Incarnation)))
            {
                continue;
            }

            await foreach (var row in store
                .ReadScanRowsAsync(source, store.GraphKey, null, cancellationToken)

                // WHY: ReadScanRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                using (row)
                {
                    // WHY: Keep ordered index access to inspect frozen source bindings in their existing order.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
                    {
                        var role = source.Roles[roleIndex];

                        if (role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation
                            && row.Value(
                                role.Properties.Single()
                                    .Metadata) is null)
                        {
                            issue("A configured Host version or incarnation is uninitialized.");
                        }
                    }

                    if (source.PrivateProofs is not null)
                    {
                        await CheckAsync(
                                operationCancellationToken =>
                                    RequirePrivateInitializedAsync(store, row, operationCancellationToken),
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            if (source.PrivateProofs is not null)
            {
                var binding = GraphPrivateProofSchema.Bind(store.Binding.Descriptor, source);
                var physical = GraphRelationalMutationPhysicalSources.Get(
                    store.Binding.Descriptor,
                    binding.Source.Metadata);

                var graphAddress = binding.Source.GraphKey is { } graphKey
                    ? await store
                        .BindKeyAsync(physical, graphKey, store.GraphKey, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw Invalid("A configured private proof graph address cannot represent its owner.")
                    : null;

                await foreach (var proof in store
                    .ReadScanRowsAsync(physical, store.GraphKey, graphAddress, cancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    using (proof)
                    {
                        await CheckAsync(
                                async operationCancellationToken =>
                                {
                                    RequireComponents(binding, proof);

                                    if (!await HasOwnerAsync(store, source, binding, proof, operationCancellationToken)
                                        .ConfigureAwait(false))
                                    {
                                        issue("A private proof has no actual live owner in its configured source.");
                                    }
                                },
                                cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }
        }

        return;

        async ValueTask CheckAsync(
            Func<CancellationToken, ValueTask> check,
            CancellationToken operationCancellationToken
        )
        {
            try
            {
                await check(operationCancellationToken)
                    .ConfigureAwait(false);
            }
            catch (GraphMutationRejectedException failure)
            {
                issue(failure.Message);
            }
        }
    }

    private static async ValueTask<bool> HasOwnerAsync(
        GraphRelationalMutationStore store,
        GraphSourceDescriptor source,
        GraphPrivateProofSchema.Binding binding,
        GraphRelationalMutationRow proof,
        CancellationToken cancellationToken
    )
    {
        GraphKeyDescriptor? key = null;
        object? value = null;
        IReadOnlyDictionary<IProperty, object?>? predicates = null;

        if (binding.OwnerCoordinates.Count != 0)
        {
            predicates = binding.OwnerCoordinates.ToDictionary(
                coordinate => coordinate.Owner,
                coordinate => proof.Value(coordinate.Stored));
        }
        else if (source.Key is { } named
            && binding.Source.Key is { } stored)
        {
            key = named;
            value = await store
                .ReadKeyAsync(proof, stored, cancellationToken)
                .ConfigureAwait(false);
        }
        else if (source.Kind is GraphSourceKind.Edge)
        {
            var from = await store
                .ReadKeyAsync(proof, binding.Source.SourceKey!, cancellationToken)
                .ConfigureAwait(false);

            var to = await store
                .ReadKeyAsync(proof, binding.Source.TargetKey!, cancellationToken)
                .ConfigureAwait(false);

            var kind = store.Binding.Descriptor.Kind is GraphKind.Undirected
                ? EdgeKind.Undirected
                : EdgeKind.Directed;

            if (binding.Source.EdgeKind is { } property)
            {
                var directed = await Match(EdgeKind.Directed, cancellationToken)
                    .ConfigureAwait(false);

                var undirected = await Match(EdgeKind.Undirected, cancellationToken)
                    .ConfigureAwait(false);

                if (directed == undirected)
                {
                    throw Invalid("A private simple-edge proof has no unique structural direction.");
                }

                kind = directed
                    ? EdgeKind.Directed
                    : EdgeKind.Undirected;

                ValueTask<bool> Match(
                    EdgeKind expected,
                    CancellationToken operationCancellationToken
                ) => store.MatchAsync(
                    proof,
                    new Dictionary<IProperty, object?>
                    {
                        [property.Metadata] = GraphRelationalOriginalIdentity.KindConstant(source, expected)
                            .Value,
                    },
                    operationCancellationToken);
            }

            predicates = await GraphRelationalMutationRows
                .StructureAsync(
                    store,
                    source,
                    store.GraphKey,
                    null,
                    from,
                    to,
                    kind,
                    cancellationToken)
                .ConfigureAwait(false);

            if (predicates is null)
            {
                return false;
            }
        }

        await foreach (var owner in store
            .ReadRowsAsync(
                source,
                store.GraphKey,
                key,
                value,
                predicates,
                cancellationToken,
                maximumRows: 1)

            // WHY: ReadRowsAsync already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken)
            .ConfigureAwait(false))
        {
            owner.Dispose();

            return true;
        }

        return false;
    }
}
