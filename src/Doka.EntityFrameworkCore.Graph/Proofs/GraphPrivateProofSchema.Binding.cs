namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphPrivateProofSchema
{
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
}
