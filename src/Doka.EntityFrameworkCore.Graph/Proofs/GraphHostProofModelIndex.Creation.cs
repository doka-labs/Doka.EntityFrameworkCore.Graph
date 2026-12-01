namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphHostProofModelIndex
{
    /// <summary>Builds metadata only; existence, generated values and proof synchronization remain unproved.</summary>
    internal static GraphHostProofModelIndex Create(
        IReadOnlyList<GraphModelDescriptor> descriptors
    ) => Create(descriptors, null, null);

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

            foreach (var source in CoveredSources(descriptor, proof)
                .OrderBy(source => source.Path, StringComparer.Ordinal))
            {
                var sourceScope = GraphSourceScope.Resolve(descriptor, source);
                var (key, inputKey) = DomainKey(descriptor, source, sourceScope);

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

    private static HashSet<GraphSourceDescriptor> CoveredSources(
        GraphModelDescriptor descriptor,
        GraphHostReadProofDescriptor proof
    )
    {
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

        return sources;
    }

    /// <summary>Selects the graph domain key of a covered source and the input key that resolves it.</summary>
    private static (GraphKeyDescriptor Key, GraphKeyDescriptor? InputKey) DomainKey(
        GraphModelDescriptor descriptor,
        GraphSourceDescriptor source,
        IReadOnlyList<GraphSourceDescriptor> sourceScope
    )
    {
        var key = source.GraphKey;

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

        if (key is not null)
        {
            return (key, null);
        }

        // WHY: A child without a scope column supplies its own canonical parent
        // coordinates. The native producer resolves all matching graph domains;
        // parent columns must never be read from the child's tracker entry.
        key = sourceScope[^1].GraphKey
            ?? throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "A covered source owner chain omits its complete canonical graph scope.");

        return (key, GraphSourceScope.OwnerRole(source)
            .KeyBinding);
    }
}
