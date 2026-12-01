namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphConstraintReconciler
{
    /// <summary>Preserves the planned principal-key requirement order.</summary>
    private static void ReconcilePrincipalKeys(
        GraphSchemaPlan plan,
        HashSet<IConventionKey> retainedKeys
    )
    {
        // WHY: Keep ordered index access to reconcile native keys and foreign keys in plan order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var keyIndex = 0; keyIndex < plan.Keys.Count; keyIndex++)
        {
            var requirement = plan.Keys[keyIndex];

            var key = PrincipalKey(
                plan,
                requirement.EntityType,
                requirement.Properties,
                requirement.CreateWhenMissing,
                requirement.IsPrimary);

            if (key is not null)
            {
                retainedKeys.Add(key);
            }
        }
    }

    /// <summary>Reconciles complete native relationships before private proof storage.</summary>
    private static void ReconcileForeignKeys(
        GraphSchemaPlan plan,
        GraphIndexOwnership.Ownership ownership,
        HashSet<IConventionKey> retainedKeys,
        HashSet<IConventionForeignKey> retainedForeignKeys
    )
    {
        // WHY: Keep ordered index access to reconcile native keys and foreign keys in plan order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var foreignKeyIndex = 0; foreignKeyIndex < plan.ForeignKeys.Count; foreignKeyIndex++)
        {
            var requirement = plan.ForeignKeys[foreignKeyIndex];

            var principal = PrincipalKey(
                plan,
                requirement.PrincipalEntityType,
                requirement.PrincipalProperties,
                requirement.CreateWhenMissing);

            if (principal is null)
            {
                continue;
            }

            var existing = requirement.EntityType.FindForeignKey(
                requirement.Properties,
                principal,
                requirement.PrincipalEntityType);

            if (existing is null
                && requirement.CreateWhenMissing)
            {
                // WHY: These complete tuples are mapping requirements. Convention-strength components
                // let EF rediscover different shadow properties for the optional generation fences.
                existing = requirement.EntityType.AddForeignKey(
                        requirement.Properties,
                        principal,
                        requirement.PrincipalEntityType,
                        setComponentConfigurationSource: true,
                        fromDataAnnotation: true)
                    ?? throw Conflict("Another convention rejected a complete scoped graph foreign key.");

                EnsureRelationship(existing, requirement.Properties, principal, requirement.PrincipalEntityType);
                if (existing.Builder.OnDelete(requirement.DeleteBehavior, fromDataAnnotation: true) is null)
                {
                    throw Conflict("Another convention rejected the graph-owned delete behavior.");
                }

                existing.SetConstraintName(
                    GraphIndexOwnership.CreateName(
                        "DGFK_",
                        requirement.EntityType,
                        requirement.Properties)
                    + "_"
                    + StablePrincipalSuffix(
                        requirement.PrincipalEntityType,
                        requirement.PrincipalProperties));

                ownership.ForeignKeys.Add(new GraphIndexOwnership.OwnedForeignKey(existing, plan.Definition.Identity));
            }

            if (existing is not null)
            {
                if (requirement.EntityType.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName) is not null
                    && existing.DeleteBehavior != requirement.DeleteBehavior)
                {
                    throw Conflict("An existing adjacency relationship has incompatible delete behavior.");
                }

                retainedForeignKeys.Add(existing);
                retainedKeys.Add(principal);
                ownership
                    .ForeignKeys
                    .FirstOrDefault(owned => owned.Key == existing)
                    ?.Definitions
                    .Add(plan.Definition.Identity);
            }
        }
    }

    private static IConventionKey? PrincipalKey(
        GraphSchemaPlan plan,
        IConventionEntityType entity,
        IReadOnlyList<IConventionProperty> properties,
        bool createWhenMissing,
        bool isPrimary = false
    )
    {
        var existing = entity.FindKey(properties);

        if (existing is not null)
        {
            if (isPrimary && !existing.IsPrimaryKey())
            {
                if (entity.FindPrimaryKey() is not null)
                {
                    throw Conflict("An adjacency primary tuple conflicts with an existing primary key.");
                }

                existing = entity.SetPrimaryKey(properties)
                    ?? throw Conflict("Another convention rejected an adjacency primary key.");
            }

            var facts = plan.Policy.Capture(plan.Definition);

            if (!GraphIndexPlanner.HasPrincipalKey(facts, entity, properties))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.NativeFacetUnsupported,
                    "An existing principal key has unqualified native uniqueness facets.");
            }

            GraphIndexOwnership
                .For(entity.Model)
                .Keys
                .FirstOrDefault(owned => owned.Key == existing)
                ?.Definitions
                .Add(plan.Definition.Identity);

            return existing;
        }

        if (!createWhenMissing)
        {
            return null;
        }

        if (isPrimary && entity.FindPrimaryKey() is not null)
        {
            throw Conflict("A selected adjacency primary key cannot replace an existing primary tuple.");
        }

        if (properties.Count == 0
            || properties.Any(property => property.IsNullable))
        {
            throw Conflict("A native graph identity requires a complete non-null principal tuple.");
        }

        GraphIndexReconciler.EnsurePhysicalTuple(entity, properties);

        // WHY: EF rejects referenced convention alternate keys containing shadow properties, including explicit roles.
        var key = isPrimary
            ? entity.SetPrimaryKey(properties)
            : entity.AddKey(properties, fromDataAnnotation: properties.Any(property => property.IsShadowProperty()));

        key = key
            ?? throw Conflict("Another convention rejected a graph principal key.");

        key.SetName(
            GraphIndexOwnership.CreateName(
                isPrimary
                    ? "DGPK_"
                    : "DGAK_",
                entity,
                properties));

        GraphIndexOwnership
            .For(entity.Model)
            .Keys
            .Add(
                new GraphIndexOwnership.OwnedKey(
                    key,
                    plan.Definition.Identity));

        return key;
    }

    private static IConventionProperty AddAddress(
        IConventionEntityType entity,
        string name,
        Type clrType
    )
    {
        var property = entity.AddIndexerProperty(name, clrType)
            ?? throw Conflict("Another convention rejected a private proof property.");

        property.SetIsNullable(false);

        // WHY: Graph writes every address explicitly. At convention level, EF key conventions later turn a sole
        // integer key into an identity column (SQL Server IDENTITY, PostgreSQL GENERATED BY DEFAULT AS IDENTITY),
        // which SQL Server rejects for explicit inserts. An explicit source keeps the address value-generated never.
        property.SetValueGenerated(ValueGenerated.Never, fromDataAnnotation: true);

        return property;
    }

    private static void EnsureRelationship(
        IConventionForeignKey foreignKey,
        IReadOnlyList<IConventionProperty> properties,
        IConventionKey principalKey,
        IConventionEntityType principal
    )
    {
        if (!foreignKey.IsInModel
            || !foreignKey.Properties.SequenceEqual(properties)
            || foreignKey.PrincipalKey != principalKey
            || foreignKey.PrincipalEntityType != principal)
        {
            throw Conflict("Another convention replaced a required graph foreign-key component tuple.");
        }
    }

    private static string StablePrincipalSuffix(
        IConventionEntityType principal,
        IReadOnlyList<IConventionProperty> properties
    ) => GraphIndexOwnership
        .CreateName(string.Empty, principal, properties)[..12];
}
