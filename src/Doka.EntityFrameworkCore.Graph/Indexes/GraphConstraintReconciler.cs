namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reconciles physical principal keys, scoped relationships and explicitly owned proof storage.</summary>
internal static class GraphConstraintReconciler
{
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
                    GraphIndexOwnership.Name(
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

            var name = GraphIndexOwnership.Name("DGCK_", requirement.EntityType, [requirement.Property])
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
            GraphIndexOwnership.Name(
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

            var name = GraphIndexOwnership.Name("DGAC_", requirement.EntityType, requirement.Properties)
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
    )
    {
        var model = plan.Definition.Sources[0].EntityType.Model;
        var name = ProofEntityName(plan.Definition, requirement.Source);
        var previous = ownership.Proofs.FirstOrDefault(proof => StringComparer.Ordinal.Equals(
                proof.Definition,
                plan.Definition.Identity)
            && StringComparer.Ordinal.Equals(proof.Path, requirement.Source?.Path ?? "$instance"));

        var existing = model.FindEntityType(name);
        var layout = GraphPrivateProofSchema.Describe(plan.Definition, requirement);

        if (existing is not null)
        {
            if (previous?.Entity != existing
                || !StringComparer.Ordinal.Equals(existing.GetTableName(), requirement.Storage.TableName)
                || !StringComparer.Ordinal.Equals(existing.GetSchema(), requirement.Storage.Schema))
            {
                throw Conflict("Private proof storage conflicts with another model object's ownership.");
            }

            if (existing.FindPrimaryKey() is { } primary)
            {
                retainedKeys.Add(primary);
            }

            foreach (var key in existing.GetForeignKeys())
            {
                retainedForeignKeys.Add(key);
                retainedKeys.Add(key.PrincipalKey);
            }

            var retainedAddress = new Dictionary<IConventionProperty, IConventionProperty>();

            foreach (var coordinate in layout.Graph.Concat(layout.Owner))
            {
                if (coordinate.Property is { } origin
                    && existing.FindProperty(coordinate.Name) is { } stored)
                {
                    retainedAddress[origin] = stored;
                }
            }

            EnsureOwnerForeignKey(existing, retainedAddress);

            return;
        }

        if (model
            .GetEntityTypes()
            .Any(entity => StringComparer.OrdinalIgnoreCase.Equals(
                    entity.GetTableName(),
                    requirement.Storage.TableName)
                && StringComparer.OrdinalIgnoreCase.Equals(entity.GetSchema(), requirement.Storage.Schema)))
        {
            throw Conflict("An explicit private proof table is already mapped by another model owner.");
        }

        var proofEntity = model.AddEntityType(name, typeof(Dictionary<string, object>))
            ?? throw Conflict("Another convention rejected an explicit private proof table.");

        proofEntity.SetTableName(requirement.Storage.TableName);
        proofEntity.SetSchema(requirement.Storage.Schema);
        var address = new List<IConventionProperty>();
        var graphAddress = new List<IConventionProperty>();
        var ownerAddress = new List<IConventionProperty>();
        var physicalAddress = new Dictionary<IConventionProperty, IConventionProperty>();

        if (plan.Definition.FixedInstanceKey is not null)
        {
            var property = AddAddress(proofEntity, "GraphAddress0", plan.Definition.GraphKeyType);

            // WHY: Properties<T>().HaveConversion applies to the real property, not standalone type mapping.
            var fixedFacts = plan.Policy.CaptureFixedAddress(property);
            CopyCharacterSet(fixedFacts.CharacterSet, fixedFacts.Collation);
            graphAddress.Add(property);
        }
        else if (requirement.InstanceGraphFamily is { } family)
        {
            CopyInstanceFamily(family);
        }
        else
        {
            CopyCoordinates(layout.Graph, graphAddress);
        }

        CopyCoordinates(layout.Owner, ownerAddress);

        address.AddRange(graphAddress);
        address.AddRange(ownerAddress);

        if (address.Count == 0)
        {
            throw Conflict("Private proof storage must preserve an explicit complete native address.");
        }

        var primaryKey = proofEntity.SetPrimaryKey(address)
            ?? throw Conflict("Another convention rejected a private proof address key.");

        primaryKey.SetName(GraphIndexOwnership.Name("DGPK_", proofEntity, address));
        ownership.Keys.Add(new GraphIndexOwnership.OwnedKey(primaryKey, plan.Definition.Identity));
        retainedKeys.Add(primaryKey);

        if (requirement.Storage.Version)
        {
            AddAddress(proofEntity, "PrivateVersion", typeof(Guid));
        }

        if (requirement.Storage.Incarnation)
        {
            AddAddress(proofEntity, "PrivateIncarnation", typeof(Guid));
        }

        // WHY: Guid columns are storage only. Initialization, fresh-token writes and ABA protection belong to P09.
        ownership.Proofs.Add(
            new GraphIndexOwnership.OwnedProof(
                plan.Definition.Identity,
                requirement.Source?.Path ?? "$instance",
                proofEntity));

        EnsureOwnerForeignKey(proofEntity, physicalAddress);

        return;

        void EnsureOwnerForeignKey(
            IConventionEntityType entity,
            IReadOnlyDictionary<IConventionProperty, IConventionProperty> coordinates
        )
        {
            if (requirement.Source is not { } source)
            {
                return;
            }

            // WHY: An inherited auxiliary domain lives on its declared parent. The private row's
            // owner FK proves the actual child PK only; the protected owner chain proves its domain.
            var principalProperties = GraphSourceScope.IsAuxiliary(source.Kind)
                ? requirement.OwnerProperties
                : GraphIndexPlanner.Tuple(requirement.GraphProperties, requirement.OwnerProperties);

            var principal = PrincipalKey(
                plan,
                source.EntityType,
                principalProperties,
                !GraphIndexPlanner.IsFiltered(source)
                && (source.Kind != GraphSourceKind.Edge
                    || plan.Definition.IsMultigraph
                    || plan.Definition.Kind == GraphKind.Directed));

            if (principal is not null
                && principalProperties.All(coordinates.ContainsKey))
            {
                var dependentProperties = principalProperties
                    .Select(property => coordinates[property])
                    .ToArray();

                if (dependentProperties.Length == principalProperties.Count)
                {
                    var foreignKey = entity.FindForeignKey(dependentProperties, principal, source.EntityType);

                    if (foreignKey is null)
                    {
                        // WHY: EF removes an early navigationless relationship during finalization.
                        // The late Graph pass recreates its still-required obligation at the same strength.
                        foreignKey = entity.AddForeignKey(
                                dependentProperties,
                                principal,
                                source.EntityType,
                                setComponentConfigurationSource: true,
                                fromDataAnnotation: true)
                            ?? throw Conflict("Another convention rejected a private proof owner relationship.");

                        EnsureRelationship(foreignKey, dependentProperties, principal, source.EntityType);

                        if (foreignKey.Builder.OnDelete(DeleteBehavior.Restrict, fromDataAnnotation: true) is null)
                        {
                            throw Conflict("Another convention rejected the private proof owner delete behavior.");
                        }

                        ownership.ForeignKeys.Add(
                            new GraphIndexOwnership.OwnedForeignKey(
                                foreignKey,
                                plan.Definition.Identity));
                    }

                    retainedForeignKeys.Add(foreignKey);
                    retainedKeys.Add(principal);
                    ownership
                        .ForeignKeys
                        .FirstOrDefault(owned => owned.Key == foreignKey)
                        ?.Definitions
                        .Add(plan.Definition.Identity);
                }
            }
        }

        void CopyInstanceFamily(
            IReadOnlyList<GraphBoundKey> family
        )
        {
            if (family.Count == 0
                || family[0].Components.Count == 0)
            {
                throw Conflict("A global instance proof requires its complete qualified address family.");
            }

            var coordinates = family[0].Components;

            for (var index = 0; index < coordinates.Count; index++)
            {
                var members = new GraphBoundKeyComponent[family.Count];

                for (var branch = 0; branch < family.Count; branch++)
                {
                    var components = family[branch].Components;

                    if (components.Count != coordinates.Count
                        || components[index].Index != index
                        || !components[index]
                            .Path
                            .SequenceEqual(coordinates[index].Path))
                    {
                        throw Conflict("An instance address family has incompatible canonical coordinates.");
                    }

                    members[branch] = components[index];
                }

                var native = plan.Policy.CaptureAddressFamily(members);
                var property = AddAddress(
                    proofEntity,
                    "GraphAddress" + index.ToString(CultureInfo.InvariantCulture),
                    coordinates[index].ClrType);

                property.SetValueConverter(native.Converter);
                property.SetProviderClrType(native.ProviderClrType);
                property.SetColumnType(native.ColumnType);
                property.SetMaxLength(native.MaxLength);
                property.SetPrecision(native.Precision);
                property.SetScale(native.Scale);
                property.SetIsUnicode(native.Unicode);
                property.SetCollation(native.Collation);
                CopyCharacterSet(native.CharacterSet, native.Collation);
                graphAddress.Add(property);
            }

            var alternatives = new SortedSet<string>(StringComparer.Ordinal);

            // WHY: Keep ordered index access to preserve the existing proof-coordinate and family traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var branch = 0; branch < family.Count; branch++)
            {
                var clauses = new List<string>();

                for (var index = 0; index < coordinates.Count; index++)
                {
                    if (family[branch]
                            .Components[index].Literal is { } literal)
                    {
                        clauses.Add(
                            $"({plan.Policy.ComponentLiteralCheckSql(
                                proofEntity,
                                graphAddress[index],
                                literal)})");
                    }
                }

                if (clauses.Count == 0)
                {
                    // WHY: Only a genuinely all-mapped INSTANCE branch admits the full static
                    // coordinate domain. Node and edge scopes never supply such an alternative.
                    return;
                }

                alternatives.Add($"({string.Join(" AND ", clauses)})");
            }

            var sql = string.Join(" OR ", alternatives);
            _ = proofEntity.AddCheckConstraint(GraphIndexOwnership.Name("DGCL_", proofEntity, graphAddress), sql)
                ?? throw Conflict("Another convention rejected the complete instance-family predicate.");
        }

