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
}
