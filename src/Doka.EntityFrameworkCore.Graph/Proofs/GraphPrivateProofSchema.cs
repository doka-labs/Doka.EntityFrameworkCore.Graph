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