        void CopyCoordinates(
            IReadOnlyList<GraphPrivateProofSchema.Coordinate<IConventionProperty>> components,
            List<IConventionProperty> destination
        )
        {
            // WHY: Keep ordered index access to preserve the existing proof-coordinate and family traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < components.Count; index++)
            {
                var component = components[index];

                if (component.Property is { } mapped)
                {
                    CopyAddress([mapped], component.Name, destination, false);
                    continue;
                }

                var literal = component.Literal!;
                var native = component.NativeValue ?? plan.Policy.CaptureLiteral(literal);
                var property = AddAddress(proofEntity, component.Name, component.ClrType);

                property.SetValueConverter(native.Converter);
                property.SetProviderClrType(native.ProviderClrType);
                property.SetColumnType(native.ColumnType);
                property.SetMaxLength(native.MaxLength);
                property.SetPrecision(native.Precision);
                property.SetScale(native.Scale);
                property.SetIsUnicode(native.Unicode);
                property.SetCollation(native.Collation);
                CopyCharacterSet(native.CharacterSet, native.Collation);
                var sql = plan.Policy.ComponentLiteralCheckSql(proofEntity, property, literal);
                _ = proofEntity.AddCheckConstraint(GraphIndexOwnership.Name("DGCL_", proofEntity, [property]), sql)
                    ?? throw Conflict("Another convention rejected a private canonical literal predicate.");

                destination.Add(property);
            }
        }

