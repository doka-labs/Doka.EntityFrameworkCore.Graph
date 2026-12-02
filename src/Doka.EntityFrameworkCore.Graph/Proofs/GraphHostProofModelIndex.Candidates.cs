namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphHostProofModelIndex
{
    private static EntityBuilder Builder(
        Dictionary<IEntityType, EntityBuilder> entities,
        IEntityType entity
    )
    {
        if (!entities.TryGetValue(entity, out var builder))
        {
            builder = new EntityBuilder();
            entities.Add(entity, builder);
        }

        return builder;
    }

    private static void AddProperty(
        Dictionary<IEntityType, EntityBuilder> entities,
        IProperty property,
        GraphModelDescriptor definition,
        GraphHostProofAddressRole roles
    )
    {
        GraphModelValidator.ValidateSelectedMapping(property, property.GetTypeMapping());

        if (property.DeclaringType is not IEntityType declaring)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "A selected Host-proof property requires an actual entity entry address.");
        }

        foreach (var entity in declaring.GetDerivedTypesInclusive())
        {
            var builder = Builder(entities, entity);
            builder.Definitions.Add(definition);
            builder.Properties[property] = builder.Properties.GetValueOrDefault(property) | roles;
        }
    }

    private static Dictionary<IProperty, GraphHostProofAddressRole> OutputCandidates(
        GraphModelDescriptor descriptor,
        bool directCapture
    )
    {
        var properties = new Dictionary<IProperty, GraphHostProofAddressRole>();

        // WHY: Use indexed traversal of the source list to collect selected output roles in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < descriptor.Sources.Count; sourceIndex++)
        {
            var source = GraphNodeIndexImpact.LiveSource(descriptor, descriptor.Sources[sourceIndex]);
            AddSourceCandidates(properties, descriptor, source, directCapture);
            AddRoleCandidates(properties, source);
        }

        foreach (var dependency in descriptor.HostReadProofs.SelectMany(proof => proof.Dependencies))
        {
            AddDependencyCandidates(properties, dependency);
        }

        return properties;
    }

    private static void AddSourceCandidates(
        Dictionary<IProperty, GraphHostProofAddressRole> properties,
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor source,
        bool directCapture
    )
    {
        if (descriptor.Adjacency is not null
            || directCapture
            || GraphNodeIndexImpact.Contributes(descriptor, source))
        {
            // WHY: A default/computed selected value can decide final source participation.
            // Preserve EF's actual pre-Accept output instead of comparing its old CLR sentinel.
            var selected = GraphModelFactSelection.SelectedProperties(source);

            // WHY: Keep ordered index access to collect selected output roles in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < selected.Count; index++)
            {
                Add(properties, (IProperty)selected[index], GraphHostProofAddressRole.Applicability);
            }
        }

        if (source.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            // WHY: A generated subtype value decides which declared source population was
            // written. Capture its real output instead of allowing an undeclared tracker change.
            Add(properties, discriminator, GraphHostProofAddressRole.Applicability);
        }

        AddKey(properties, source.GraphKey, GraphHostProofAddressRole.Graph);
        AddKey(
            properties,
            source.Key,
            source.Kind is GraphSourceKind.Edge
                ? GraphHostProofAddressRole.Logical
                : GraphHostProofAddressRole.Canonical);

        AddKey(properties, source.SourceKey, GraphHostProofAddressRole.Canonical);
        AddKey(properties, source.TargetKey, GraphHostProofAddressRole.Canonical);

        var physicalLocator = GraphModelFactSelection.PhysicalLocator(source.Metadata);

        // WHY: Use indexed traversal of the property list to collect selected output roles in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < physicalLocator.Count; propertyIndex++)
        {
            var property = physicalLocator[propertyIndex];

            Add(properties, (IProperty)property, GraphHostProofAddressRole.Physical);
        }
    }

    private static void AddRoleCandidates(
        Dictionary<IProperty, GraphHostProofAddressRole> properties,
        GraphSourceDescriptor source
    )
    {
        // WHY: Use indexed traversal of the role list to collect selected output roles in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
        {
            var role = source.Roles[roleIndex];

            AddKey(properties, role.KeyBinding, GraphHostProofAddressRole.Logical);

            if (role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation)
            {
                // WHY: Use indexed traversal of the property list to collect selected output roles in their
                // existing order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var propertyIndex = 0; propertyIndex < role.Properties.Count; propertyIndex++)
                {
                    var property = role.Properties[propertyIndex];

                    Add(properties, property.Metadata, GraphHostProofAddressRole.Proof);
                }
            }

            if (role.NavigationName is { } name
                && source.Metadata.FindNavigation(name) is { } navigation)
            {
                // WHY: Use indexed traversal of the property list to collect selected output roles in their
                // existing order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var propertyIndex = 0; propertyIndex < navigation.ForeignKey.Properties.Count; propertyIndex++)
                {
                    var property = navigation.ForeignKey.Properties[propertyIndex];

                    Add(properties, property, GraphHostProofAddressRole.ForeignKey);
                }
            }
        }
    }

    private static void AddDependencyCandidates(
        Dictionary<IProperty, GraphHostProofAddressRole> properties,
        GraphHostReadDependencyDescriptor dependency
    )
    {
        AddKey(properties, dependency.DomainKey, GraphHostProofAddressRole.Graph);

        // WHY: Use indexed traversal of the property list to collect selected output roles in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < dependency.PhysicalLocator.Count; propertyIndex++)
        {
            var property = dependency.PhysicalLocator[propertyIndex];

            Add(properties, property.Metadata, GraphHostProofAddressRole.Physical);
        }

        foreach (var property in dependency
            .Metadata
            .GetForeignKeys()
            .SelectMany(key => key.Properties))
        {
            Add(properties, property, GraphHostProofAddressRole.ForeignKey);
        }
    }

    private static void Add(
        Dictionary<IProperty, GraphHostProofAddressRole> properties,
        IProperty property,
        GraphHostProofAddressRole role
    ) => properties[property] = properties.GetValueOrDefault(property) | role;

    private static void AddKey(
        Dictionary<IProperty, GraphHostProofAddressRole> properties,
        GraphKeyDescriptor? key,
        GraphHostProofAddressRole role
    )
    {
        if (key is null)
        {
            return;
        }

        // WHY: Use indexed traversal of the property list to collect selected output roles in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < key.Properties.Count; propertyIndex++)
        {
            var property = key.Properties[propertyIndex];

            Add(properties, property.Metadata, role);
        }

        // WHY: Use indexed traversal of the property list to collect selected output roles in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < key.DependentForeignKey.Count; propertyIndex++)
        {
            var property = key.DependentForeignKey[propertyIndex];

            Add(properties, property.Metadata, GraphHostProofAddressRole.ForeignKey);
        }

        foreach (var property in key.PrincipalKey.Concat(key.CanonicalPrincipalKey))
        {
            Add(properties, property.Metadata, role);
        }
    }

    /// <summary>Includes propagated FKs even when the dependent property itself is ValueGenerated.Never.</summary>
    private static bool CanReceiveGenerated(
        IProperty property,
        HashSet<IProperty> visited
    )
    {
        if (property.ValueGenerated is not ValueGenerated.Never)
        {
            return true;
        }

        if (!visited.Add(property))
        {
            return false;
        }

        foreach (var foreignKey in property.GetContainingForeignKeys())
        {
            // WHY: Compare aligned dependent and principal FK positions while following generated-value propagation.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < foreignKey.Properties.Count; index++)
            {
                if (ReferenceEquals(foreignKey.Properties[index], property)
                    && CanReceiveGenerated(foreignKey.PrincipalKey.Properties[index], visited))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Exists only while constructing one unpublished model-wide snapshot.</summary>
    private sealed class EntityBuilder
    {
        internal HashSet<GraphModelDescriptor> Definitions { get; } = [];
        internal Dictionary<IProperty, GraphHostProofAddressRole> Properties { get; } = [];
        internal List<GraphHostReadDomainBinding> DomainBindings { get; } = [];
        internal List<GraphHostAdjacencyBinding> AdjacencyBindings { get; } = [];

        internal GraphHostProofEntitySelection Build(
            IEntityType entity
        ) => new(
            entity,
            Array.AsReadOnly(
                Definitions
                    .OrderBy(
                        definition =>
                            GraphCompiledModelBindings.TypeToken(definition.AccessType),
                        StringComparer.Ordinal)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),
            Array.AsReadOnly(
                Properties
                    .OrderBy(pair => pair.Key.DeclaringType.Name, StringComparer.Ordinal)
                    .ThenBy(pair => pair.Key.Name, StringComparer.Ordinal)
                    .Select(pair => new GraphHostProofPropertySelection(pair.Key, pair.Value))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Array.AsReadOnly(DomainBindings.ToArray()),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Array.AsReadOnly(AdjacencyBindings.ToArray()));
    }
}
