namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reconciles physical principal keys, scoped relationships and explicitly owned proof storage.</summary>
internal static partial class GraphConstraintReconciler
{
    [UsedImplicitly]
    private static readonly ConditionalWeakTable<IConventionModel, List<OwnedKindCheck>> s_kindChecks = new();

    internal static void Release(
        IModel model
    )
    {
        if (model is IConventionModel source)
        {
            s_kindChecks.Remove(source);
        }
    }

    internal static void Reconcile(
        GraphSchemaPlan plan
    )
    {
        var model = plan.Definition.Sources.Count == 0
            ? null
            : plan.Definition.Sources[0].EntityType.Model;

        if (model is null)
        {
            return;
        }

        var ownership = GraphIndexOwnership.For(model);
        ownership.Keys.RemoveAll(owned => !owned.IsUnchanged);
        ownership.ForeignKeys.RemoveAll(owned => !owned.IsUnchanged);
        var retainedKeys = new HashSet<IConventionKey>();
        var retainedForeignKeys = new HashSet<IConventionForeignKey>();

        ReconcilePrincipalKeys(plan, retainedKeys);
        ReconcileForeignKeys(plan, ownership, retainedKeys, retainedForeignKeys);

        // WHY: Keep ordered index access to reconcile native keys and foreign keys in plan order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var proofIndex = 0; proofIndex < plan.PrivateProofs.Count; proofIndex++)
        {
            var proof = plan.PrivateProofs[proofIndex];

            ReconcileProof(plan, proof, ownership, retainedKeys, retainedForeignKeys);
        }

        ReconcileKindChecks(plan, model);
        ReconcileAdjacencyChecks(plan, ownership);

        foreach (var owned in ownership.ForeignKeys.ToArray())
        {
            if (!retainedForeignKeys.Contains(owned.Key))
            {
                owned.Definitions.Remove(plan.Definition.Identity);
            }

            if (owned.Definitions.Count == 0
                && owned.IsUnchanged)
            {
                owned.Key.DeclaringEntityType.RemoveForeignKey(owned.Key);
                ownership.ForeignKeys.Remove(owned);
            }
        }

        foreach (var owned in ownership.Keys.ToArray())
        {
            if (!retainedKeys.Contains(owned.Key))
            {
                owned.Definitions.Remove(plan.Definition.Identity);
            }

            if (owned.Definitions.Count == 0
                && owned.IsUnchanged
                && !owned.Key.IsPrimaryKey()
                && !owned
                    .Key
                    .GetReferencingForeignKeys()
                    .Any())
            {
                owned.Key.DeclaringEntityType.RemoveKey(owned.Key);
                ownership.Keys.Remove(owned);
            }
        }
    }

    internal static string ProofEntityName(
        GraphBoundDefinition definition,
        GraphBoundSource? source
    ) => ProofEntityName(definition.Identity, source?.Path);

    internal static string ProofEntityName(
        string identity,
        string? sourcePath
    ) => "Doka:Graph:Proof:"
        + identity.Length.ToString(CultureInfo.InvariantCulture)
        + ":"
        + identity
        + ":"
        + (sourcePath ?? "$instance");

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

