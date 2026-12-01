namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one projection for both old/current domains and its complete finite write footprint.</summary>
internal sealed class GraphHostReadDependencyDescriptor
{
    internal GraphHostReadDependencyDescriptor(
        IEntityType metadata,
        GraphKeyDescriptor domainKey,
        IReadOnlyList<GraphPropertyDescriptor> physicalLocator,
        IReadOnlyList<GraphPropertyDescriptor> writeProperties
    )
    {
        Metadata = metadata;
        DomainKey = domainKey;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        PhysicalLocator = Array.AsReadOnly(physicalLocator.ToArray());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        WriteProperties = Array.AsReadOnly(writeProperties.ToArray());
    }

    internal IEntityType Metadata { get; }
    internal GraphKeyDescriptor DomainKey { get; }

    /// <summary>Gets the complete actual physical writer address, independently of canonical domain identity.</summary>
    internal IReadOnlyList<GraphPropertyDescriptor> PhysicalLocator { get; }

    /// <summary>Gets the conservative mapped write footprint; source predicates are not parsed to shrink it.</summary>
    internal IReadOnlyList<GraphPropertyDescriptor> WriteProperties { get; }

    internal GraphHostReadDependencyDescriptor Rebind(
        IModel model
    ) => new(
        model.FindEntityType(Metadata.Name)
        ?? throw new GraphMappingException(
            GraphMappingFailureReason.InvalidManifest,
            "A declared host-read dependency root is missing."),
        DomainKey.Rebind(model),
        PhysicalLocator
            .Select(property => property.Rebind(model))
            .ToArray(),
        WriteProperties
            .Select(property => property.Rebind(model))
            .ToArray());
}
