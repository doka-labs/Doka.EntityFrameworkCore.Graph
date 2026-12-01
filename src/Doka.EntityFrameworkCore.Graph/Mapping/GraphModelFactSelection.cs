namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects mapped properties consumed by graph roles and storage qualification.</summary>
internal static partial class GraphModelFactSelection
{
    private static readonly PresenceCondition s_emptyPresence = new([], []);

    internal static IReadOnlyList<IReadOnlyProperty> SelectedProperties(
        GraphBoundDefinition definition
    )
    {
        var properties = new HashSet<IReadOnlyProperty>();

        // WHY: Keep ordered index access to collect the frozen source footprint in its existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            var source = definition.Sources[sourceIndex];
            AddSourceProperties(
                properties,
                source.EntityType,
                new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey }
                    .Concat(source.Roles.Select(role => role.KeyBinding))
                    .OfType<GraphBoundKey>()
                    .Select(key => new ConsumedKey(
                        key.Properties,
                        key.DependentForeignKey ?? [],
                        key.PrincipalKey ?? [],
                        key.CanonicalPrincipalKey ?? [])),
                source.Order.Select(order => order.Property),
                source.Roles.SelectMany(role => role.Properties),
                source.EdgeKind,
                source
                    .Roles
                    .Select(role => role.Navigation)
                    .OfType<IReadOnlyNavigation>());

