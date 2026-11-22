namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor : IGraphVersionExecutor,
    IGraphPrivateProofInitializationExecutor
{
    public GraphSupport InspectPrivateProofInitializationSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();

        return new GraphSupport(
            GraphSupportStatus.Conditional,
            [new GraphSupportRequirement("CompleteProtectedPrivateProofClosureRequired")]);
    }

    public Task<GraphPrivateProofInitializationReceipt<TGraphKey>> InitializePrivateProofsAsync<TGraphKey, TNodeKey,
        TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => RunAsync(
        binding,
        async (store, callbackCancellationToken) =>
        {
            long initialized = 0;
            long existing = 0;

            if (binding.Descriptor.PrivateInstanceProofs is not null)
            {
                Count(
                    await GraphRelationalVersions
                        .InitializeAsync(store, null, callbackCancellationToken)
                        .ConfigureAwait(false));
            }

            // WHY: Keep ordered index access to initialize private proofs in their frozen source order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < binding.Descriptor.Sources.Count; index++)
            {
                var source = binding.Descriptor.Sources[index];

                if (source.PrivateProofs is null)
                {
                    continue;
                }

                await foreach (var row in store
                    .ReadScanRowsAsync(source, store.GraphKey, null, callbackCancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(callbackCancellationToken)
                    .ConfigureAwait(false))
                {
                    using (row)
                    {
                        Count(
                            await GraphRelationalVersions
                                .InitializeAsync(store, row, callbackCancellationToken)
                                .ConfigureAwait(false));
                    }
                }
            }

            return new GraphPrivateProofInitializationReceipt<TGraphKey>(binding.Graph, initialized, existing);

            void Count(
                bool added
            )
            {
                if (added)
                {
                    initialized = checked(initialized + 1);
                }
                else
                {
                    existing = checked(existing + 1);
                }
            }
        },
        cancellationToken);

    public GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey> BindVersionIdentity<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => GraphMutationVersionIdentity.Bind<TGraphKey, TNodeKey, TEdgeKey>(binding, state);

    public GraphSupport InspectVersionSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();
        var candidates = binding
            .Descriptor
            .Sources
            .Where(source => role switch
            {
                GraphVersionRole.Edge => source.Kind is GraphSourceKind.Edge,
                GraphVersionRole.Node => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode,
                GraphVersionRole.Instance => source.Kind is GraphSourceKind.Instance,
                _ => throw new ArgumentOutOfRangeException(nameof(role)),
            })
            .ToArray();

        var global = role is GraphVersionRole.Instance
            ? binding.Descriptor.PrivateInstanceProofs
            : null;

        var complete = candidates.Any(source =>
                (source.Roles.Any(value => value.Kind is GraphRoleKind.Version)
                    || source.PrivateProofs?.Version is true
                    || global?.Version is true)
                && (source.Roles.Any(value => value.Kind is GraphRoleKind.Incarnation)
                    || source.PrivateProofs?.Incarnation is true
                    || global?.Incarnation is true))
            || (candidates.Length == 0 && global is { Version: true, Incarnation: true });

        if (!complete)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("CompleteVersionAndIncarnationOwnersRequired")]);
        }

        if (role is not GraphVersionRole.Instance
            && binding.Descriptor.FixedInstanceKey is null
            && binding.Descriptor.PrivateInstanceProofs?.Incarnation is not true
            && binding.Descriptor.Sources.All(source => !(source.Kind is GraphSourceKind.Instance
                && (source.PrivateProofs?.Incarnation is true
                    || source.Roles.Any(value => value.Kind is GraphRoleKind.Incarnation)))))
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("AuthoritativeInstanceIncarnationRequired")]);
        }

        return new GraphSupport(
            GraphSupportStatus.Conditional,
            [new GraphSupportRequirement("CurrentProtectedInitializedProofOwnerRequired")]);
    }

    public Task<GraphVersionState> ReadVersionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role,
        object? key,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => RunAsync(
        binding,
        async (store, callbackCancellationToken) =>
        {
            await store
                .RequireVersionsAsync(binding.VersionPreconditions, role, key, callbackCancellationToken)
                .ConfigureAwait(false);

            return await GraphRelationalVersions
                .CaptureAsync(store, role, key, callbackCancellationToken)
                .ConfigureAwait(false);
        },
        cancellationToken);
}
