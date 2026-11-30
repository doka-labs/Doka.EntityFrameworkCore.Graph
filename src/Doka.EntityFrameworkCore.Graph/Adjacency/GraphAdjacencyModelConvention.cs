namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Creates selected typed row shells inside the existing compiler, before its single schema plan.</summary>
internal static partial class GraphAdjacencyModelConvention
{
    internal static string EntityName(
        string identity,
        GraphAdjacencyTableRole role
    ) => "Doka:Graph:Adjacency:"
        + identity.Length.ToString(CultureInfo.InvariantCulture)
        + ":"
        + identity
        + ":"
        + role;

    internal static GraphBoundAdjacency? Bind(
        GraphBoundDefinition definition
    )
    {
        if (definition.Declaration.Adjacency is not { } declaration)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(declaration.TablePrefix)
            || (declaration.Schema is not null && string.IsNullOrWhiteSpace(declaration.Schema)))
        {
            throw Conflict("Selected adjacency requires an explicit nonempty table prefix and valid schema.");
        }

        var allNodes = definition
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .OrderBy(source => source.Path, StringComparer.Ordinal)
            .ToArray();

        var nodes = allNodes
            .Where((source, index) => allNodes
                .Take(index)
                .All(previous =>
                    !(previous.EntityType == source.EntityType
                        && SameKey(previous.GraphKey, source.GraphKey)
                        && SameKey(previous.Key, source.Key))))
            .ToArray();

        for (var index = 0; index < nodes.Length; index++)
        {
            for (var other = index + 1; other < nodes.Length; other++)
            {
                var left = nodes[index].Key!;
                var right = nodes[other].Key!;

                if (left
                    .Components
                    .Where(component => component.Literal is not null)
                    .All(component =>
                        !(right.Components[component.Index].Literal is { } literal && component.Literal != literal)))
                {
                    throw Conflict("Distinct endpoint populations require a closed disjoint canonical selection.");
                }
            }
        }

        var scope = nodes[0].GraphKey?.Components ?? [];
        var nodeKey = nodes[0].Key ?? throw Conflict("Adjacency needs the complete existing node identity.");
        List<GraphBoundAdjacencyEndpoint> endpoints = [];

        for (var index = 0; index < nodes.Length; index++)
        {
            var node = nodes[index];
            var key = node.Key ?? throw Conflict("A node source lost its canonical key binding.");
            var localScope = node.GraphKey?.Properties ?? [];
            var physical = node.EntityType.FindPrimaryKey()
                    ?.Properties
                ?? throw Conflict("An adjacency node witness requires its actual physical primary key.");

            var principal = GraphIndexPlanner.Tuple(GraphIndexPlanner.Tuple(localScope, key.Properties), physical);
            RequirePrincipal(node.EntityType, principal);
            endpoints.Add(
                new GraphBoundAdjacencyEndpoint(index + 1, node, localScope, principal)
                {
                    SelectedKind = key.Components.FirstOrDefault(component => component.Path is ["Kind"])
                        ?.Literal,
                });
        }

        var originals = BindOriginals(definition);

