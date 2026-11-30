namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphConstraintReconciler
{
    /// <summary>Reconciles one proof's ownership and relationship obligations without a heap coordinator.</summary>
    private readonly struct ProofReconciliation
    {
        private readonly GraphSchemaPlan _plan;
        private readonly GraphPrivateProofRequirement _requirement;
        private readonly GraphIndexOwnership.Ownership _ownership;
        private readonly HashSet<IConventionKey> _retainedKeys;
        private readonly HashSet<IConventionForeignKey> _retainedForeignKeys;

        internal ProofReconciliation(
            GraphSchemaPlan plan,
            GraphPrivateProofRequirement requirement,
            GraphIndexOwnership.Ownership ownership,
            HashSet<IConventionKey> retainedKeys,
            HashSet<IConventionForeignKey> retainedForeignKeys
        )
        {
            _plan = plan;
            _requirement = requirement;
            _ownership = ownership;
            _retainedKeys = retainedKeys;
            _retainedForeignKeys = retainedForeignKeys;
        }

        /// <summary>Selects retention or creation before preserving the same complete owner relationship.</summary>
        internal void Apply()
        {
            var plan = _plan;
            var requirement = _requirement;

            var model = plan.Definition.Sources[0].EntityType.Model;
            var name = ProofEntityName(plan.Definition, requirement.Source);
            var previous = _ownership.Proofs.FirstOrDefault(proof => StringComparer.Ordinal.Equals(
                    proof.Definition,
                    plan.Definition.Identity)
                && StringComparer.Ordinal.Equals(proof.Path, requirement.Source?.Path ?? "$instance"));

            var existing = model.FindEntityType(name);
            var layout = GraphPrivateProofSchema.Describe(plan.Definition, requirement);

            if (existing is not null)
            {
                RetainExisting(existing, previous, layout);
                return;
            }

            Create(model, name, layout);
        }

        /// <summary>Retains an unchanged owned proof and re-establishes its required owner foreign key.</summary>
        private void RetainExisting(
            IConventionEntityType existing,
            GraphIndexOwnership.OwnedProof? previous,
            GraphPrivateProofSchema.Layout<IConventionProperty> layout
        )
        {
            if (previous?.Entity != existing
                || !StringComparer.Ordinal.Equals(existing.GetTableName(), _requirement.Storage.TableName)
                || !StringComparer.Ordinal.Equals(existing.GetSchema(), _requirement.Storage.Schema))
            {
                throw Conflict("Private proof storage conflicts with another model object's ownership.");
            }

            if (existing.FindPrimaryKey() is { } primary)
            {
                _retainedKeys.Add(primary);
            }

            foreach (var key in existing.GetForeignKeys())
            {
                _retainedForeignKeys.Add(key);
                _retainedKeys.Add(key.PrincipalKey);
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
        }

        // WHY: EF Core supports only Dictionary<string, object> as a property-bag entity type, so these rows keep
        // that type.
        // https://learn.microsoft.com/ef/core/modeling/shadow-properties#property-bag-entity-types
        /// <summary>Creates owned proof storage from the declared address and selected version components.</summary>
        private void Create(
            IConventionModel model,
            string name,
            GraphPrivateProofSchema.Layout<IConventionProperty> layout
        )
        {
            var requirement = _requirement;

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
            List<IConventionProperty> address = [];
            List<IConventionProperty> graphAddress = [];
            List<IConventionProperty> ownerAddress = [];
            var physicalAddress = new Dictionary<IConventionProperty, IConventionProperty>();

            var writer = new ProofAddressWriter(_plan, proofEntity, graphAddress, physicalAddress);

            if (_plan.Definition.FixedInstanceKey is not null)
            {
                var property = AddAddress(proofEntity, "GraphAddress0", _plan.Definition.GraphKeyType);

                // WHY: Properties<T>().HaveConversion applies to the real property, not standalone type mapping.
                var fixedFacts = _plan.Policy.CaptureFixedAddress(property);
                writer.CopyCharacterSet(fixedFacts.CharacterSet, fixedFacts.Collation);
                graphAddress.Add(property);
            }
            else if (requirement.InstanceGraphFamily is { } family)
            {
                writer.CopyInstanceFamily(family);
            }
            else
            {
                writer.CopyCoordinates(layout.Graph, graphAddress);
            }

            writer.CopyCoordinates(layout.Owner, ownerAddress);

            address.AddRange(graphAddress);
            address.AddRange(ownerAddress);

            if (address.Count == 0)
            {
                throw Conflict("Private proof storage must preserve an explicit complete native address.");
            }

            var primaryKey = proofEntity.SetPrimaryKey(address)
                ?? throw Conflict("Another convention rejected a private proof address key.");

            primaryKey.SetName(GraphIndexOwnership.CreateName("DGPK_", proofEntity, address));
            _ownership.Keys.Add(new GraphIndexOwnership.OwnedKey(primaryKey, _plan.Definition.Identity));
            _retainedKeys.Add(primaryKey);

            if (requirement.Storage.Version)
            {
                AddAddress(proofEntity, "PrivateVersion", typeof(Guid));
            }

            if (requirement.Storage.Incarnation)
            {
                AddAddress(proofEntity, "PrivateIncarnation", typeof(Guid));
            }

            // WHY: Guid columns are storage only. Initialization, fresh-token writes and ABA protection belong to P09.
            _ownership.Proofs.Add(
                new GraphIndexOwnership.OwnedProof(
                    _plan.Definition.Identity,
                    requirement.Source?.Path ?? "$instance",
                    proofEntity));

            EnsureOwnerForeignKey(proofEntity, physicalAddress);
        }

        /// <summary>
        /// Retains the complete physical owner relationship without imposing filtered Host participation.
        /// </summary>
        private void EnsureOwnerForeignKey(
            IConventionEntityType entity,
            Dictionary<IConventionProperty, IConventionProperty> coordinates
        )
        {
            if (_requirement.Source is not { } source)
            {
                return;
            }

            // WHY: An inherited auxiliary domain lives on its declared parent. The private row's
            // owner FK proves the actual child PK only; the protected owner chain proves its domain.
            var principalProperties = GraphSourceScope.IsAuxiliary(source.Kind)
                ? _requirement.OwnerProperties
                : GraphIndexPlanner.Tuple(_requirement.GraphProperties, _requirement.OwnerProperties);

            var principal = PrincipalKey(
                _plan,
                source.EntityType,
                principalProperties,
                !GraphIndexPlanner.IsFiltered(source)
                && (source.Kind != GraphSourceKind.Edge
                    || _plan.Definition.IsMultigraph
                    || _plan.Definition.Kind == GraphKind.Directed));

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

                        _ownership.ForeignKeys.Add(
                            new GraphIndexOwnership.OwnedForeignKey(
                                foreignKey,
                                _plan.Definition.Identity));
                    }

                    _retainedForeignKeys.Add(foreignKey);
                    _retainedKeys.Add(principal);
                    _ownership
                        .ForeignKeys
                        .FirstOrDefault(owned => owned.Key == foreignKey)
                        ?.Definitions
                        .Add(_plan.Definition.Identity);
                }
            }
        }
    }

    /// <summary>Copies qualified native address facets and predicates into one newly owned proof table.</summary>
    private readonly struct ProofAddressWriter
    {
        private readonly GraphSchemaPlan _plan;
        private readonly IConventionEntityType _proofEntity;
        private readonly List<IConventionProperty> _graphAddress;
        private readonly Dictionary<IConventionProperty, IConventionProperty> _physicalAddress;

        internal ProofAddressWriter(
            GraphSchemaPlan plan,
            IConventionEntityType proofEntity,
            List<IConventionProperty> graphAddress,
            Dictionary<IConventionProperty, IConventionProperty> physicalAddress
        )
        {
            _plan = plan;
            _proofEntity = proofEntity;
            _graphAddress = graphAddress;
            _physicalAddress = physicalAddress;
        }

        /// <summary>Copies the complete instance address family and its closed literal alternatives.</summary>
        internal void CopyInstanceFamily(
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

                var native = _plan.Policy.CaptureAddressFamily(members);
                var property = AddAddress(
                    _proofEntity,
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
                _graphAddress.Add(property);
            }

            var alternatives = new SortedSet<string>(StringComparer.Ordinal);

            // WHY: Keep ordered index access to preserve the existing proof-coordinate and family traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var branch = 0; branch < family.Count; branch++)
            {
                List<string> clauses = [];

                for (var index = 0; index < coordinates.Count; index++)
                {
                    if (family[branch]
                            .Components[index].Literal is { } literal)
                    {
                        clauses.Add(
                            $"({_plan.Policy.ComponentLiteralCheckSql(
                                _proofEntity,
                                _graphAddress[index],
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
            _ = _proofEntity.AddCheckConstraint(
                    GraphIndexOwnership.CreateName("DGCL_", _proofEntity, _graphAddress),
                    sql)
                ?? throw Conflict("Another convention rejected the complete instance-family predicate.");
        }

        /// <summary>Copies mapped or literal native coordinates without dropping their predicates.</summary>
        internal void CopyCoordinates(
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
                var native = component.NativeValue ?? _plan.Policy.CaptureLiteral(literal);
                var property = AddAddress(_proofEntity, component.Name, component.ClrType);

                property.SetValueConverter(native.Converter);
                property.SetProviderClrType(native.ProviderClrType);
                property.SetColumnType(native.ColumnType);
                property.SetMaxLength(native.MaxLength);
                property.SetPrecision(native.Precision);
                property.SetScale(native.Scale);
                property.SetIsUnicode(native.Unicode);
                property.SetCollation(native.Collation);
                CopyCharacterSet(native.CharacterSet, native.Collation);
                var sql = _plan.Policy.ComponentLiteralCheckSql(_proofEntity, property, literal);
                _ = _proofEntity.AddCheckConstraint(
                        GraphIndexOwnership.CreateName("DGCL_", _proofEntity, [property]),
                        sql)
                    ?? throw Conflict("Another convention rejected a private canonical literal predicate.");

                destination.Add(property);
            }
        }

        /// <summary>Requires one reconstructible native mapping before copying an owner coordinate.</summary>
        private void CopyAddress(
            IReadOnlyList<IConventionProperty> sources,
            string prefix,
            List<IConventionProperty> destination,
            bool indexed = true
        )
        {
            for (var index = 0; index < sources.Count; index++)
            {
                var source = sources[index];
                var facts = _plan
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
                    _proofEntity,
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
                _physicalAddress.TryAdd(source, property);
            }
        }

        /// <summary>Preserves compatible native character-set defaults when no collation supplies them.</summary>
        internal void CopyCharacterSet(
            GraphNativeCharacterSetFacts? characterSet,
            string? collation
        )
        {
            if (characterSet is null
                || collation is not null)
            {
                return;
            }

            if (_proofEntity.FindAnnotation(characterSet.AnnotationName)
                    ?.Value is string previousValue
                && !StringComparer.OrdinalIgnoreCase.Equals(previousValue, characterSet.Value))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.NativeFacetUnsupported,
                    "Private address components require incompatible native character-set defaults.");
            }

            _proofEntity.SetAnnotation(characterSet.AnnotationName, characterSet.Value);
        }
    }
}
