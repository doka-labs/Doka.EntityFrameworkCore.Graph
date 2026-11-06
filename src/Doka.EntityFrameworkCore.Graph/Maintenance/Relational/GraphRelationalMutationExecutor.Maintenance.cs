namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalMutationExecutor : IGraphAdjacencyMaintenanceExecutor
{
    /// <inheritdoc />
    public GraphSupport InspectMaintenanceSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphMaintenanceOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();
        var requirements = new List<GraphSupportRequirement>();

        if (binding.Restricted)
        {
            requirements.Add(new GraphSupportRequirement("UnrestrictedMaintenanceScopeRequired"));
        }

        if (!binding.ExplicitStructural
            && binding.Descriptor.TimePolicy is not null)
        {
            requirements.Add(new GraphSupportRequirement("ExplicitStructuralViewRequired"));
        }

        if (binding.Descriptor.GraphKeyType != typeof(TGraphKey)
            || binding.Descriptor.NodeKeyType != typeof(TNodeKey)
            || binding.Descriptor.EdgeKeyType != typeof(TEdgeKey))
        {
            requirements.Add(new GraphSupportRequirement("MaintenanceKeyTypesRequired"));
        }

        if (operation is GraphMaintenanceOperation.PlanOnlineRebuild
            && binding.Descriptor.Adjacency?.Declaration.OnlineRebuild is not true)
        {
            requirements.Add(new GraphSupportRequirement("ExplicitOnlineRebuildMappingRequired"));
        }

        return requirements.Count == 0
            ? new GraphSupport(
                GraphSupportStatus.Conditional,
                [new GraphSupportRequirement("CompatibleProtectedNativeHostMutationTransactionRequired")])
            : new GraphSupport(GraphSupportStatus.Unsupported, requirements);
    }

    /// <inheritdoc />
    public Task<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ValidateAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphValidationOptions options,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        RunAsync(
            binding,
            (store, token) => GraphRelationalMaintenance.InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
                store,
                binding,
                options,
                token),
            cancellationToken);

    /// <inheritdoc />
    public Task<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PlanRebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphRebuildMode mode,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        RunAsync(
            binding,
            (store, token) => GraphRelationalMaintenance.PreviewAsync<TGraphKey, TNodeKey, TEdgeKey>(
                store,
                binding,
                mode,
                token),
            cancellationToken);

    /// <inheritdoc />
    public Task<GraphRebuildReceipt<TGraphKey>> RebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull =>
        RunAsync(
            binding,
            async (store, token) =>
            {
                var descriptor = binding.Descriptor;

                if (descriptor.Adjacency is null)
                {
                    return new GraphRebuildReceipt<TGraphKey>(binding.Graph, GraphRebuildMode.WritePaused, []);
                }

                var before = await GraphRelationalMaintenance
                    .InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
                        store,
                        binding,
                        new GraphValidationOptions
                        {
                            Areas = GraphValidationAreas.Structure,
                        },
                        token)
                    .ConfigureAwait(false);

                if (!before.IsValid)
                {
                    throw GraphRelationalAdjacencyState.Invalid(
                        "Authoritative graph findings prevent rebuilding its configured derived structures.");
                }

                _ = await GraphRelationalAdjacencyState
                    .RebuildAsync(store, token)
                    .ConfigureAwait(false);

                Changed();

                return new GraphRebuildReceipt<TGraphKey>(
                    binding.Graph,
                    GraphRebuildMode.WritePaused,
                    [new GraphDerivedStructure(descriptor.Identity)]);
            },
            cancellationToken);
}
