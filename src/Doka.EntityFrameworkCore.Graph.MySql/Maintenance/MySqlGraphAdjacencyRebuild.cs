namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Coordinates protected derived inspection, preview and rebuild through the shared native boundary.</summary>
internal static partial class MySqlGraphAdjacencyRebuild
{
    internal const GraphValidationAreas RebuildAreas = GraphValidationAreas.Structure
        | GraphValidationAreas.ConfiguredDerivedStructures;

    internal static GraphSupport InspectSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphMaintenanceOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();
        List<GraphSupportRequirement> requirements = [];

        if (binding.Restricted)
        {
            requirements.Add(new GraphSupportRequirement("UnrestrictedMaintenanceScopeRequired"));
        }

        if (binding is { ExplicitStructural: false, Descriptor.TimePolicy: not null })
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
            requirements.Add(new GraphSupportRequirement("QualifiedOnlineRebuildProtocolRequired"));
        }

        // WHY: InspectSupport appends binding.Descriptor.Sources entries directly in their existing traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < binding.Descriptor.Sources.Count; index++)
        {
            var source = binding.Descriptor.Sources[index];

            if (source.Kind is GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge)
            {
                try
                {
                    _ = MySqlGraphWriterSourceQuery.InspectShape(binding.HostBinding, source);
                }
                catch (GraphQueryException failure) when (failure.Reason is
                    GraphQueryFailureReason.UnsupportedCombination or GraphQueryFailureReason.QualificationUndetermined)
                {
                    requirements.Add(new GraphSupportRequirement("QualifiedMaintenanceSourceBasisRequired"));

                    break;
                }
            }
        }

        return requirements.Count == 0
            ? new GraphSupport(
                GraphSupportStatus.Conditional,
                [new GraphSupportRequirement("CompatibleProtectedHostTransactionRequired")])
            : new GraphSupport(GraphSupportStatus.Unsupported, requirements);
    }

    internal static Task<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ValidateAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphValidationOptions options,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new ValidationUnit<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            options,
            cancellationToken),
        cancellationToken);

    internal static Task<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PlanRebuildAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphRebuildMode mode,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new PreviewUnit<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            mode,
            cancellationToken),
        cancellationToken);

    internal static Task<GraphRebuildReceipt<TGraphKey>> RebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new RebuildUnit<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            cancellationToken),
        cancellationToken);

    private static GraphDerivedStructure[] Targets(
        GraphModelDescriptor descriptor
    ) => descriptor.Adjacency is null
        ? []
        : [new GraphDerivedStructure("Adjacency")];

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
