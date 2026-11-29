namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Builds complete native requirements from already bound graph roles.</summary>
internal static partial class GraphIndexPlanner
{
    /// <summary>Builds source, proof and adjacency requirements through their dedicated planners.</summary>
    internal static GraphSchemaPlan Plan(
        GraphBoundDefinition definition,
        IGraphProviderModelPolicy policy,
        IReadOnlyList<GraphBoundDefinition>? definitions = null
    ) => new Requirements(definition, policy, definitions).Build();

    internal static GraphSimpleOwnerLayout? SimpleOwnerLayout(
        GraphBoundRole role,
        GraphBoundSource principal
    )
    {
        var key = role.KeyBinding
            ?? throw new GraphMappingException("An owner role must retain its typed key binding.");

        if (key.Properties.Count == 1
            && key.CanonicalPaths is [{ Count: 0 }])
        {
            return null;
        }

        if (key.Components.Count != key.CanonicalPaths.Count)
        {
            throw new GraphMappingException("An owner key must preserve every canonical component path.");
        }

        var kind = Enumerable
            .Range(0, key.CanonicalPaths.Count)
            .Where(index => key.CanonicalPaths[index].Count == 1
                && key
                    .CanonicalPaths[index][0]
                == "Kind")
            .ToArray();

        if (kind.Length != 1
            || principal.SourceKey is not { } first
            || principal.TargetKey is not { } second)
        {
            throw new GraphMappingException("A component owner key must preserve its root edge kind and endpoints.");
        }

        if (key.Components[kind[0]].Property is not { } kindProperty)
        {
            return null;
        }

        var requiresLiteralIntegrity = false;
        var firstProperties = Group("First", first);
        var secondProperties = Group("Second", second);

        return new GraphSimpleOwnerLayout(firstProperties, secondProperties, kindProperty, requiresLiteralIntegrity);

        IReadOnlyList<IConventionProperty> Group(
            string root,
            GraphBoundKey endpoint
        )
        {
            var properties = new List<IConventionProperty>();

            for (var pathIndex = 0; pathIndex < endpoint.CanonicalPaths.Count; pathIndex++)
            {
                var path = endpoint.CanonicalPaths[pathIndex];

                var matches = Enumerable
                    .Range(0, key.CanonicalPaths.Count)
                    .Where(index => key.CanonicalPaths[index].Count > 0
                        && key
                            .CanonicalPaths[index][0]
                        == root
                        && key
                            .CanonicalPaths[index]
                            .Skip(1)
                            .SequenceEqual(path, StringComparer.Ordinal))
                    .ToArray();

                if (matches.Length != 1)
                {
                    throw new GraphMappingException(
                        "An owner endpoint does not preserve its canonical component paths.");
                }

                var ownerComponent = key.Components[matches[0]];
                var principalComponent = endpoint.Components[pathIndex];

                if (principalComponent.Property is not null
                    && ownerComponent.Property is { } property)
                {
                    properties.Add(property);
                }
                else if (principalComponent.Literal is not { } literal
                    || ownerComponent.Literal != literal)
                {
                    requiresLiteralIntegrity = true;
                }
            }

            if (key.CanonicalPaths.Count(path => path.Count > 0 && path[0] == root) != endpoint.Components.Count)
            {
                throw new GraphMappingException("An owner endpoint contains an unknown canonical component.");
            }

            return properties.AsReadOnly();
        }
    }

    internal static IReadOnlyList<IConventionProperty> CanonicalEndpointProperties(
        GraphBoundKey endpoint
    ) => endpoint.BindingKind == GraphEndpointBindingKind.PrincipalJoin
        ? endpoint.CanonicalPrincipalKey ?? []
        : endpoint.Properties;

    private static bool OwnsWholeTable(
        GraphBoundSource source,
        IReadOnlyList<GraphBoundDefinition>? definitions
    )
    {
        if (!source.GraphOwned
            || definitions is null
            || StoreObjectIdentifier.Create(source.EntityType, StoreObjectType.Table) is not { } table
            || source
                .EntityType
                .GetMappingFragments(StoreObjectType.Table)
                .Any())
        {
            return false;
        }

        var owningDefinition = definitions.FirstOrDefault(definition => definition.Sources.Contains(source));

        if (owningDefinition is null
            || owningDefinition
                .Sources
                .Where(item => item.Kind == GraphSourceKind.Instance)
                .Any(HasPopulationFilter))
        {
            return false;
        }

        for (var current = source; current is not null; current = current.Owner)
        {
            if (HasPopulationFilter(current))
            {
                return false;
            }
        }

        return definitions
                .SelectMany(definition => definition.Sources)
                .Count(item => MapsTable(item.EntityType))
            == 1
            && source
                .EntityType
                .Model
                .GetEntityTypes()
                .Count(MapsTable)
            == 1;

        bool MapsTable(
            IReadOnlyEntityType entity
        ) => StoreObjectIdentifier.Create(entity, StoreObjectType.Table) == table
            || entity
                .GetMappingFragments(StoreObjectType.Table)
                .Any(fragment => fragment.StoreObject == table);
    }

