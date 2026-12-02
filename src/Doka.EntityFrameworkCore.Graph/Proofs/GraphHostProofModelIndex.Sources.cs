namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphHostProofModelIndex
{
    /// <summary>Indexes physical writer aliases and the definitions observing them.</summary>
    private static void AddSourceBindings(
        Dictionary<IEntityType, EntityBuilder> entities,
        GraphModelDescriptor descriptor,
        bool capture,
        bool includeFeatures
    )
    {
        // WHY: Use indexed traversal of the source list to build the Host proof index in its existing descriptor
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < descriptor.Sources.Count; sourceIndex++)
        {
            var source = descriptor.Sources[sourceIndex];

            if (IndexOnly(descriptor, capture, includeFeatures)
                && !GraphNodeIndexImpact.Contributes(descriptor, source))
            {
                continue;
            }

            if ((descriptor.Adjacency is not null
                    || capture
                    || GraphNodeIndexImpact.Contributes(descriptor, source)
                    || (includeFeatures && descriptor.Sources.Any(HasFeatures)))
                && (source.Kind is GraphSourceKind.Instance
                        or GraphSourceKind.Node
                        or GraphSourceKind.HostNode
                        or GraphSourceKind.Edge
                    || GraphSourceScope.IsAuxiliary(source.Kind)))
            {
                // WHY: Adjacency requires the same controlled Host write admission even when
                // the application needs no version/incarnation proof. Do not invent a proof.
                foreach (var binding in SourceAliases(source.Metadata.GetProperties()))
                {
                    Builder(entities, binding.Key)
                        .AdjacencyBindings
                        .Add(
                            new GraphHostAdjacencyBinding(
                                descriptor,
                                source,
                                binding.Value));
                }
            }

            foreach (var actual in source.Metadata.GetDerivedTypesInclusive())
            {
                Builder(entities, actual)
                    .Definitions
                    .Add(descriptor);
            }
        }
    }

    /// <summary>Indexes selected properties and their actual shared-column aliases.</summary>
    private static void AddSelectedProperties(
        Dictionary<IEntityType, EntityBuilder> entities,
        GraphModelDescriptor descriptor,
        Dictionary<IProperty, GraphHostProofAddressRole> outputs,
        bool capture,
        bool includeFeatures
    )
    {
        var selectedProperties = HostProperties(descriptor, capture, includeFeatures);

        // WHY: Use indexed traversal of the selected property list to build the Host proof index in its existing
        // descriptor order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < selectedProperties.Count; propertyIndex++)
        {
            var selectedProperty = selectedProperties[propertyIndex];

            var property = (IProperty)selectedProperty;
            var roles = outputs.GetValueOrDefault(property);
            var generated = roles is not GraphHostProofAddressRole.None && CanReceiveGenerated(property, []);
            AddProperty(
                entities,
                property,
                descriptor,
                generated
                    ? roles
                    : GraphHostProofAddressRole.None);

            // WHY: Shared entries can write the same selected column through different actual
            // properties. Follow only that relational column's mappings, never arbitrary host payload.
            foreach (var mapping in property.GetTableColumnMappings())
            {
                // WHY: Use indexed traversal of the alias list to build the Host proof index in its existing
                // descriptor order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var aliasIndex = 0; aliasIndex < mapping.Column.PropertyMappings.Count; aliasIndex++)
                {
                    var alias = mapping.Column.PropertyMappings[aliasIndex];

                    AddProperty(
                        entities,
                        alias.Property,
                        descriptor,
                        generated
                            ? roles
                            : GraphHostProofAddressRole.None);
                }
            }
        }
    }

    private static void AddDomainBinding(
        Dictionary<IEntityType, EntityBuilder> entities,
        GraphModelDescriptor definition,
        GraphHostReadProofDescriptor proof,
        GraphHostReadDependencyDescriptor dependency,
        GraphSourceDescriptor? source,
        GraphKeyDescriptor? inputKey = null,
        IReadOnlyList<GraphSourceDescriptor>? sourceScope = null
    )
    {
        // WHY: Every domain origin shares one actual-model alias compiler. No save context
        // rescans the model, guesses a source by CLR name, or invents an absent scope value.
        var bindings = SourceAliases(dependency.WriteProperties.Select(item => item.Metadata));
        var selectedWrites = source is null
            ? dependency
                .WriteProperties
                .Select(property => (IReadOnlyProperty)property.Metadata)
                .ToHashSet()
            : GraphModelFactSelection
                .SelectedProperties(source)
                .ToHashSet();

        foreach (var binding in bindings)
        {
            var builder = Builder(entities, binding.Key);
            builder.Definitions.Add(definition);
            builder.DomainBindings.Add(
                new GraphHostReadDomainBinding(
                    definition,
                    proof,
                    dependency,
                    binding.Value,
                    binding
                        .Value
                        .Where(pair => selectedWrites.Contains(pair.Key))
                        .Select(pair => pair.Value)
                        .Distinct()
                        .OrderBy(property => property.DeclaringType.Name, StringComparer.Ordinal)
                        .ThenBy(property => property.Name, StringComparer.Ordinal)
                        .ToArray(),
                    source,
                    inputKey,
                    sourceScope));
        }
    }

    private static Dictionary<IEntityType, Dictionary<IProperty, IProperty>> SourceAliases(
        IEnumerable<IProperty> properties
    )
    {
        var bindings = new Dictionary<IEntityType, Dictionary<IProperty, IProperty>>();

        foreach (var property in properties)
        {
            AddAlias(property, property);

            foreach (var mapping in property.GetTableColumnMappings())
            {
                // WHY: Use indexed traversal of the alias list to build the Host proof index in its existing
                // descriptor order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var aliasIndex = 0; aliasIndex < mapping.Column.PropertyMappings.Count; aliasIndex++)
                {
                    var alias = mapping.Column.PropertyMappings[aliasIndex];

                    AddAlias(property, alias.Property);
                }
            }
        }

        return bindings;

        void AddAlias(
            IProperty declared,
            IProperty actual
        )
        {
            if (actual.DeclaringType is not IEntityType entity)
            {
                return;
            }

            foreach (var derived in entity.GetDerivedTypesInclusive())
            {
                if (!bindings.TryGetValue(derived, out var derivedBindings))
                {
                    derivedBindings = [];
                    bindings.Add(derived, derivedBindings);
                }

                if (derivedBindings.TryGetValue(declared, out var previous)
                    && previous != actual)
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.InvalidManifest,
                        "A shared writer entry has ambiguous aliases for a declared domain slot.");
                }

                derivedBindings[declared] = actual;
            }
        }
    }
}