        return new GraphBoundAdjacency(
            definition,
            declaration,
            scope,
            nodeKey.Components,
            originals,
            endpoints.AsReadOnly(),
            declaration.CompactNodes,
            declaration.CompactOriginals);
    }

    /// <summary>Groups physical originals and preserves their complete declared witness keys.</summary>
    private static ReadOnlyCollection<GraphBoundAdjacencyOriginal> BindOriginals(
        GraphBoundDefinition definition
    )
    {
        List<List<GraphBoundSource>> originalGroups = [];

        foreach (var source in definition
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Edge)
            .OrderBy(
                source => PhysicalTable(
                        source.EntityType,
                        source.EntityType.FindPrimaryKey()
                            ?.Properties
                        ?? [])
                    .Schema,
                StringComparer.Ordinal)
            .ThenBy(source => source.EntityType.GetTableName(), StringComparer.Ordinal)
            .ThenBy(source => source.Path, StringComparer.Ordinal))
        {
            var group = originalGroups.FirstOrDefault(group => SameOriginal(group[0], source));

            if (group is null)
            {
                originalGroups.Add([source]);
            }
            else
            {
                group.Add(source);
            }
        }

        var originals = new List<GraphBoundAdjacencyOriginal>(originalGroups.Count);

        for (var index = 0; index < originalGroups.Count; index++)
        {
            var group = originalGroups[index];
            var source = group[0];
            var physical = source.EntityType.FindPrimaryKey()
                    ?.Properties
                ?? throw Conflict("An original witness requires its existing physical primary key.");

            var localScope = source.GraphKey?.Properties ?? [];
            var logical = definition.IsMultigraph
                ? source.Key?.Properties ?? []
                : [];

            var principal = GraphIndexPlanner.Tuple(GraphIndexPlanner.Tuple(localScope, logical), physical);
            RequirePrincipal(source.EntityType, principal);
            originals.Add(
                new GraphBoundAdjacencyOriginal(
                    index + 1,
                    group.AsReadOnly(),
                    PhysicalTable(source.EntityType, principal),
                    localScope,
                    logical,
                    physical,
                    principal));
        }

        return originals.AsReadOnly();
    }

    internal static void Apply(
        IConventionModel model,
        IReadOnlyList<GraphBoundDefinition> definitions,
        IGraphProviderModelPolicy? policy,
        bool create = true
    )
    {
        // WHY: Convention phases follow definition order, including retirement before a later definition is applied.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];

            if (definition.Adjacency is not { } adjacency)
            {
                if (create)
                {
                    Retire(model, definition.Identity);
                }

                continue;
            }

            if (policy is null)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.NativeFacetUnsupported,
                    "Adjacency requires an actual provider policy for every native CHECK and component.");
            }

            new Application(model, definition, adjacency, policy, create).Apply();
        }
    }

    internal static void Seal(
        GraphBoundAdjacency adjacency
    )
    {
        var model = adjacency.Definition.Sources[0].EntityType.Model;

        foreach (var owned in GraphIndexOwnership
            .For(model)
            .AdjacencyEntities
            .Where(owned =>
                owned.Definition == adjacency.Definition.Identity))
        {
            owned.Seal();
        }
    }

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

    private static bool SameOriginal(
        GraphBoundSource first,
        GraphBoundSource second
    )
    {
        var firstKey = first.EntityType.FindPrimaryKey()
                ?.Properties
            ?? [];

        var secondKey = second.EntityType.FindPrimaryKey()
                ?.Properties
            ?? [];

        if (PhysicalTable(first.EntityType, firstKey) != PhysicalTable(second.EntityType, secondKey)
            || !firstKey
                .Select(property => (property.GetColumnName(), property.ClrType))
                .SequenceEqual(secondKey.Select(property => (property.GetColumnName(), property.ClrType)))
            || first.GraphOwned != second.GraphOwned
            || !SameKey(first.GraphKey, second.GraphKey)
            || !SameKey(first.Key, second.Key)
            || !SameKey(first.SourceKey, second.SourceKey)
            || !SameKey(first.TargetKey, second.TargetKey)
            || first.EdgeKind?.GetColumnName() != second.EdgeKind?.GetColumnName())
        {
            return false;
        }

        var firstRoles = first
            .Roles
            .Where(role => role.Kind is not GraphRoleKind.SourceFilter)
            .ToArray();

        var secondRoles = second
            .Roles
            .Where(role => role.Kind is not GraphRoleKind.SourceFilter)
            .ToArray();

        if (firstRoles.Length != secondRoles.Length)
        {
            throw Conflict("Aliases of one original must retain congruent data and feature authorities.");
        }

        for (var index = 0; index < firstRoles.Length; index++)
        {
            var left = firstRoles[index];
            var right = secondRoles[index];

            if (left.Kind != right.Kind
                || left.Name != right.Name
                || left.Flags != right.Flags
                || left.ValueType != right.ValueType
                || !GraphDeclarationMerge.Equivalent(
                    left.Expression,
                    right.Expression)
                || !GraphDeclarationMerge.Equivalent(left.Constant, right.Constant))
            {
                throw Conflict("Aliases of one original have incompatible data or feature authority.");
            }
        }

        return true;
    }

    private static bool SameKey(
        GraphBoundKey? first,
        GraphBoundKey? second
    ) => first is null
        ? second is null
        : second is not null
        && first.CanonicalType == second.CanonicalType
        && first.BindingKind == second.BindingKind
        && first
            .Properties
            .Select(property => property.GetColumnName())
            .SequenceEqual(second.Properties.Select(property => property.GetColumnName()))
        && first
            .CanonicalPaths
            .Select(path => string.Join(".", path))
            .SequenceEqual(second.CanonicalPaths.Select(path => string.Join(".", path)))
        && first
            .Components
            .Select(component => component.Literal)
            .SequenceEqual(second.Components.Select(component => component.Literal))
        && (first.PrincipalKey ?? [])
        .Select(property => (property.GetColumnName(), property.ClrType))
        .SequenceEqual((second.PrincipalKey ?? []).Select(property => (property.GetColumnName(), property.ClrType)))
        && (first.CanonicalPrincipalKey ?? [])
        .Select(property => (property.GetColumnName(), property.ClrType))
        .SequenceEqual(
            (second.CanonicalPrincipalKey ?? [])
            .Select(property => (property.GetColumnName(), property.ClrType)));

    private static void Retire(
        IConventionModel model,
        string definition
    )
    {
        var ownership = GraphIndexOwnership.For(model);
        var previous = ownership
            .AdjacencyEntities
            .Where(owned => owned.Definition == definition)
            .ToArray();

        var removable = previous
            .Where(owned => owned.IsUnchanged)
            .ToArray();

        while (true)
        {
            var entities = removable
                .Select(owned => owned.Entity)
                .ToHashSet();

            var next = removable
                .Where(owned => owned
                    .Entity
                    .GetReferencingForeignKeys()
                    .All(key => entities.Contains(key.DeclaringEntityType)))
                .ToArray();

            if (next.Length == removable.Length)
            {
                break;
            }

            removable = next;
        }

        var retained = previous
            .Except(removable)
            .Select(owned => owned.Entity)
            .ToHashSet();

        // WHY: A Host-adopted table includes its retained physical relationships. Transfer
        // ownership rather than later deleting its keys/indexes through another reconciler.
        ownership.Indexes.RemoveAll(owned => retained.Contains(owned.Index.DeclaringEntityType));
        ownership.Keys.RemoveAll(owned => retained.Contains(owned.Key.DeclaringEntityType));
        ownership.ForeignKeys.RemoveAll(owned => retained.Contains(owned.Key.DeclaringEntityType)
            || retained.Contains(owned.Key.PrincipalEntityType));

        ownership.AdjacencyChecks.RemoveAll(owned => retained.Contains(owned.Check.EntityType));

        foreach (var entity in retained)
        {
            if (entity.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName) is { Value: string name } marker
                && name == entity.Name
                && marker.GetConfigurationSource() is ConfigurationSource.Convention)
            {
                entity.RemoveAnnotation(GraphAdjacencyDescriptor.AnnotationName);
            }
        }

        foreach (var owned in removable)
        {
            foreach (var key in owned
                .Entity
                .GetReferencingForeignKeys()
                .ToArray())
            {
                key.DeclaringEntityType.RemoveForeignKey(key);
            }
        }

        foreach (var owned in removable)
        {
            model.RemoveEntityType(owned.Entity);
            ownership.AdjacencyEntities.Remove(owned);
        }

        ownership.AdjacencyEntities.RemoveAll(owned => owned.Definition == definition);
    }

    private static GraphMappingException Conflict(
        string message
    ) => new(GraphMappingFailureReason.SchemaConflict, message);
}
