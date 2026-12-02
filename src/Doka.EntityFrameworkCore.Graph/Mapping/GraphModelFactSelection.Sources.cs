namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelFactSelection
{
    /// <summary>Owns the source footprint once for convention and finalized EF metadata.</summary>
    private static void AddSourceProperties(
        HashSet<IReadOnlyProperty> properties,
        IReadOnlyEntityType metadata,
        IEnumerable<ConsumedKey> keys,
        IEnumerable<IReadOnlyProperty> order,
        IEnumerable<IReadOnlyProperty> roles,
        IReadOnlyProperty? edgeKind,
        IEnumerable<IReadOnlyNavigation> navigations
    )
    {
        properties.UnionWith(PhysicalLocator(metadata));

        foreach (var key in keys)
        {
            properties.UnionWith(key.Mapped);
            properties.UnionWith(key.Dependent);
            properties.UnionWith(key.Principal);
            properties.UnionWith(key.CanonicalPrincipal);
        }

        properties.UnionWith(order);
        properties.UnionWith(roles);

        if (edgeKind is not null)
        {
            properties.Add(edgeKind);
        }

        foreach (var navigation in navigations)
        {
            AddNavigation(properties, navigation);
        }

        AddQueryFilters(properties, metadata);
        properties.UnionWith(ImplicitPresenceProperties(metadata));

        if (metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            // WHY: EF consumes typed-root discrimination even without an explicit Graph filter.
            properties.Add(discriminator);
        }
    }

    /// <summary>Selects instance identity and participation inputs without unrelated proof/data roles.</summary>
    internal static IReadOnlyList<IReadOnlyProperty> ParticipationProperties(
        GraphSourceDescriptor source
    )
    {
        var properties = new HashSet<IReadOnlyProperty>();

        if (source.GraphKey is { } graphKey)
        {
            properties.UnionWith(graphKey.Properties.Select(property => property.Metadata));
        }

        if (source.Key is { } key)
        {
            properties.UnionWith(key.Properties.Select(property => property.Metadata));
        }

        // WHY: Keep ordered index access to collect selected filter properties in their stored role order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.Roles.Count; index++)
        {
            var role = source.Roles[index];

            if (role.Kind is GraphRoleKind.SourceFilter)
            {
                properties.UnionWith(role.Properties.Select(property => property.Metadata));
            }
        }

        AddQueryFilters(properties, source.Metadata);
        properties.UnionWith(ImplicitPresenceProperties(source.Metadata));

        if (source.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            properties.Add(discriminator);
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return Array.AsReadOnly(properties.ToArray());
    }

    /// <summary>Selects the physical address actually consumed by bounded source and writer reads.</summary>
    internal static IReadOnlyList<IReadOnlyProperty> PhysicalLocator(
        IReadOnlyEntityType entity
    ) => entity.FindPrimaryKey()
            ?.Properties
        ?? entity
            .GetKeys()
            .FirstOrDefault()
            ?.Properties
        ?? [];

    private static void AddNavigation(
        HashSet<IReadOnlyProperty> properties,
        IReadOnlyNavigation navigation
    )
    {
        properties.UnionWith(navigation.ForeignKey.Properties);
        properties.UnionWith(navigation.ForeignKey.PrincipalKey.Properties);
    }

    private static void AddQueryFilters(
        HashSet<IReadOnlyProperty> properties,
        IReadOnlyEntityType source
    )
    {
        // WHY: EF applies base-declared and named filters to participation even when no
        // Graph WhereSource role exists. Their actual row inputs share the role-expression reader.
        for (var declaring = source; declaring is not null; declaring = declaring.BaseType)
        {
            foreach (var filter in declaring.GetDeclaredQueryFilters())
            {
                if (filter.Expression is { } expression)
                {
                    var inputs = new GraphExpressionProperties(source, expression.Parameters[0]);
                    inputs.Visit(expression.Body);
                    properties.UnionWith(inputs.Properties);
                }
            }
        }
    }

    private static void AddProof(
        HashSet<IReadOnlyProperty> properties,
        IReadOnlyModel model,
        string entityName
    )
    {
        if (model.FindEntityType(entityName) is { } entity)
        {
            properties.UnionWith(entity.GetProperties());
        }
    }

    /// <summary>Projects lifecycle-specific key metadata into the shared consumed-property rules.</summary>
    private readonly record struct ConsumedKey(
        IEnumerable<IReadOnlyProperty> Mapped,
        IEnumerable<IReadOnlyProperty> Dependent,
        IEnumerable<IReadOnlyProperty> Principal,
        IEnumerable<IReadOnlyProperty> CanonicalPrincipal
    );
}
