namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphPrivateProofSchema
{
    /// <summary>Projects declared keys through one already validated physical proof address.</summary>
    private readonly struct KeyProjection
    {
        private readonly GraphModelDescriptor _definition;
        private readonly IEntityType _metadata;
        private readonly GraphSourceDescriptor? _owner;
        private readonly Coordinate<IProperty>[] _coordinates;
        private readonly IProperty[] _address;
        private readonly Dictionary<IProperty, IProperty> _properties;

        internal KeyProjection(
            GraphModelDescriptor definition,
            IEntityType metadata,
            GraphSourceDescriptor? owner,
            Coordinate<IProperty>[] coordinates,
            IProperty[] address,
            Dictionary<IProperty, IProperty> properties
        )
        {
            _definition = definition;
            _metadata = metadata;
            _owner = owner;
            _coordinates = coordinates;
            _address = address;
            _properties = properties;
        }

        /// <summary>Projects the declared source roles through the validated physical proof address.</summary>
        internal GraphSourceDescriptor Source(
            GraphKeyDescriptor? template,
            bool simple
        )
        {
            var graphKey = template is null
                ? new GraphKeyDescriptor(
                    _definition.GraphKeyType,
                    [Property(_address[0])],
                    null,
                    null,
                    null,
                    canonicalPaths: [Array.Empty<string>()])
                : Remap(template, 0);

            return new GraphSourceDescriptor(
                _owner?.Path ?? "$instance",
                _metadata,
                _owner?.Kind ?? GraphSourceKind.Instance,
                true,
                null,
                graphKey,
                _owner?.Key is { } key
                    ? Remap(key, 1)
                    : null,
                simple && _owner?.SourceKey is { } from
                    ? Remap(from, 2)
                    : null,
                simple && _owner?.TargetKey is { } to
                    ? Remap(to, 3)
                    : null,
                simple && _owner?.EdgeKind is { } edgeKind
                    ? Property(MapProperty(edgeKind.Metadata))
                    : null,
                [],
                _owner
                    ?.Roles
                    .Where(role => role.Kind is GraphRoleKind.EdgeKind)
                    .ToArray()
                ?? [],
                null,
                []);
        }

        /// <summary>Maps each declared property in order through its validated physical address coordinate.</summary>
        private GraphPropertyDescriptor[] ProjectProperties(
            IReadOnlyList<GraphPropertyDescriptor> source
        )
        {
            var result = new GraphPropertyDescriptor[source.Count];

            for (var index = 0; index < source.Count; index++)
            {
                result[index] = Property(MapProperty(source[index].Metadata));
            }

            return result;
        }

        /// <summary>Attaches only captured native facts belonging to the actual private property.</summary>
        private GraphPropertyDescriptor Property(
            IProperty property
        )
        {
            var metadata = _metadata;

            return new GraphPropertyDescriptor(
                property,
                _definition
                    .NativeFacts
                    ?.Properties
                    .Where(fact => fact.EntityName == metadata.Name && fact.PropertyName == property.Name)
                    .ToArray()
                ?? []);
        }

        /// <summary>Requires an exact mapped physical owner-coordinate counterpart.</summary>
        internal IProperty MapProperty(
            IProperty property
        ) => _properties.TryGetValue(property, out var mapped)
            ? mapped
            : throw Invalid("A private proof projection lost an actual physical owner coordinate.");

        /// <summary>Preserves canonical key shape and joined endpoint metadata through private storage.</summary>
        private GraphKeyDescriptor Remap(
            GraphKeyDescriptor declaredKey,
            int slot
        )
        {
            var coordinates = _coordinates;

            var components = new GraphKeyComponentDescriptor[declaredKey.Components.Count];
            var joined = declaredKey.BindingKind is GraphEndpointBindingKind.PrincipalJoin
                && !declaredKey.Components.All(component => Array.Exists(
                    coordinates,
                    coordinate => coordinate.Slot == slot
                        && coordinate.Index == component.Index));

            for (var index = 0; index < components.Length; index++)
            {
                var component = declaredKey.Components[index];

                if (joined)
                {
                    components[index] = component;
                    continue;
                }

                components[index] = RemapComponent(coordinates, component, index, slot);
            }

            return new GraphKeyDescriptor(
                declaredKey.CanonicalType,
                joined
                    ? ProjectProperties(declaredKey.Properties)
                    : components
                        .Select(component => component.Property!)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray(),
                null,
                declaredKey.Split,
                declaredKey.Compose,
                joined
                    ? declaredKey.NavigationName
                    : null,
                joined
                    ? declaredKey.PrincipalEntityName
                    : null,
                joined
                    ? GraphEndpointBindingKind.PrincipalJoin
                    : GraphEndpointBindingKind.Direct,
                joined
                    ? ProjectProperties(declaredKey.DependentForeignKey)
                    : [],
                joined
                    ? declaredKey.PrincipalKey
                    : [],
                joined
                    ? declaredKey.CanonicalPrincipalKey
                    : [],
                joined
                    ? declaredKey.PrincipalSourcePath
                    : null,
                declaredKey.CanonicalPaths,
                components);
        }

        /// <summary>Maps one direct key coordinate onto its private address column or owner property.</summary>
        private GraphKeyComponentDescriptor RemapComponent(
            Coordinate<IProperty>[] coordinates,
            GraphKeyComponentDescriptor component,
            int index,
            int slot
        )
        {
            var position = Array.FindIndex(
                coordinates,
                coordinate => coordinate.Slot == slot
                    && coordinate.Index == index);

            if (position < 0
                && component.Property is null
                && slot is 2 or 3
                && _owner?.Key is { } simpleKey)
            {
                var prefix = slot == 2
                    ? nameof(SimpleEdgeKey<>.First)
                    : nameof(SimpleEdgeKey<>.Second);

                var original = simpleKey.Components.Single(candidate =>
                    candidate.Path.Count == component.Path.Count + 1
                    && candidate.Path[0] == prefix
                    && candidate
                        .Path
                        .Skip(1)
                        .SequenceEqual(component.Path));

                position = Array.FindIndex(
                    coordinates,
                    coordinate => coordinate.Slot == 1
                        && coordinate.Index == original.Index);
            }

            var mapped = true switch
            {
                _ when position >= 0 => _address[position],
                _ when component.Property is { } originalProperty => MapProperty(originalProperty.Metadata),
                _ => throw Invalid("A private proof projection lost a declared literal owner coordinate."),
            };

            return new GraphKeyComponentDescriptor(
                index,
                component.Path,
                component.ClrType,
                Property(mapped),
                null);
        }
    }
}
