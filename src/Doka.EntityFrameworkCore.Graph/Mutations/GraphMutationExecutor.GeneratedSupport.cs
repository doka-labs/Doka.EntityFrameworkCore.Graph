namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphMutationExecutor
{
    internal static GraphSupport InspectGenerated<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        string? dataName = null,
        Type? dataType = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var ordinary = Inspect<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            GraphEdgeMutationOperation.Ensure,
            dataName,
            dataType);

        var sources = binding.Descriptor.Sources.Where(source => source.Kind is GraphSourceKind.Edge
            && (dataName is null
                || source.Roles.Any(role => role.Kind is GraphRoleKind.DataAssignment
                    && role.Name == dataName
                    && role.ValueType == dataType)));

        var producer = sources.Any(source => source.Key is { } key
            && key.Properties.Any(property => source.CreationProperties.Any(creation =>
                ReferenceEquals(creation.Property.Metadata, property.Metadata)
                && creation.NativeCreation is { HasServerDefault: true }
                    or { IsComputed: true }
                    or { IsServerIdentity: true })));

        if (!binding.Descriptor.IsMultigraph
            || !producer)
        {
            return GraphQueryQualification.Combine(
                ordinary,
                new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MappedIndependentNativeEdgeProducerRequired")]));
        }

        return GraphQueryQualification.Combine(
            ordinary,
            new GraphSupport(
                GraphSupportStatus.Conditional,
                [new GraphSupportRequirement("QualifiedNativeGeneratedOutputTransportRequired")]));
    }
}
