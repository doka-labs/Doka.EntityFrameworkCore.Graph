namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares private proof address layout between schema generation and current storage observation.</summary>
internal static partial class GraphPrivateProofSchema
{
    /// <summary>Selects the exact declared source closure before the real maintenance acquisition.</summary>
    internal static IReadOnlyList<GraphSourceDescriptor> RequiredSources(
        GraphModelDescriptor descriptor
    )
    {
        List<GraphSourceDescriptor>? selected = null;

        // WHY: Keep ordered index access to select required sources and owner chains in their existing indexed order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptor.Sources.Count; index++)
        {
            var source = descriptor.Sources[index];

            if (source.PrivateProofs is not null
                || HasMappedComponents(source)
                || (descriptor.PrivateInstanceProofs is not null && source.Kind is GraphSourceKind.Instance))
            {
                (selected ??= []).Add(source);
            }
        }

        return selected is null
            ? Array.Empty<GraphSourceDescriptor>()
            : GraphSourceScope.RequiredSources(descriptor, selected);
    }

    internal static bool HasMappedComponents(
        GraphSourceDescriptor source
    ) => source.Roles.Any(role =>
        role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation);

    /// <summary>Finds an original literal's exact private coordinate through the shared address projection.</summary>
    internal static IProperty? LiteralAnchor(
        GraphModelDescriptor definition,
        GraphKeyDescriptor key,
        GraphKeyComponentDescriptor component
    )
    {
        if (component.Literal is null
            || key.Components.All(candidate => !ReferenceEquals(candidate, component)))
        {
            return null;
        }

        // WHY: Keep ordered index access to resolve the literal anchor in the existing definition order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            var owner = definition.Sources[index];

            if (owner.PrivateProofs is null)
            {
                continue;
            }

            var graph = GraphSourceScope.IsAuxiliary(owner.Kind)
                ? GraphSourceScope
                    .Resolve(definition, owner)
                    .Select(source => source.GraphKey)
                    .FirstOrDefault(candidate => candidate is not null)
                : owner.GraphKey;

            GraphKeyDescriptor? projected;

            if (ReferenceEquals(graph, key))
            {
                projected = Bind(definition, owner)
                    .Source.GraphKey;
            }
            else if (ReferenceEquals(owner.Key, key))
            {
                projected = Bind(definition, owner)
                    .Source.Key;
            }
            else if (ReferenceEquals(owner.SourceKey, key)
                || ReferenceEquals(owner.TargetKey, key))
            {
                var bound = Bind(definition, owner);
                projected = ReferenceEquals(owner.SourceKey, key)
                    ? bound.Source.SourceKey
                    : bound.Source.TargetKey;
            }
            else
            {
                continue;
            }

            if (projected?.Components[component.Index].Property?.Metadata is { } property)
            {
                return property;
            }
        }

        if (definition.PrivateInstanceProofs is not null
            && definition.Sources.Any(source =>
                source.Kind is GraphSourceKind.Instance && ReferenceEquals(source.GraphKey, key)))
        {
            return Bind(definition, null)
                .Source.GraphKey!.Components[component.Index].Property?.Metadata;
        }