    private static void ReconcileKindChecks(
        GraphSchemaPlan plan,
        IConventionModel model
    )
    {
        var owned = s_kindChecks.GetValue(model, _ => []);
        owned.RemoveAll(item => !item.IsUnchanged);
        var retained = new HashSet<IConventionCheckConstraint>();

        // WHY: Keep ordered index access to validate and install kind checks in plan order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var checkIndex = 0; checkIndex < plan.KindChecks.Count; checkIndex++)
        {
            var requirement = plan.KindChecks[checkIndex];

            var name = GraphIndexOwnership.CreateName("DGCK_", requirement.EntityType, [requirement.Property])
                + "_"
                + requirement.Kind;

            var check = requirement.EntityType.FindCheckConstraint(name);

            if (check is not null
                && !StringComparer.Ordinal.Equals(check.Sql, requirement.Sql))
            {
                throw Conflict("An existing check conflicts with the complete canonical owner kind.");
            }

            if (check is null)
            {
                check = requirement.EntityType.AddCheckConstraint(name, requirement.Sql)
                    ?? throw Conflict("Another convention rejected a canonical owner-kind check.");

                owned.Add(new OwnedKindCheck(check, requirement.Sql, plan.Definition.Identity));
            }

            retained.Add(check);
            owned
                .FirstOrDefault(item => item.Check == check)
                ?.Definitions
                .Add(plan.Definition.Identity);
        }

        foreach (var item in owned.ToArray())
        {
            if (!retained.Contains(item.Check))
            {
                item.Definitions.Remove(plan.Definition.Identity);
            }

            if (item.Definitions.Count == 0
                && item.IsUnchanged)
            {
                item.Check.EntityType.RemoveCheckConstraint(item.Check.ModelName);
                owned.Remove(item);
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

    private static void ReconcileAdjacencyChecks(
        GraphSchemaPlan plan,
        GraphIndexOwnership.Ownership ownership
    )
    {
        var retained = new HashSet<IConventionCheckConstraint>();

        var requirements = plan.AdjacencyChecks ?? [];

        // WHY: Use indexed traversal of the requirement list to validate and install each required adjacency predicate
        // in plan order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var requirementIndex = 0; requirementIndex < requirements.Count; requirementIndex++)
        {
            var requirement = requirements[requirementIndex];

            if (string.IsNullOrWhiteSpace(requirement.Sql))
            {
                throw Conflict("Every required adjacency invariant needs an actual total native predicate.");
            }

            var name = GraphIndexOwnership.CreateName("DGAC_", requirement.EntityType, requirement.Properties)
                + "_"
                + requirement.Purpose;

            var check = requirement.EntityType.FindCheckConstraint(name);

            if (check is not null
                && !StringComparer.Ordinal.Equals(check.Sql, requirement.Sql))
            {
                throw Conflict("An existing native check conflicts with a required adjacency invariant.");
            }

            if (check is null)
            {
                check = requirement.EntityType.AddCheckConstraint(name, requirement.Sql)
                    ?? throw Conflict("Another convention rejected a required adjacency check.");

                ownership.AdjacencyChecks.Add(
                    new GraphIndexOwnership.OwnedAdjacencyCheck(
                        check,
                        plan.Definition.Identity));
            }

            retained.Add(check);
        }

        foreach (var owned in ownership.AdjacencyChecks.ToArray())
        {
            if (owned.Definition == plan.Definition.Identity
                && !retained.Contains(owned.Check)
                && owned.IsUnchanged)
            {
                owned.Check.EntityType.RemoveCheckConstraint(owned.Check.ModelName);
                ownership.AdjacencyChecks.Remove(owned);
            }
        }
    }

    private static void ReconcileProof(
        GraphSchemaPlan plan,
        GraphPrivateProofRequirement requirement,
        GraphIndexOwnership.Ownership ownership,
        HashSet<IConventionKey> retainedKeys,
        HashSet<IConventionForeignKey> retainedForeignKeys
    ) => new ProofReconciliation(plan, requirement, ownership, retainedKeys, retainedForeignKeys).Apply();

    private static IConventionProperty AddAddress(
        IConventionEntityType entity,
        string name,
        Type clrType
    )
    {
        var property = entity.AddIndexerProperty(name, clrType)
            ?? throw Conflict("Another convention rejected a private proof property.");

        property.SetIsNullable(false);
        property.SetValueGenerated(ValueGenerated.Never);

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

    private static GraphMappingException Conflict(
        string message
    ) => new(GraphMappingFailureReason.SchemaConflict, message);

    private sealed class OwnedKindCheck
    {
        internal OwnedKindCheck(
            IConventionCheckConstraint check,
            string sql,
            string definition
        )
        {
            Check = check;
            Sql = sql;
            Name = check.Name;
            Definitions.Add(definition);
        }

        internal IConventionCheckConstraint Check { get; }
        private string Sql { get; }
        private string? Name { get; }
        internal HashSet<string> Definitions { get; } = new(StringComparer.Ordinal);

        internal bool IsUnchanged => ReferenceEquals(Check.EntityType.FindCheckConstraint(Check.ModelName), Check)
            && Check.GetConfigurationSource() == ConfigurationSource.Convention
            && Check.GetNameConfigurationSource() is null or ConfigurationSource.Convention
            && StringComparer.Ordinal.Equals(Check.Sql, Sql)
            && StringComparer.Ordinal.Equals(Check.Name, Name)
            && !Check
                .GetAnnotations()
                .Any();
    }
}