            if (source.PrivateProofs is not null)
            {
                AddProof(
                    properties,
                    source.EntityType.Model,
                    GraphConstraintReconciler.ProofEntityName(definition.Identity, source.Path));
            }
        }

        if (definition.PrivateInstanceProofs is not null
            && (definition.Sources.Count == 0
                ? null
                : definition.Sources[0].EntityType.Model) is { } model)
        {
            AddProof(properties, model, GraphConstraintReconciler.ProofEntityName(definition.Identity, null));
        }

        if (definition.Adjacency is { } adjacency)
        {
            properties.UnionWith(adjacency.Tables.Values.SelectMany(entity => entity.GetProperties()));
            properties.UnionWith(adjacency.Originals.SelectMany(original => original.Principal));
            properties.UnionWith(adjacency.Endpoints.SelectMany(endpoint => endpoint.Principal));
        }

        AddDependencyProperties(properties, definition);

        properties.UnionWith(
            GraphWorksetDescriptor
                .InstalledObservedEntitiesFor(definition)
                .Concat(GraphWorksetDescriptor.InstalledResultStorageEntitiesFor(definition))
                .Concat(GraphWorksetDescriptor.NodeStorageEntitiesFor(definition))
                .SelectMany(entity => entity.GetProperties()));

        AddNodeIndexProperties(properties, definition);

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return Array.AsReadOnly(properties.ToArray());
    }

    private static void AddDependencyProperties(
        HashSet<IReadOnlyProperty> properties,
        GraphBoundDefinition definition
    )
    {
        foreach (var dependency in definition.HostReadProofs.SelectMany(proof => proof.Dependencies))
        {
            // WHY: A finite dependency declaration covers all mapped writes, not guessed predicate columns.
            properties.UnionWith(dependency.EntityType.GetProperties());
            properties.UnionWith(PhysicalLocator(dependency.EntityType));
            properties.UnionWith(dependency.DomainKey.Properties);
            properties.UnionWith(
                dependency
                    .EntityType
                    .GetForeignKeys()
                    .SelectMany(key => key.Properties));

            properties.UnionWith(
                dependency
                    .EntityType
                    .GetForeignKeys()
                    .SelectMany(key => key.PrincipalKey.Properties));
        }
    }

    private static void AddNodeIndexProperties(
        HashSet<IReadOnlyProperty> properties,
        GraphBoundDefinition definition
    )
    {
        foreach (var index in definition.NodeIndexes)
        {
            foreach (var source in index.Sources)
            {
                properties.UnionWith(source.Properties);
            }

            if (index.Tables is { } tables)
            {
                var indexModel = definition.Sources[0].EntityType.Model;
                properties.UnionWith(
                    new[] { tables.HeaderEntityName, tables.GenerationEntityName, tables.NodeEntityName }
                        .SelectMany(name => indexModel.FindEntityType(name)!.GetProperties()));
            }
            else if (index.RevisionOwner is { } owner)
            {
                properties.UnionWith(
                    definition
                        .Sources[0]
                        .EntityType
                        .Model
                        .FindEntityType(owner.EntityName)!
                        .GetProperties());
            }
        }
    }

    internal static IReadOnlyList<IReadOnlyProperty> SelectedProperties(
        GraphModelDescriptor descriptor
    )
    {
        var properties = new HashSet<IReadOnlyProperty>();

        // WHY: Keep ordered index access to collect the frozen source footprint in its existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < descriptor.Sources.Count; sourceIndex++)
        {
            var source = descriptor.Sources[sourceIndex];
            properties.UnionWith(SelectedProperties(source));

            if (source.PrivateProofs is not null)
            {
                AddProof(
                    properties,
                    source.Metadata.Model,
                    GraphConstraintReconciler.ProofEntityName(descriptor.Identity, source.Path));
            }
        }

        if (descriptor.PrivateInstanceProofs is not null
            && (descriptor.Sources.Count == 0
                ? null
                : descriptor.Sources[0].Metadata.Model) is { } model)
        {
            AddProof(properties, model, GraphConstraintReconciler.ProofEntityName(descriptor.Identity, null));
        }

        if (descriptor.Adjacency is { } adjacency)
        {
            var adjacencyModel = descriptor.Sources[0].Metadata.Model;
            properties.UnionWith(
                adjacency.Tables.SelectMany(table =>
                    adjacencyModel.FindEntityType(table.EntityName)!.GetProperties()));

            properties.UnionWith(
                adjacency
                    .Originals
                    .SelectMany(original => original.ScopedPrincipalTuple)
                    .Select(property => property.Metadata));

            properties.UnionWith(
                adjacency
                    .Endpoints
                    .SelectMany(endpoint => endpoint.PrincipalTuple)
                    .Select(property => property.Metadata));
        }

        foreach (var dependency in descriptor.HostReadProofs.SelectMany(proof => proof.Dependencies))
        {
            properties.UnionWith(dependency.WriteProperties.Select(property => property.Metadata));
            properties.UnionWith(dependency.PhysicalLocator.Select(property => property.Metadata));
            properties.UnionWith(dependency.DomainKey.Properties.Select(property => property.Metadata));
            properties.UnionWith(
                dependency
                    .Metadata
                    .GetForeignKeys()
                    .SelectMany(key => key.Properties));

            properties.UnionWith(
                dependency
                    .Metadata
                    .GetForeignKeys()
                    .SelectMany(key => key.PrincipalKey.Properties));
        }

        properties.UnionWith(
            descriptor
                .Workset
                .InstalledObservedEntities
                .Concat(descriptor.Workset.InstalledResultStorageEntities)
                .Concat(descriptor.Workset.NodeStorageEntities)
                .SelectMany(entity => entity.GetProperties()));

        foreach (var index in descriptor.NodeIndexes)
        {
            properties.UnionWith(
                index
                    .Sources
                    .SelectMany(source => source.Properties)
                    .Select(property => property.Metadata));

            properties.UnionWith(
                index
                    .StorageEntities(descriptor.Sources[0].Metadata.Model)
                    .SelectMany(entity => entity.GetProperties()));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return Array.AsReadOnly(properties.ToArray());
    }

    /// <summary>Shares one source's consumed write footprint with native facts and proof-domain routing.</summary>
    internal static IReadOnlyList<IReadOnlyProperty> SelectedProperties(
        GraphSourceDescriptor source
    )
    {
        var properties = new HashSet<IReadOnlyProperty>();
        AddSourceProperties(
            properties,
            source.Metadata,
            new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey }
                .Concat(source.Roles.Select(role => role.KeyBinding))
                .OfType<GraphKeyDescriptor>()
                .Select(key => new ConsumedKey(
                    key.Properties.Select(property => property.Metadata),
                    key.DependentForeignKey.Select(property => property.Metadata),
                    key.PrincipalKey.Select(property => property.Metadata),
                    key.CanonicalPrincipalKey.Select(property => property.Metadata))),
            source.Order.Select(order => order.Property.Metadata),
            source.Roles.SelectMany(role => role.Properties.Select(property => property.Metadata)),
            source.EdgeKind?.Metadata,
            source
                .Roles
                .Where(role => role.NavigationName is not null)
                .Select(role => source.Metadata.FindNavigation(role.NavigationName!))
                .OfType<IReadOnlyNavigation>());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return Array.AsReadOnly(properties.ToArray());
    }
}