    private static bool HasPopulationFilter(
        GraphBoundSource source
    )
    {
        if (IsFiltered(source))
        {
            return true;
        }

        for (var entity = source.EntityType; entity is not null; entity = entity.BaseType)
        {
            if (entity.GetDeclaredQueryFilters()
                    .Count
                != 0)
            {
                return true;
            }
        }

        return false;
    }

    private static bool CongruentAliases(
        List<IConventionProperty> first,
        List<IConventionProperty> second
    )
    {
        if (first.Count != second.Count)
        {
            return false;
        }

        for (var left = 0; left < first.Count; left++)
        {
            for (var right = 0; right < left; right++)
            {
                if (first[left] == first[right] != (second[left] == second[right]))
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal static bool IsFiltered(
        GraphBoundSource source
    ) => source.Roles.Any(role => role.Kind == GraphRoleKind.SourceFilter);

    private static bool HasJoinBackedIdentity(
        GraphBoundDefinition definition,
        GraphBoundSource source
    ) => source.Kind == GraphSourceKind.Edge
        && !definition.IsMultigraph
        && (source.SourceKey?.BindingKind == GraphEndpointBindingKind.PrincipalJoin
            || source.TargetKey?.BindingKind == GraphEndpointBindingKind.PrincipalJoin);

    internal static IReadOnlyList<IConventionProperty> CanonicalIdentity(
        GraphBoundDefinition definition,
        GraphBoundSource source
    ) => HasJoinBackedIdentity(definition, source)
        ? Array.AsReadOnly(
            (source.SourceKey?.CanonicalPrincipalKey ?? source.SourceKey?.Properties ?? [])
            .Concat(source.TargetKey?.CanonicalPrincipalKey ?? source.TargetKey?.Properties ?? [])
            .Concat(
                source.EdgeKind is { } kind
                    ? [kind]
                    : [])

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray())
        : Identity(definition, source);

    private static IReadOnlyList<IConventionProperty> Identity(
        GraphBoundDefinition definition,
        GraphBoundSource source
    ) => source.Kind switch
    {
        GraphSourceKind.Instance => [],
        GraphSourceKind.Node or GraphSourceKind.HostNode => source.Key?.Properties ?? [],
        GraphSourceKind.Edge when definition.IsMultigraph => source.Key?.Properties ?? [],
        GraphSourceKind.Edge => Tuple(
            source.SourceKey?.Properties ?? [],
            source.TargetKey?.Properties ?? [],
            source.EdgeKind is { } kind
                ? [kind]
                : []),
        GraphSourceKind.Recurrence => source.Roles
                .FirstOrDefault(role => role.Kind == GraphRoleKind.RecurrenceRuleKey)
                ?.Properties
            ?? [],
        _ => [],
    };

    internal static IReadOnlyList<IConventionProperty> Tuple(
        params IEnumerable<IConventionProperty>[] parts
    ) => Array.AsReadOnly(
        parts
            .SelectMany(part => part)
            .Distinct()

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());

    internal static bool HasPrincipalKey(
        GraphProviderModelFacts facts,
        IConventionEntityType entity,
        IReadOnlyList<IConventionProperty> properties
    ) => entity
        .GetKeys()
        .Any(key => key.Properties.SequenceEqual(properties)
            && properties.All(property => !property.IsNullable)
            && facts.Indexes.Any(native => native.IsPrincipalKey
                && StringComparer.Ordinal.Equals(native.EntityName, entity.Name)
                && StringComparer.Ordinal.Equals(native.Name, GraphIndexOwnership.KeyFactName(entity, key))
                && native is { HasPrefixLengths: false, HasUnsupportedOptions: false }));

    private static void AddOrderedIndex(
        List<GraphIndexRequirement> indexes,
        GraphBoundSource source,
        IReadOnlyList<IConventionProperty> leading,
        IReadOnlyList<IConventionProperty> identity,
        string purpose
    )
    {
        var properties = leading.ToList();
        var directions = Enumerable
            .Repeat(false, properties.Count)
            .ToList();

        // WHY: Keep ordered index access to append missing order and identity coordinates in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var orderIndex = 0; orderIndex < source.Order.Count; orderIndex++)
        {
            var order = source.Order[orderIndex];

            if (!properties.Contains(order.Property))
            {
                properties.Add(order.Property);
                directions.Add(order.Descending);
            }
        }

        // WHY: Keep ordered index access to append missing order and identity coordinates in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var identityIndex = 0; identityIndex < identity.Count; identityIndex++)
        {
            var property = identity[identityIndex];

            if (!properties.Contains(property))
            {
                properties.Add(property);
                directions.Add(false);
            }
        }

        GraphIndexRequirement.AddTo(
            indexes,
            source.EntityType,
            properties.AsReadOnly(),
            directions.AsReadOnly(),
            false,
            true,
            purpose);
    }
}