        void CopyAddress(
            IReadOnlyList<IConventionProperty> sources,
            string prefix,
            List<IConventionProperty> destination,
            bool indexed = true
        )
        {
            for (var index = 0; index < sources.Count; index++)
            {
                var source = sources[index];
                var facts = plan
                    .ProviderFacts
                    .Properties
                    .Where(fact =>
                        StringComparer.Ordinal.Equals(fact.EntityName, source.DeclaringType.Name)
                        && StringComparer.Ordinal.Equals(fact.PropertyName, source.Name))
                    .ToArray();

                if (facts.Length == 0
                    || facts.Any(fact => fact.ColumnType is null)
                    || facts
                        .Select(fact => (fact.ColumnType, fact.Collation, fact.ProviderClrType,
                            fact.MaxLength, fact.Precision, fact.Scale, fact.Unicode))
                        .Distinct()
                        .Count()
                    != 1)
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.NativeFacetUnsupported,
                        "A private proof address has no single reconstructible native component mapping.");
                }

                var native = facts[0];
                var property = AddAddress(
                    proofEntity,
                    indexed
                        ? prefix + index.ToString(CultureInfo.InvariantCulture)
                        : prefix,
                    source.ClrType);

                if (source.FindAnnotation(RelationalAnnotationNames.ColumnType)
                        ?.Value is string columnType)
                {
                    property.SetColumnType(columnType);
                }

                property.SetCollation(native.Collation);
                property.SetMaxLength(source.GetMaxLength());
                property.SetPrecision(source.GetPrecision());
                property.SetScale(source.GetScale());
                property.SetIsUnicode(source.IsUnicode());
                property.SetValueConverter(source.GetValueConverter());
                property.SetProviderClrType(source.GetProviderClrType());
                CopyCharacterSet(native.CharacterSet, native.Collation);
                destination.Add(property);
                physicalAddress.TryAdd(source, property);
            }
        }

        void CopyCharacterSet(
            GraphNativeCharacterSetFacts? characterSet,
            string? collation
        )
        {
            if (characterSet is null
                || collation is not null)
            {
                return;
            }

            if (proofEntity.FindAnnotation(characterSet.AnnotationName)
                    ?.Value is string previousValue
                && !StringComparer.OrdinalIgnoreCase.Equals(previousValue, characterSet.Value))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.NativeFacetUnsupported,
                    "Private address components require incompatible native character-set defaults.");
            }

            proofEntity.SetAnnotation(characterSet.AnnotationName, characterSet.Value);
        }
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
        .Name(string.Empty, principal, properties)[..12];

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
        internal string Sql { get; }
        internal string? Name { get; }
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
