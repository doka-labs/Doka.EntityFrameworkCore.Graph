namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphPrivateProofSchema
{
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
}
