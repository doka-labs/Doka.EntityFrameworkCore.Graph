namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Indexes finite selected proof footprints once per actual model, without write permission.</summary>
internal sealed class GraphHostProofModelIndex
{
    internal static readonly GraphHostProofModelIndex Empty = new([], []);
    private readonly IModel? _captureModel;
    private readonly Dictionary<IEntityType, GraphHostProofEntitySelection> _entities;
    private readonly GraphHostProofModelIndex? _modelIndex;

    private GraphHostProofModelIndex(
        IReadOnlyList<GraphModelDescriptor> definitions,
        Dictionary<IEntityType, GraphHostProofEntitySelection> entities,
        GraphHostProofModelIndex? modelIndex = null,
        IModel? captureModel = null
    )
    {
        Definitions = definitions;
        _entities = entities;
        _modelIndex = modelIndex;
        _captureModel = captureModel;
        Entities = Array.AsReadOnly(
            entities
                .Values
                .OrderBy(entity => entity.Metadata.Name, StringComparer.Ordinal)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }

    /// <summary>Gets definitions selecting proof coordination or maintained adjacency.</summary>
    internal IReadOnlyList<GraphModelDescriptor> Definitions { get; }

    /// <summary>Gets the immutable finite entity footprint, including actual shared-column aliases.</summary>
    internal IReadOnlyList<GraphHostProofEntitySelection> Entities { get; }

    /// <summary>Gets whether forwarding a save requires no selected graph footprint.</summary>
    internal bool IsEmpty => Definitions.Count == 0;

    /// <summary>Finds an actual entry type without scanning graph definitions, host properties or the model.</summary>
    internal GraphHostProofEntitySelection? Find(
        IEntityType entityType
    ) => _entities.GetValueOrDefault(entityType);

    /// <summary>Extends this actual model's finite source admission only for requested direct capture.</summary>
    internal GraphHostProofModelIndex WithDirectCapture(
        GraphModelDescriptor definition
    ) => Create(
        Definitions
            .Append(definition)
            .Distinct()
            .ToArray(),
        definition,
        _modelIndex ?? this,
        _captureModel is not null);

    /// <summary>Adds feature owners only for an explicitly controlled save on this actual model.</summary>
    internal GraphHostProofModelIndex WithFeatureCapture(
        IReadOnlyList<GraphModelDescriptor> definitions
    ) => definitions.Any(definition => definition.Sources.Any(HasFeatures)
        || GraphNodeIndexImpact.HasSynchronous(definition))
        ? Create(definitions, null, this, true)
        : this;

    /// <summary>Requires the original model authority even when a requested capture adds source admission.</summary>
    internal bool BelongsTo(
        GraphHostProofModelIndex modelIndex,
        IModel model
    ) => ReferenceEquals(this, modelIndex)
        || (ReferenceEquals(_modelIndex, modelIndex) && ReferenceEquals(_captureModel, model));

    /// <summary>Builds metadata only; existence, generated values and proof synchronization remain unproved.</summary>
    internal static GraphHostProofModelIndex Create(
        IReadOnlyList<GraphModelDescriptor> descriptors
    ) => Create(descriptors, null, null);

    private static bool HasFeatures(
        GraphSourceDescriptor source
    ) => source.Roles.Any(role => role.Kind is
        GraphRoleKind.CostRead
        or GraphRoleKind.DurationConstant
        or GraphRoleKind.DurationRead
        or GraphRoleKind.MinimumTransfer
        or GraphRoleKind.MaximumWait
        or GraphRoleKind.JourneyAvailabilityRule
        or GraphRoleKind.ValidityStart
        or GraphRoleKind.ValidityEnd
        or GraphRoleKind.ValidityPresence
        or GraphRoleKind.RecurrenceRead
        or GraphRoleKind.DurationStart);

    private static GraphHostProofModelIndex Create(
        IReadOnlyList<GraphModelDescriptor> descriptors,
        GraphModelDescriptor? directCapture,
        GraphHostProofModelIndex? modelIndex,
        bool includeFeatures = false
    )
    {
        List<GraphModelDescriptor>? selected = null;

        // WHY: Keep ordered index access to build the Host proof index in its existing descriptor order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptors.Count; index++)
        {
            var descriptor = descriptors[index];

            if (ReferenceEquals(descriptor, directCapture)
                || descriptor.Adjacency is not null
                || GraphNodeIndexImpact.HasSynchronous(descriptor)
                || descriptor.HostReadProofs.Count > 0
                || descriptor.PrivateInstanceProofs is not null
                || (includeFeatures && descriptor.Sources.Any(HasFeatures))
                || descriptor.Sources.Any(source =>
                    source.PrivateProofs is not null
                    || source.Roles.Any(role =>
                        role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation)))
            {
                (selected ??= []).Add(descriptor);
            }
        }

        if (selected is null)
        {
            return Empty;
        }

        var entities = new Dictionary<IEntityType, EntityBuilder>();

        // WHY: Descriptor order determines the stable insertion order of the selected metadata footprints.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < selected.Count; index++)
        {
            var descriptor = selected[index];
            var capture = ReferenceEquals(descriptor, directCapture);
            var outputs = OutputCandidates(descriptor, capture);
            AddReadDomains(entities, descriptor);
            AddSourceBindings(entities, descriptor, capture, includeFeatures);
            AddSelectedProperties(entities, descriptor, outputs, capture, includeFeatures);
        }

        var immutable = entities.ToDictionary(pair => pair.Key, pair => pair.Value.Build(pair.Key));

        return new GraphHostProofModelIndex(
            Array.AsReadOnly(
                selected
                    .OrderBy(
                        descriptor => GraphCompiledModelBindings.TypeToken(descriptor.AccessType),
                        StringComparer.Ordinal)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),
            immutable,
            modelIndex,
            directCapture?.Sources[0].Metadata.Model
            ?? (includeFeatures
                ? selected[0]
                    .Sources[0].Metadata
                    .Model
                : null));
    }

    private static bool IndexOnly(
        GraphModelDescriptor descriptor,
        bool capture,
        bool includeFeatures
    ) => !capture
        && descriptor.Adjacency is null
        && descriptor.HostReadProofs.Count == 0
        && descriptor.PrivateInstanceProofs is null
        && !(includeFeatures && descriptor.Sources.Any(HasFeatures))
        && descriptor.Sources.All(source => !(source.PrivateProofs is not null
            || source.Roles.Any(role => role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation)));

    private static IReadOnlyList<IReadOnlyProperty> HostProperties(
        GraphModelDescriptor descriptor,
        bool capture,
        bool includeFeatures
    )
    {
        var selected = GraphModelFactSelection.SelectedProperties(descriptor);

        if (descriptor.NodeIndexes.Count == 0)
        {
            return selected;
        }

        // WHY: Mapping qualification includes fixed inputs and private payload tables. Host write admission
        // instead selects only live inputs while retaining all existing proof/workset dependencies.
        var properties = selected.ToHashSet();
        properties.ExceptWith(descriptor.Sources.SelectMany(GraphModelFactSelection.SelectedProperties));
        properties.ExceptWith(
            descriptor
                .NodeIndexes
                .SelectMany(index => index.Sources)
                .SelectMany(source => source.Properties)
                .Select(property => property.Metadata));

        properties.ExceptWith(
            descriptor
                .NodeIndexes
                .SelectMany(index => index.StorageEntities(descriptor.Sources[0].Metadata.Model))
                .SelectMany(entity => entity.GetProperties()));

        // WHY: An explicitly covered Host-read dependency still observes its declared writes even when
        // the same property happens to be an input to a fixed index.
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

        var indexOnly = IndexOnly(descriptor, capture, includeFeatures);

        foreach (var source in descriptor.Sources)
        {
            if (!indexOnly
                || GraphNodeIndexImpact.Contributes(descriptor, source))
            {
                properties.UnionWith(
                    GraphModelFactSelection.SelectedProperties(
                        GraphNodeIndexImpact.LiveSource(descriptor, source, indexOnly)));
            }
        }

        return properties.ToArray();
    }

    /// <summary>Indexes explicit dependencies and covered original-source domains.</summary>
    private static void AddReadDomains(
        Dictionary<IEntityType, EntityBuilder> entities,
        GraphModelDescriptor descriptor
    )
    {
        // WHY: Use indexed traversal of the proof list to build the Host proof index in its existing descriptor
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var proofIndex = 0; proofIndex < descriptor.HostReadProofs.Count; proofIndex++)
        {
            var proof = descriptor.HostReadProofs[proofIndex];

            // WHY: Use indexed traversal of the dependency list to build the Host proof index in its existing
            // descriptor order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var dependencyIndex = 0; dependencyIndex < proof.Dependencies.Count; dependencyIndex++)
            {
                var dependency = proof.Dependencies[dependencyIndex];

                AddDomainBinding(entities, descriptor, proof, dependency, null);
            }

            var sources = new HashSet<GraphSourceDescriptor>();

            // WHY: Use indexed traversal of the path list to build the Host proof index in its existing descriptor
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var pathIndex = 0; pathIndex < proof.SourcePaths.Count; pathIndex++)
            {
                var path = proof.SourcePaths[pathIndex];

                sources.Add(descriptor.Sources.Single(source => source.Path == path));
            }

            if (proof.OwnerSource is { } owner)
            {
                sources.Add(owner);
            }

            foreach (var source in sources.OrderBy(source => source.Path, StringComparer.Ordinal))
            {
                var sourceScope = GraphSourceScope.Resolve(descriptor, source);
                var key = source.GraphKey;
                GraphKeyDescriptor? inputKey = null;

                if (key is null
                    && descriptor.FixedInstanceKey is { } fixedKey)
                {
                    key = GraphModelCompiler.CaptureKey(
                        GraphModelCompiler.BindFixedHostReadDomain(
                            source.Metadata.ClrType,
                            descriptor.GraphKeyType,
                            fixedKey,
                            descriptor.NativeFacts?.FixedInstanceKey),
                        descriptor.NativeFacts,
                        true);
                }

                if (key is null)
                {
                    // WHY: A child without a scope column supplies its own canonical parent
                    // coordinates. The native producer resolves all matching graph domains;
                    // parent columns must never be read from the child's tracker entry.
                    key = sourceScope[^1].GraphKey
                        ?? throw new GraphMappingException(
                            GraphMappingFailureReason.InvalidManifest,
                            "A covered source owner chain omits its complete canonical graph scope.");

                    inputKey = GraphSourceScope.OwnerRole(source)
                        .KeyBinding;
                }

                GraphPropertyDescriptor Property(
                    IReadOnlyProperty property
                ) => GraphModelCompiler.CaptureProperty(property, descriptor.NativeFacts);

                // WHY: Routing needs the actual source identity and complete domain, but
                // payload aliases must not broaden the existing selected snapshot footprint.
                var projection = new GraphHostReadDependencyDescriptor(
                    source.Metadata,
                    key,
                    GraphModelFactSelection
                        .PhysicalLocator(source.Metadata)
                        .Select(Property)
                        .ToArray(),
                    source
                        .Metadata
                        .GetProperties()
                        .Select(Property)
                        .ToArray());

                AddDomainBinding(
                    entities,
                    descriptor,
                    proof,
                    projection,
                    source,
                    inputKey,
                    sourceScope);
            }
        }
    }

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
                    Add((IProperty)selected[index], GraphHostProofAddressRole.Applicability);
                }
            }

            if (source.Metadata.FindDiscriminatorProperty() is { } discriminator)
            {
                // WHY: A generated subtype value decides which declared source population was
                // written. Capture its real output instead of allowing an undeclared tracker change.
                Add(discriminator, GraphHostProofAddressRole.Applicability);
            }

            AddKey(source.GraphKey, GraphHostProofAddressRole.Graph);
            AddKey(
                source.Key,
                source.Kind is GraphSourceKind.Edge
                    ? GraphHostProofAddressRole.Logical
                    : GraphHostProofAddressRole.Canonical);

            AddKey(source.SourceKey, GraphHostProofAddressRole.Canonical);
            AddKey(source.TargetKey, GraphHostProofAddressRole.Canonical);

            var physicalLocator = GraphModelFactSelection.PhysicalLocator(source.Metadata);

            // WHY: Use indexed traversal of the property list to collect selected output roles in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < physicalLocator.Count; propertyIndex++)
            {
                var property = physicalLocator[propertyIndex];

                Add((IProperty)property, GraphHostProofAddressRole.Physical);
            }

            // WHY: Use indexed traversal of the role list to collect selected output roles in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
            {
                var role = source.Roles[roleIndex];

                AddKey(role.KeyBinding, GraphHostProofAddressRole.Logical);

                if (role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation)
                {
                    // WHY: Use indexed traversal of the property list to collect selected output roles in their
                    // existing order.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var propertyIndex = 0; propertyIndex < role.Properties.Count; propertyIndex++)
                    {
                        var property = role.Properties[propertyIndex];

                        Add(property.Metadata, GraphHostProofAddressRole.Proof);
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

                        Add(property, GraphHostProofAddressRole.ForeignKey);
                    }
                }
            }
        }

        foreach (var dependency in descriptor.HostReadProofs.SelectMany(proof => proof.Dependencies))
        {
            AddKey(dependency.DomainKey, GraphHostProofAddressRole.Graph);

            // WHY: Use indexed traversal of the property list to collect selected output roles in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < dependency.PhysicalLocator.Count; propertyIndex++)
            {
                var property = dependency.PhysicalLocator[propertyIndex];

                Add(property.Metadata, GraphHostProofAddressRole.Physical);
            }

            foreach (var property in dependency
                .Metadata
                .GetForeignKeys()
                .SelectMany(key => key.Properties))
            {
                Add(property, GraphHostProofAddressRole.ForeignKey);
            }
        }

        return properties;

        void Add(
            IProperty property,
            GraphHostProofAddressRole role
        ) => properties[property] = properties.GetValueOrDefault(property) | role;

        void AddKey(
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

                Add(property.Metadata, role);
            }

            // WHY: Use indexed traversal of the property list to collect selected output roles in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < key.DependentForeignKey.Count; propertyIndex++)
            {
                var property = key.DependentForeignKey[propertyIndex];

                Add(property.Metadata, GraphHostProofAddressRole.ForeignKey);
            }

            foreach (var property in key.PrincipalKey.Concat(key.CanonicalPrincipalKey))
            {
                Add(property.Metadata, role);
            }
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

