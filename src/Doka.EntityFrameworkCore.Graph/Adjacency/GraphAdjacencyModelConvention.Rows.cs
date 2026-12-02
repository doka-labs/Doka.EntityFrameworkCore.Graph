namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphAdjacencyModelConvention
{
    // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
    // that type.
    // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
    private static IConventionEntityType Row(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphAdjacencyTableRole role,
        bool create
    )
    {
        var name = EntityName(definition.Identity, role);
        var table = definition.Declaration.Adjacency!.TablePrefix + role;
        var schema = definition.Declaration.Adjacency.Schema;
        var ownership = GraphIndexOwnership.For(model);
        var entity = model.FindEntityType(name);

        if (entity is not null)
        {
            var owner = ownership.AdjacencyEntities.SingleOrDefault(owned => owned.Entity == entity
                && owned.Definition == definition.Identity
                && owned.Role == role);

            if (entity.ClrType != typeof(Dictionary<string, object>)
                || entity.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName)
                    ?.Value is not string marker
                || marker != name
                || entity.GetTableName() != table
                || entity.GetSchema() != schema
                || (create && owner is null or { HasSnapshot: true, IsUnchanged: false }))
            {
                throw Conflict("An adjacency metadata name or physical table is owned by another model object.");
            }

            return entity;
        }

        if (!create)
        {
            throw Conflict("The finalized adjacency layout is missing an explicitly selected table role.");
        }

        if (model
            .GetEntityTypes()
            .Any(candidate =>
                StringComparer.OrdinalIgnoreCase.Equals(candidate.GetTableName(), table)
                && StringComparer.OrdinalIgnoreCase.Equals(candidate.GetSchema(), schema)))
        {
            throw Conflict("An adjacency physical table address is already owned by another mapping.");
        }

        entity = model.AddEntityType(name, typeof(Dictionary<string, object>))
            ?? throw Conflict("Another convention rejected a selected adjacency table.");

        entity.SetTableName(table);
        entity.SetSchema(schema);
        entity.SetAnnotation(GraphAdjacencyDescriptor.AnnotationName, name);
        ownership.AdjacencyEntities.Add(new GraphIndexOwnership.OwnedAdjacency(entity, definition.Identity, role));

        return entity;
    }

    private static IConventionProperty Property(
        IConventionEntityType entity,
        string name,
        Type type,
        bool nullable,
        bool create
    )
    {
        var property = entity.FindProperty(name);

        if (property is null && create)
        {
            property = entity.AddIndexerProperty(name, type)
                ?? throw Conflict("Another convention rejected a typed adjacency component.");

            property.SetIsNullable(nullable);
            property.SetValueGenerated(ValueGenerated.Never);
        }

        if (property is null
            || property.ClrType != type
            || property.IsNullable != nullable)
        {
            throw Conflict(
                "An adjacency field changed its complete CLR/native nullability binding: "
                + entity.Name
                + "."
                + name
                + "; expected "
                + type.FullName
                + "/"
                + nullable
                + "; actual "
                + property?.ClrType.FullName
                + "/"
                + property?.IsNullable
                + "; creation="
                + create
                + "; fields="
                + string.Join(
                    ",",
                    entity
                        .GetProperties()
                        .Select(actual => actual.Name))
                + ".");
        }

        return property;
    }

    private static ReadOnlyCollection<IConventionProperty>? NarrowAnchor(
        GraphBoundSource node,
        IGraphProviderModelPolicy policy
    )
    {
        var key = node.Key ?? throw Conflict("A compact node reference requires its declared node key.");
        var scope = node.GraphKey?.Properties ?? [];
        var physical = node.EntityType.FindPrimaryKey()
                ?.Properties
            ?? [];

        var local = physical
            .Except(scope)
            .ToArray();

        var identity = GraphIndexPlanner.Tuple(scope, key.Properties);
        var unique = !GraphIndexPlanner.IsFiltered(node)
            || node
                .EntityType
                .GetKeys()
                .Any(candidate => candidate.Properties.All(identity.Contains));

        return local.Length == 1 && unique && Narrow(local[0], policy)
            ? Array.AsReadOnly(local)
            : null;
    }

    private static bool NarrowOriginal(
        GraphBoundAdjacencyOriginal original,
        IGraphProviderModelPolicy policy
    )
    {
        var local = original
            .Physical
            .Except(original.Scope)
            .ToArray();

        return local.Length == 1 && Narrow(local[0], policy);
    }

    private static bool Narrow(
        IConventionProperty property,
        IGraphProviderModelPolicy policy
    )
    {
        var facts = policy.CaptureFixedAddress(property);

        return facts.ProviderClrType == typeof(long) || facts.ProviderClrType == typeof(ulong);
    }

    private static int Position(
        ReadOnlyCollection<IConventionProperty> properties,
        IConventionProperty property
    )
    {
        for (var index = 0; index < properties.Count; index++)
        {
            if (properties[index] == property)
            {
                return index;
            }
        }

        return -1;
    }

    private static StoreObjectIdentifier PhysicalTable(
        IConventionEntityType entity,
        IReadOnlyList<IConventionProperty> properties
    )
    {
        var table = StoreObjectIdentifier.Create(entity, StoreObjectType.Table)
            ?? throw Conflict("A persistent adjacency principal must have an actual native table.");

        return properties.Count == 0 || properties.Any(property => property.GetColumnName(table) is null)
            ? throw Conflict("A native adjacency witness must exist completely at one actual principal table.")
            : table;
    }

    private static void RequirePrincipal(
        IConventionEntityType entity,
        IReadOnlyList<IConventionProperty> properties
    )
    {
        _ = PhysicalTable(entity, properties);

        if (properties.Any(property => property.IsNullable))
        {
            throw Conflict("Adjacency cannot make nullable Host participation columns into required principal keys.");
        }
    }
}
