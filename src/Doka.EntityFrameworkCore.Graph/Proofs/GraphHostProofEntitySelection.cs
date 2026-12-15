namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns an immutable entry footprint without an entry, context, connection or execution permit.</summary>
internal sealed class GraphHostProofEntitySelection
{
    internal GraphHostProofEntitySelection(
        IEntityType metadata,
        IReadOnlyList<GraphModelDescriptor> definitions,
        IReadOnlyList<GraphHostProofPropertySelection> properties,
        IReadOnlyList<GraphHostReadDomainBinding>? domainBindings = null,
        IReadOnlyList<GraphHostAdjacencyBinding>? adjacencyBindings = null
    )
    {
        Metadata = metadata;
        Definitions = definitions;
        Properties = properties;

        // WHY: Every tracked entry of this type has the same frozen property order.
        // Share only model metadata. Values and write masks still belong to each entry.
        var coordinates = new IProperty[properties.Count];

        for (var index = 0; index < coordinates.Length; index++)
        {
            coordinates[index] = properties[index].Metadata;
        }

        Coordinates = Array.AsReadOnly(coordinates);
        DomainBindings = domainBindings ?? Array.Empty<GraphHostReadDomainBinding>();
        AdjacencyBindings = adjacencyBindings ?? Array.Empty<GraphHostAdjacencyBinding>();
        GeneratedOutputs = Array.AsReadOnly(
            properties
                .Where(property => property.OutputRoles is not GraphHostProofAddressRole.None)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }

    /// <summary>Gets the exact actual entry metadata, including a selected shared-row alias.</summary>
    internal IEntityType Metadata { get; }

    /// <summary>Gets only selected definitions affected by this finite entity footprint.</summary>
    internal IReadOnlyList<GraphModelDescriptor> Definitions { get; }

    /// <summary>Gets the actual selected properties and their immutable capture metadata.</summary>
    internal IReadOnlyList<GraphHostProofPropertySelection> Properties { get; }

    /// <summary>Gets the ordered property identities shared by this selection's snapshots.</summary>
    internal IReadOnlyList<IProperty> Coordinates { get; }

    /// <summary>Gets only indispensable potentially generated or propagated output addresses.</summary>
    internal IReadOnlyList<GraphHostProofPropertySelection> GeneratedOutputs { get; }

    /// <summary>Gets finite declared dependency links for both original and current domain capture.</summary>
    internal IReadOnlyList<GraphHostReadDomainBinding> DomainBindings { get; }

    /// <summary>Gets actual source selections requiring atomically maintained adjacency.</summary>
    internal IReadOnlyList<GraphHostAdjacencyBinding> AdjacencyBindings { get; }
}