/// <summary>Identifies why an actual generated or propagated slot is indispensable to a selected proof save.</summary>
[Flags]
internal enum GraphHostProofAddressRole : byte
{
    None = 0,
    Graph = 1,
    Canonical = 2,
    Logical = 4,
    Physical = 8,
    ForeignKey = 16,
    Proof = 32,
    Applicability = 64,
}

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

    /// <summary>Gets only indispensable potentially generated or propagated output addresses.</summary>
    internal IReadOnlyList<GraphHostProofPropertySelection> GeneratedOutputs { get; }

    /// <summary>Gets finite declared dependency links for both original and current domain capture.</summary>
    internal IReadOnlyList<GraphHostReadDomainBinding> DomainBindings { get; }

    /// <summary>Gets actual source selections requiring atomically maintained adjacency.</summary>
    internal IReadOnlyList<GraphHostAdjacencyBinding> AdjacencyBindings { get; }
}

/// <summary>Retains exact property identity and its actual snapshot comparer, never a sample value.</summary>
internal sealed class GraphHostProofPropertySelection
{
    internal GraphHostProofPropertySelection(
        IProperty metadata,
        GraphHostProofAddressRole outputRoles
    )
    {
        Metadata = metadata;
        OutputRoles = outputRoles;

        // WHY: Convention metadata can precede runtime comparer initialization; use its nullable read contract.
        SnapshotComparer = ((IReadOnlyProperty)metadata).GetValueComparer()
            ?? metadata.GetTypeMapping()
                .Comparer;
    }

    /// <summary>Gets the exact property reference used by update-entry capture and correlation.</summary>
    internal IProperty Metadata { get; }

    /// <summary>Gets why a potentially unknown value must be captured; None requires no generated output.</summary>
    internal GraphHostProofAddressRole OutputRoles { get; }

    /// <summary>Gets this actual property's model-value snapshot comparer, including mutable snapshots.</summary>
    internal ValueComparer SnapshotComparer { get; }
}
