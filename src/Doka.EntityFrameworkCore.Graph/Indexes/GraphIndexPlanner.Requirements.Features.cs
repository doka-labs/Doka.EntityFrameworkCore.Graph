namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphIndexPlanner
{
    private readonly partial struct Requirements
    {
        /// <summary>Plans auxiliary-owner discovery and its complete parent relationship.</summary>
        private void AddFeature(
            GraphBoundSource source,
            IReadOnlyList<IConventionProperty> scope
        )
        {
            if (!GraphSourceScope.IsAuxiliary(source.Kind))
            {
                return;
            }

            var chain = GraphSourceScope.Resolve(_definition, source);
            var owner = GraphSourceScope.OwnerRole(source);
            var ownerProperties = owner.KeyBinding!.Properties;
            var principal = source.Owner!;
            var leading = Tuple(scope, ownerProperties);
            var rule = source.Roles.FirstOrDefault(role => role.Kind == GraphRoleKind.RecurrenceRuleKey);
            var range = source
                .Roles
                .Where(role => role.Kind is GraphRoleKind.ValidityStart
                    or GraphRoleKind.ValidityEnd
                    or GraphRoleKind.DurationStart
                    or GraphRoleKind.DurationEnd)
                .SelectMany(role => role.Properties);

            var properties = Tuple(leading, rule?.Properties ?? [], range);
            GraphIndexRequirement.AddTo(
                _indexes,
                source.EntityType,
                properties,
                [],
                false,
                true,
                "FeatureOwner");

            AddOwnerLookup(principal);

            var root = chain[^1];
            var rootPrefix = root.GraphKey?.Properties ?? [];

            if (rootPrefix.Count == 0)
            {
                rootPrefix = Locator(root.EntityType);
            }

            GraphIndexRequirement.AddTo(
                _indexes,
                root.EntityType,
                rootPrefix,
                [],
                false,
                true,
                "FeatureGraphScope");

            var physicalScope = _definition.FixedInstanceKey is not null
                || (source.GraphKey is not null && principal.GraphKey is not null);

            if (!physicalScope)
            {
                // WHY: An inferred domain can match several physical parents. No child graph
                // column or global principal uniqueness exists to encode that relation as an FK.
                _obligations.Add(GraphSchemaIntegrityObligation.NativeRelationshipIntegrity);
            }

            if (principal.Kind == GraphSourceKind.Edge
                && !_definition.IsMultigraph)
            {
                AddSimpleOwner(source, owner, principal, scope);

                return;
            }

            var principalIdentity = Identity(_definition, principal);

            if (physicalScope)
            {
                var pair = PhysicalScope(source, principal);
                AddRelationship(
                    source,
                    Tuple(pair.Dependent, ownerProperties),
                    principal,
                    Tuple(pair.Principal, principalIdentity));
            }
            else if (HasPrincipalKey(_facts, principal.EntityType, principalIdentity))
            {
                // WHY: An actual globally unique Host key can protect existence. It does not
                // prove graph membership, which still requires the complete native owner chain.
                AddRelationship(source, ownerProperties, principal, principalIdentity);
            }
        }

        /// <summary>Adds canonical owner discovery and any joined endpoint lookup obligations.</summary>
        private void AddOwnerLookup(
            GraphBoundSource principal
        )
        {
            var owner = GraphSourceScope.IsAuxiliary(principal.Kind)
                ? GraphSourceScope.OwnerRole(principal)
                    .KeyBinding!.Properties
                : [];

            AddLookup(principal, Identity(_definition, principal), owner);

            if (principal.Kind != GraphSourceKind.Edge
                || _definition.IsMultigraph)
            {
                return;
            }

            foreach (var endpoint in new[] { principal.SourceKey, principal.TargetKey })
            {
                if (endpoint is
                    {
                        BindingKind: GraphEndpointBindingKind.PrincipalJoin,
                        PrincipalSource: { } selected, CanonicalPrincipalKey: { } canonical,
                    })
                {
                    // WHY: Public endpoints can live on a different native table from the
                    // stored edge FK. Resolve the actual selected principal before edge lookup.
                    AddLookup(selected, canonical, []);
                }
            }
        }

        // WHY: Discovery starts without a graph operand. Graph-first paths cannot lock
        // every matching owner, and owner identity is intentionally not globally unique.
        /// <summary>Plans owner-first discovery without assuming a graph operand is available.</summary>
        private void AddLookup(
            GraphBoundSource source,
            IReadOnlyList<IConventionProperty> identity,
            IReadOnlyList<IConventionProperty> owner
        ) => GraphIndexRequirement.AddTo(
            _indexes,
            source.EntityType,
            Tuple(identity, source.GraphKey?.Properties ?? [], owner, Locator(source.EntityType)),
            [],
            false,
            true,
            "FeatureDomainOwner");

        /// <summary>Requires an actual complete mapped physical locator for owner discovery.</summary>
        private static IReadOnlyList<IConventionProperty> Locator(
            IConventionEntityType entity
        ) => entity.FindPrimaryKey()
                ?.Properties
            ?? entity
                .GetKeys()
                .FirstOrDefault()
                ?.Properties
            ?? throw new GraphMappingException(
                GraphMappingFailureReason.SchemaConflict,
                "A feature owner lookup requires its complete mapped physical locator.");

        /// <summary>Plans simple-edge owner-kind and full physical endpoint obligations.</summary>
        private void AddSimpleOwner(
            GraphBoundSource source,
            GraphBoundRole role,
            GraphBoundSource principal,
            IReadOnlyList<IConventionProperty> scope
        )
        {
            var layout = SimpleOwnerLayout(role, principal);
            var whole = OwnsWholeTable(source, _definitions);

            if (layout is null)
            {
                _obligations.Add(GraphSchemaIntegrityObligation.OwnerKindIntegrity);
                _obligations.Add(GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity);

                return;
            }

            var sql = whole
                ? _policy.OwnerKindCheckSql(source.EntityType, layout.Kind, _definition.Kind)
                : null;

            if (sql is not null)
            {
                _kindChecks.Add(
                    new GraphOwnerKindCheckRequirement(
                        source.EntityType,
                        layout.Kind,
                        _definition.Kind,
                        sql));
            }
            else
            {
                _obligations.Add(GraphSchemaIntegrityObligation.OwnerKindIntegrity);
            }

            if (HasJoinBackedIdentity(_definition, principal)
                || _definition.Kind != GraphKind.Directed
                || layout.RequiresLiteralIntegrity)
            {
                // WHY: Joins and either orientation of an undirected key require a qualified owner resolver.
                _obligations.Add(GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity);
                return;
            }

            if (!whole)
            {
                return;
            }

            var dependent = scope
                .Concat(layout.First)
                .Concat(layout.Second)
                .ToList();

            var parent = (principal.GraphKey?.Properties ?? [])
                .Concat(principal.SourceKey?.Properties ?? [])
                .Concat(principal.TargetKey?.Properties ?? [])
                .ToList();

            if (principal.EdgeKind is { } parentKind)
            {
                var directed = principal.Roles.First(innerRole =>
                        innerRole is { Kind: GraphRoleKind.EdgeKind, Name: nameof(EdgeKind.Directed) })
                    .Constant;

                var undirected = principal.Roles.First(innerRole =>
                        innerRole is { Kind: GraphRoleKind.EdgeKind, Name: nameof(EdgeKind.Undirected) })
                    .Constant;

                if (directed is null
                    || undirected is null
                    || !_policy.OwnerKindColumnsMatch(layout.Kind, parentKind, directed, undirected))
                {
                    _obligations.Add(GraphSchemaIntegrityObligation.OwnerKindIntegrity);
                    return;
                }

                dependent.Add(layout.Kind);
                parent.Add(parentKind);
            }
            else if (sql is null)
            {
                return;
            }

            if (!CongruentAliases(dependent, parent))
            {
                _obligations.Add(GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity);
                return;
            }

            AddRelationship(source, Tuple(dependent), principal, Tuple(parent));
        }
    }
}
