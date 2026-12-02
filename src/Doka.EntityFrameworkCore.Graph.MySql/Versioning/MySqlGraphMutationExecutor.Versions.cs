namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor : IGraphVersionExecutor
{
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
                _ => false,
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

        var support = MySqlGraphAdjacencyRebuild.InspectSupport<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            GraphMaintenanceOperation.Validate);

        return GraphQueryQualification.Combine(
            support,
            new GraphSupport(
                GraphSupportStatus.Conditional,
                [new GraphSupportRequirement("CurrentInitializedProofOwnerRequired")]));
    }

    public Task<GraphVersionState> ReadVersionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role,
        GraphSourceKey? key,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new VersionUnit<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            role,
            key,
            cancellationToken),
        cancellationToken);

    private sealed class VersionUnit<TGraphKey, TNodeKey, TEdgeKey>
        : MySqlGraphEdgeWriter.Unit<TGraphKey, GraphVersionState>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphSourceKey? _key;
        private readonly GraphVersionRole _role;

        internal VersionUnit(
            GraphMutationBinding<TGraphKey> binding,
            GraphVersionRole role,
            GraphSourceKey? key,
            CancellationToken cancellationToken
        ) : base(binding, cancellationToken)
        {
            _role = role;
            _key = key;
        }

        public override async ValueTask<GraphVersionState> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphWriteProtection.ProtectedRow? row;
            if (_role is GraphVersionRole.Edge)
            {
                var request = new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(
                    OperationBinding,
                    _key is GraphSourceKey<TEdgeKey> { Value: var edge }
                        ? edge
                        : throw new ArgumentException("The edge key has another type."),
                    default);

                Protection = SourceGuard is { } guard
                    ? await MySqlGraphWriteProtection
                        .LocalAsync(scope, request, guard, cancellationToken)
                        .ConfigureAwait(false)
                    : await MySqlGraphWriteProtection
                        .LocalAsync(scope, request, cancellationToken)
                        .ConfigureAwait(false);

                row = Protection.Originals.Count == 1
                    ? Protection.Originals[0]
                    : null;
            }
            else
            {
                Protection = await MySqlGraphWriteProtection
                    .HostAsync(
                        scope,
                        Binding,
                        OperationBinding.GraphInstance,
                        this,
                        SourceGuard,
                        cancellationToken)
                    .ConfigureAwait(false);

                row = _role is GraphVersionRole.Node
                    ? await Protection
                        .LifecycleNodeAsync(
                            _key ?? throw new ArgumentException("A node key is required."),
                            before: true,
                            cancellationToken)
                        .ConfigureAwait(false)
                    : await Protection
                        .VersionInstanceAsync(cancellationToken)
                        .ConfigureAwait(false);
            }

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    Protection,
                    OperationBinding,
                    _role,
                    _key,
                    cancellationToken)
                .ConfigureAwait(false);

            if (row is null
                && _role is GraphVersionRole.Edge or GraphVersionRole.Node)
            {
                throw new GraphReferenceException(
                    _role is GraphVersionRole.Edge
                        ? GraphReferenceRole.Edge
                        : GraphReferenceRole.Node,
                    "The required version owner is absent from the protected graph population.");
            }

            var result = await MySqlGraphVersions
                .CaptureAsync(Protection, _role, row, cancellationToken)
                .ConfigureAwait(false);

            SealSourceBefore();
            await VerifyProofsAsync(null, cancellationToken)
                .ConfigureAwait(false);

            return result;
        }
    }
}