        return null;
    }

    /// <summary>Authorizes an early compiled anchor before rechecking its complete original key.</summary>
    internal static IProperty NativeAnchor(
        IModel model,
        string definitionIdentity,
        string? sourcePath,
        GraphPrivateProofDescriptor declaredStorage,
        string coordinateName
    )
    {
        var metadata = model.FindEntityType(GraphConstraintReconciler.ProofEntityName(definitionIdentity, sourcePath));
        var prefix = true switch
        {
            _ when coordinateName.StartsWith("GraphAddress", StringComparison.Ordinal) => "GraphAddress",
            _ when coordinateName.StartsWith("OwnerAddress", StringComparison.Ordinal) => "OwnerAddress",
            _ => null,
        };

        var suffix = prefix is null
            ? ReadOnlySpan<char>.Empty
            : coordinateName.AsSpan(prefix.Length);

        if (metadata is null
            || metadata.GetTableName() != declaredStorage.TableName
            || metadata.GetSchema() != declaredStorage.Schema
            || prefix is null
            || !int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var position)
            || !suffix.SequenceEqual(
                position
                    .ToString(CultureInfo.InvariantCulture)
                    .AsSpan())
            || metadata.FindProperty(coordinateName) is not { } property
            || metadata
                .FindPrimaryKey()
                ?.Properties
                .Contains(property) is not true)
        {
            throw Invalid("A compiled private literal anchor is not an actual declared address coordinate.");
        }

        return property;
    }

    /// <summary>Projects the existing convention requirement without changing its native facet authority.</summary>
    internal static Layout<IConventionProperty> Describe(
        GraphBoundDefinition definition,
        GraphPrivateProofRequirement requirement
    ) => Create(
        definition.FixedInstanceKey is not null,
        definition.GraphKeyType,
        requirement.GraphProperties,
        requirement.OwnerProperties,
        requirement
            .GraphComponents
            ?.Select(component => BoundCoordinate(component, 0))
            .ToArray(),
        requirement
            .OwnerComponents
            ?.Select(component => BoundCoordinate(component, 1))
            .ToArray(),
        requirement.InstanceGraphFamily is { Count: > 0 } family
            ? family[0]
                .Components
                .Select(component => BoundCoordinate(component, 0))
                .ToArray()
            : null);

    /// <summary>Binds only a declared private table and the exact address produced by schema generation.</summary>
    internal static Binding Bind(
        GraphModelDescriptor definition,
        GraphSourceDescriptor? owner
    )
    {
        if (owner is not null
            && definition.Sources.All(source => !ReferenceEquals(source, owner)))
        {
            throw Invalid("A private proof owner belongs to another graph definition.");
        }

        var storage = (owner is null
                ? definition.PrivateInstanceProofs
                : owner.PrivateProofs)
            ?? throw Invalid("The selected owner has no declared private proof storage.");

        var model = definition.Sources[0].Metadata.Model;
        var metadata = model.FindEntityType(GraphConstraintReconciler.ProofEntityName(definition.Identity, owner?.Path))
            ?? throw Invalid("The declared private proof table has no actual mapped entity.");

        if (!StringComparer.Ordinal.Equals(metadata.GetTableName(), storage.TableName)
            || !StringComparer.Ordinal.Equals(metadata.GetSchema(), storage.Schema))
        {
            throw Invalid("The private proof entity differs from its declared physical table address.");
        }

        var instances = owner is null && definition.FixedInstanceKey is null
            ? definition
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Instance)
                .ToArray()
            : [];

        var auxiliary = owner is not null && GraphSourceScope.IsAuxiliary(owner.Kind);
        var ownerScope = auxiliary
            ? GraphSourceScope.Resolve(definition, owner!)
            : null;

        var template = ownerScope
                ?.Select(source => source.GraphKey)
                .FirstOrDefault(candidateKey => candidateKey is not null)
            ?? owner?.GraphKey
            ?? (instances.Length == 0
                ? null
                : instances[0].GraphKey);

        var graph = KeyCoordinates(template, 0);
        var locator = auxiliary
            ? owner!.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invalid("A private auxiliary proof requires its complete actual physical primary key.")
            : [];

        var layout = OwnerLayout(definition, owner, template, graph, locator, auxiliary);

        var coordinates = layout
            .Graph
            .Concat(layout.Owner)
            .ToArray();

        var address = BindAddress(metadata, coordinates, out var properties);
        var projection = new KeyProjection(definition, metadata, owner, coordinates, address, properties);

        var selected = new List<IProperty>(2);
        AddComponent(metadata, selected, storage.Version, "PrivateVersion");
        AddComponent(metadata, selected, storage.Incarnation, "PrivateIncarnation");
        var simple = owner?.Kind is GraphSourceKind.Edge && !definition.IsMultigraph;
        var projected = projection.Source(template, simple);

        var ownerCoordinates = new OwnerCoordinate[locator.Count];

        // WHY: The actual locator order is the stored owner-coordinate order; no callback retains this projection.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < locator.Count; index++)
        {
            var property = locator[index];
            ownerCoordinates[index] = new OwnerCoordinate(property, projection.MapProperty(property));
        }

        var originContext = new OriginContext(definition, owner, template, auxiliary, locator, simple);
        var origins = new AddressCoordinate[coordinates.Length];

        for (var index = 0; index < coordinates.Length; index++)
        {
            origins[index] = originContext.Origins(coordinates[index], address[index]);
        }

        return new Binding(
            owner,
            storage,
            projected,
            Array.AsReadOnly(address),
            selected.AsReadOnly(),
            Array.AsReadOnly(ownerCoordinates),
            Array.AsReadOnly(origins));
    }

    /// <summary>Reconstructs the declared private layout independently of physical observation.</summary>
    private static Layout<IProperty> OwnerLayout(
        GraphModelDescriptor definition,
        GraphSourceDescriptor? owner,
        GraphKeyDescriptor? template,
        IReadOnlyList<Coordinate<IProperty>> graph,
        IReadOnlyList<IProperty> locator,
        bool auxiliary
    )
    {
        var ownerComponents = auxiliary switch
        {
            true => locator
                .Select((property, index) => new Coordinate<IProperty>(
                    string.Empty,
                    property,
                    property.ClrType,
                    null,
                    null,
                    5,
                    index))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            _ when owner?.Key is { } named => KeyCoordinates(named, 1),
            _ when owner?.Kind is GraphSourceKind.Edge => KeyCoordinates(owner.SourceKey, 2)
                .Concat(KeyCoordinates(owner.TargetKey, 3))
                .Concat(
                    owner.EdgeKind is { } kind
                        ? new[]
                        {
                            new Coordinate<IProperty>(
                                string.Empty,
                                kind.Metadata,
                                kind.ClrType,
                                null,
                                null,
                                4,
                                0),
                        }
                        : [])

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            _ => [],
        };

        var identity = auxiliary

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            ? locator.ToArray()
            : owner?.Kind switch
            {
                GraphSourceKind.Node or GraphSourceKind.HostNode => Properties(owner.Key),
                GraphSourceKind.Edge when definition.IsMultigraph => Properties(owner.Key),
                GraphSourceKind.Edge => Properties(owner.SourceKey)
                    .Concat(Properties(owner.TargetKey))
                    .Concat(
                        owner.EdgeKind is { } identityKind
                            ? [identityKind.Metadata]
                            : [])
                    .Distinct()

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                _ => [],
            };

        return Create(
            definition.FixedInstanceKey is not null,
            definition.GraphKeyType,
            Properties(template),
            identity,
            graph,
            ownerComponents,
            owner is null
                ? graph
                : null);
    }

    /// <summary>Validates the complete required physical address before any descriptor uses it.</summary>
    private static IProperty[] BindAddress(
        IEntityType metadata,
        Coordinate<IProperty>[] coordinates,
        out Dictionary<IProperty, IProperty> properties
    )
    {
        var address = new IProperty[coordinates.Length];
        properties = new Dictionary<IProperty, IProperty>();

        for (var index = 0; index < coordinates.Length; index++)
        {
            var coordinate = coordinates[index];
            var property = metadata.FindProperty(coordinate.Name)
                ?? throw Invalid("A private proof table lost a declared address coordinate.");

            if (property.ClrType != coordinate.ClrType
                || property.IsNullable)
            {
                throw Invalid("A private proof address differs from its complete required coordinate type.");
            }

            address[index] = property;

            if (coordinate.Property is { } original)
            {
                properties.TryAdd(original, property);
            }
        }

        if (metadata.FindPrimaryKey() is not { } primary
            || !primary.Properties.SequenceEqual(address))
        {
            throw Invalid("A private proof table lost its complete ordered address primary key.");
        }

        return address;
    }

    private static void AddComponent(
        IEntityType metadata,
        List<IProperty> selected,
        bool required,
        string name
    )
    {
        if (!required)
        {
            return;
        }

        var property = metadata.FindProperty(name)
            ?? throw Invalid("A selected private proof component is absent from its declared table.");

        if (property.ClrType != typeof(Guid)
            || property.IsNullable)
        {
            throw Invalid("A selected private proof component lost its declared required storage type.");
        }

        selected.Add(property);
    }

    /// <summary>Projects one canonical declared use without granting native transport or row participation.</summary>
    internal static AddressProjection Project(
        Binding binding,
        int coordinateIndex,
        int useIndex,
        bool reversed
    )
    {
        var coordinate = binding.Origins[coordinateIndex];
        var origin = coordinate.Uses[useIndex];

        if (reversed
            && (binding.Owner?.Kind is not GraphSourceKind.Edge
                || binding.Source.SourceKey is null
                || binding.Source.TargetKey is null))
        {
            throw Invalid("Only the actual simple endpoint layout has an opposite address projection.");
        }

        switch (origin)
        {
            case GraphOrigin graph:
                return new AddressProjection(
                    origin,
                    reversed,
                    graph.Component?.Property?.Metadata,
                    graph.Component?.Property?.Metadata,
                    graph.Key,
                    graph.Component);
            case OwnerPropertyOrigin owner:
                return new AddressProjection(origin, reversed, owner.Property, owner.Property, null, null);
            case EdgeKindOrigin kind:
                return new AddressProjection(origin, reversed, kind.Property, kind.Property, null, null);
            case LiteralOrigin:
                return new AddressProjection(origin, reversed, null, null, null, null);
            case ForeignKeyOrigin foreign:
                return new AddressProjection(
                    origin,
                    reversed,
                    reversed
                        ? foreign.Principal
                        : foreign.Dependent,
                    foreign.Dependent,
                    reversed
                        ? foreign.Key
                        : null,
                    null);
            case EndpointOrigin endpoint:
                var key = reversed
                    ? Opposite(binding, endpoint.Key)
                    : endpoint.Key;

                var component = key.Components.Single(candidate =>
                    candidate.Path.SequenceEqual(endpoint.Component.Path));

                return new AddressProjection(
                    origin,
                    reversed,
                    component.Property?.Metadata,
                    endpoint.Component.Property?.Metadata,
                    key,
                    component);
            default:
                throw Invalid("The declared private address lost its closed origin projection.");
        }
    }

    /// <summary>Resolves the actual opposite endpoint without swapping physical tuple positions.</summary>
    internal static GraphKeyDescriptor Opposite(
        Binding binding,
        GraphKeyDescriptor endpoint
    ) => true switch
    {
        _ when binding.Owner is { } source && ReferenceEquals(endpoint, source.SourceKey) => source.TargetKey!,
        _ when binding.Owner is { } owner && ReferenceEquals(endpoint, owner.TargetKey) => owner.SourceKey!,
        _ => throw Invalid("The endpoint is not one of this actual private owner's declared endpoints."),
    };

    private static IProperty[] Properties(
        GraphKeyDescriptor? key
    ) => key
            ?.Properties
            .Select(property => property.Metadata)
            .ToArray()
        ?? [];

    private static Coordinate<IProperty>[] KeyCoordinates(
        GraphKeyDescriptor? key,
        int slot
    ) => key
            ?.Components
            .Select(component => new Coordinate<IProperty>(
                string.Empty,
                component.Property?.Metadata,
                component.ClrType,
                component.Literal,
                component.NativeValue,
                slot,
                component.Index))
            .ToArray()
        ?? [];

    private static Coordinate<IConventionProperty> BoundCoordinate(
        GraphBoundKeyComponent component,
        int slot
    ) => new(
        string.Empty,
        component.Property,
        component.ClrType,
        component.Literal,
        component.NativeValue,
        slot,
        component.Index);

    private static Layout<TProperty> Create<TProperty>(
        bool fixedInstance,
        Type graphKeyType,
        IReadOnlyList<TProperty> graphProperties,
        IReadOnlyList<TProperty> ownerProperties,
        IReadOnlyList<Coordinate<TProperty>>? graphComponents,
        IReadOnlyList<Coordinate<TProperty>>? ownerComponents,
        IReadOnlyList<Coordinate<TProperty>>? instanceFamily
    )
        where TProperty : class, IReadOnlyProperty
    {
        var graph = fixedInstance switch
        {
            true =>
            [
                new Coordinate<TProperty>(
                    "GraphAddress0",
                    null,
                    graphKeyType,
                    null,
                    null,
                    0,
                    0),
            ],
            _ when instanceFamily is { Count: > 0 } => Name(instanceFamily, "GraphAddress"),
            _ when graphComponents?.Any(component => component.Literal is not null) is true => Name(
                graphComponents,
                "GraphAddress"),
            _ => Physical(graphProperties, graphComponents, "GraphAddress"),
        };

        var owner = ownerComponents?.Any(component => component.Literal is not null) is true
            ? Name(
                ownerComponents
                    .Where(component => component.Property is null
                        || !graphProperties.Contains(component.Property))
                    .ToArray(),
                "OwnerAddress")
            : Physical(
                ownerProperties
                    .Except(graphProperties)
                    .ToArray(),
                ownerComponents,
                "OwnerAddress");

        return new Layout<TProperty>(Array.AsReadOnly(graph), Array.AsReadOnly(owner));

        static Coordinate<TProperty>[] Name(
            IReadOnlyList<Coordinate<TProperty>> components,
            string prefix
        ) => components
            .Select((component, index) => component with
            {
                Name = prefix + index.ToString(CultureInfo.InvariantCulture),
            })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();

        static Coordinate<TProperty>[] Physical(
            IReadOnlyList<TProperty> selected,
            IReadOnlyList<Coordinate<TProperty>>? components,
            string prefix
        ) => selected
            .Select((property, index) =>
                (components?.FirstOrDefault(component => ReferenceEquals(component.Property, property))
                        ?? new Coordinate<TProperty>(
                            string.Empty,
                            property,
                            property.ClrType,
                            null,
                            null,
                            -1,
                            -1)) with
                    {
                        Name = prefix + index.ToString(CultureInfo.InvariantCulture),
                        Physical = true,
                    })

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static GraphMappingException Invalid(
        string message
    ) => new(GraphMappingFailureReason.InvalidManifest, message);

    /// <summary>Retains one ordered address coordinate and its original mapped or literal origin.</summary>
    internal sealed record Coordinate<TProperty>(
        string Name,
        TProperty? Property,
        Type ClrType,
        GraphConstantValue? Literal,
        GraphNativeValueFacts? NativeValue,
        int Slot,
        int Index,
        bool Physical = false
    )
        where TProperty : class, IReadOnlyProperty;

    /// <summary>Preserves the graph tuple before the owner tuple, exactly as the native primary key does.</summary>
    internal sealed record Layout<TProperty>(
        IReadOnlyList<Coordinate<TProperty>> Graph,
        IReadOnlyList<Coordinate<TProperty>> Owner
    )
        where TProperty : class, IReadOnlyProperty;

    /// <summary>Projects the actual declared table for current reads without a writer or lifetime claim.</summary>
    internal sealed record Binding(
        GraphSourceDescriptor? Owner,
        GraphPrivateProofDescriptor Storage,
        GraphSourceDescriptor Source,
        IReadOnlyList<IProperty> Address,
        IReadOnlyList<IProperty> Components,
        IReadOnlyList<OwnerCoordinate> OwnerCoordinates,
        IReadOnlyList<AddressCoordinate> Origins
    );

    /// <summary>Retains every semantic use of one coordinate selected by the existing physical layout.</summary>
    internal sealed record AddressCoordinate(
        IProperty Stored,
        IReadOnlyList<AddressOrigin> Uses
    );

    /// <summary>Preserves the read occurrence and original copied field for one declared use.</summary>
    internal sealed record AddressProjection(
        AddressOrigin Origin,
        bool Reversed,
        IProperty? Property,
        IProperty? CopiedProperty,
        GraphKeyDescriptor? Key,
        GraphKeyComponentDescriptor? Component
    );

    /// <summary>Shares exact stored-coordinate origins without another address layout or native permission.</summary>
    internal abstract record AddressOrigin(IProperty Stored);

    internal sealed record GraphOrigin(
        IProperty Stored,
        GraphKeyDescriptor? Key,
        GraphKeyComponentDescriptor? Component
    ) : AddressOrigin(Stored);

    internal sealed record OwnerPropertyOrigin(
        IProperty Stored,
        IProperty Property
    ) : AddressOrigin(Stored);

    internal sealed record LiteralOrigin(
        IProperty Stored,
        GraphConstantValue Literal
    ) : AddressOrigin(Stored);

    internal sealed record EndpointOrigin(
        IProperty Stored,
        GraphKeyDescriptor Key,
        GraphKeyComponentDescriptor Component
    ) : AddressOrigin(Stored);

    internal sealed record ForeignKeyOrigin(
        IProperty Stored,
        GraphKeyDescriptor Key,
        IProperty Dependent,
        IProperty Principal
    ) : AddressOrigin(Stored);

    internal sealed record EdgeKindOrigin(
        IProperty Stored,
        IProperty Property
    ) : AddressOrigin(Stored);

    /// <summary>Preserves every auxiliary physical key slot, including a reused mapped graph coordinate.</summary>
    internal sealed record OwnerCoordinate(
        IProperty Owner,
        IProperty Stored
    );
}
