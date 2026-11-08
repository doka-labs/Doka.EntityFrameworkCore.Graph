namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Builds complete native requirements from already bound graph roles.</summary>
internal static class GraphIndexPlanner
{
    internal static GraphSchemaPlan Plan(
        GraphBoundDefinition definition,
        IGraphProviderModelPolicy policy,
        IReadOnlyList<GraphBoundDefinition>? definitions = null
    )
    {
        var facts = policy.Capture(definition);

        var indexes = new List<GraphIndexRequirement>();
        var keys = new List<GraphPrincipalKeyRequirement>();
        var foreignKeys = new List<GraphForeignKeyRequirement>();
        var proofs = new List<GraphPrivateProofRequirement>();
        var kindChecks = new List<GraphOwnerKindCheckRequirement>();
        var obligations = new HashSet<GraphSchemaIntegrityObligation>();
        var nodes = definition
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .ToArray();

        var edges = definition
            .Sources
            .Where(source => source.Kind == GraphSourceKind.Edge)
            .ToArray();

        var instances = definition
            .Sources
            .Where(source => source.Kind == GraphSourceKind.Instance)
            .ToArray();

        if (nodes.Length > 1)
        {
            obligations.Add(GraphSchemaIntegrityObligation.MultiSourceNodeIdentity);
        }

        if (edges.Length > 1)
        {
            obligations.Add(GraphSchemaIntegrityObligation.MultiSourceEdgeIdentity);
        }

        // WHY: Keep ordered index access to assemble requirements in their existing source and proof order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            var source = definition.Sources[sourceIndex];

            var scope = source.GraphKey?.Properties ?? [];
            var identity = Identity(definition, source);
            var completeIdentity = Tuple(scope, identity);
            var filtered = IsFiltered(source);

            // WHY: Owner-derived scope is not a physical column. A rule key must not become
            // globally unique merely because its canonical graph address is resolved through an owner.
            var canCreateIdentity = !filtered
                && !(GraphSourceScope.IsAuxiliary(source.Kind)
                    && source.GraphKey is null
                    && definition.FixedInstanceKey is null)
                && (source.Kind != GraphSourceKind.Edge
                    || definition.IsMultigraph
                    || definition.Kind == GraphKind.Directed);

            if (filtered
                && completeIdentity.Count > 0
                && !HasPrincipalKey(facts, source.EntityType, completeIdentity))
            {
                obligations.Add(GraphSchemaIntegrityObligation.FilteredSourceIdentity);
            }

            if (source.Kind == GraphSourceKind.Edge
                && definition is { IsMultigraph: false, Kind: GraphKind.Undirected or GraphKind.Mixed })
            {
                // WHY: Ordered pair uniqueness does not prevent the reverse representation of an undirected edge.
                obligations.Add(GraphSchemaIntegrityObligation.UndirectedSimpleIdentity);
            }

            if (completeIdentity.Count > 0
                && source.Kind is GraphSourceKind.Instance
                    or GraphSourceKind.Node
                    or GraphSourceKind.HostNode
                    or GraphSourceKind.Edge
                    or GraphSourceKind.Recurrence)
            {
                AddIndex(
                    indexes,
                    source.EntityType,
                    completeIdentity,
                    [],
                    true,
                    canCreateIdentity,
                    "Identity");
            }

            if (source.Order.Count > 0)
            {
                AddOrderedIndex(indexes, source, scope, identity, "DefaultOrder");
            }

            if (source.Kind == GraphSourceKind.Edge)
            {
                AddOrderedIndex(
                    indexes,
                    source,
                    Tuple(scope, source.SourceKey?.Properties ?? []),
                    identity,
                    "Forward");

                AddOrderedIndex(
                    indexes,
                    source,
                    Tuple(scope, source.TargetKey?.Properties ?? []),
                    identity,
                    "Reverse");

                AddEndpoint(source, source.SourceKey);
                AddEndpoint(source, source.TargetKey);
            }

            if (instances.Length == 1
                && source.Kind != GraphSourceKind.Instance
                && scope.Count > 0
                && instances[0].GraphKey is { } graphKey)
            {
                _ = graphKey;
                var pair = PhysicalScope(source, instances[0]);

                if (pair.Complete
                    && pair.Dependent.Count > 0)
                {
                    AddRelationship(source, pair.Dependent, instances[0], pair.Principal);
                }
            }

            AddFeature(source, scope);

            if (source.PrivateProofs is { } storage)
            {
                var proofGraph = source.GraphKey;
                var proofIdentity = identity;
                var ownerComponents = source.Key?.Components
                    ?? (source.Kind is GraphSourceKind.Edge
                        ? (source.SourceKey?.Components ?? [])
                        .Concat(source.TargetKey?.Components ?? [])
                        .Concat(
                            source.EdgeKind is { } edgeKind
                                ? new[]
                                {
                                    new GraphBoundKeyComponent(
                                        0,
                                        Array.Empty<string>(),
                                        edgeKind.ClrType,
                                        edgeKind,
                                        null),
                                }
                                : [])
                        .ToArray()
                        : []);

                if (GraphSourceScope.IsAuxiliary(source.Kind))
                {
                    // WHY: Several windows, sections or rules can share one canonical owner.
                    // Their private proofs identify actual rows; an inherited graph coordinate
                    // retains its real parent origin rather than becoming a fictional child column.
                    proofGraph = GraphSourceScope
                        .Resolve(definition, source)
                        .Select(candidate => candidate.GraphKey)
                        .FirstOrDefault(key => key is not null);

                    proofIdentity = source.EntityType.FindPrimaryKey()
                            ?.Properties
                        ?? throw new GraphMappingException(
                            GraphMappingFailureReason.SchemaConflict,
                            "Auxiliary private proof storage requires its complete mapped physical primary key.");

                    ownerComponents = proofIdentity
                        .Select((property, index) => new GraphBoundKeyComponent(
                            index,
                            Array.Empty<string>(),
                            property.ClrType,
                            property,
                            null))
                        .ToArray();
                }

                proofs.Add(
                    new GraphPrivateProofRequirement(
                        source,
                        storage,
                        proofGraph?.Properties ?? [],
                        proofIdentity,
                        proofGraph?.Components,
                        ownerComponents));

                if (ownerComponents.Any(component => component.Literal is not null)
                    && HasJoinBackedIdentity(definition, source))
                {
                    obligations.Add(GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity);
                }
            }
        }

        // WHY: Keep ordered index access to assemble requirements in their existing source and proof order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var proofIndex = 0; proofIndex < definition.HostReadProofs.Count; proofIndex++)
        {
            var proof = definition.HostReadProofs[proofIndex];

            if (proof.Owner is { } owner)
            {
                AddProofRange(owner.EntityType, owner.GraphKey);
            }

            // WHY: Keep ordered index access to assemble requirements in their existing source and proof order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < proof.Sources.Count; sourceIndex++)
            {
                var source = proof.Sources[sourceIndex];
                AddProofRange(source.EntityType, source.GraphKey);
            }

            // WHY: Keep ordered index access to assemble requirements in their existing source and proof order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var dependencyIndex = 0; dependencyIndex < proof.Dependencies.Count; dependencyIndex++)
            {
                var dependency = proof.Dependencies[dependencyIndex];
                AddProofRange(dependency.EntityType, dependency.DomainKey);
            }
        }

        if (definition.PrivateInstanceProofs is { } instanceStorage)
        {
            // WHY: A global proof spans every actual instance branch. One branch's literal
            // coordinates cannot become a restriction on the complete logical instance family.
            var family = definition.FixedInstanceKey is null
                ? Array.AsReadOnly(
                    instances
                        .Select(instance => instance.GraphKey!)
                        .ToArray())
                : null;

            proofs.Add(
                new GraphPrivateProofRequirement(
                    null,
                    instanceStorage,
                    [],
                    [],
                    InstanceGraphFamily: family));
        }

        // WHY: Keep ordered index access to assemble requirements in their existing source and proof order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var proofIndex = 0; proofIndex < proofs.Count; proofIndex++)
        {
            var proof = proofs[proofIndex];

            var entityName = GraphConstraintReconciler.ProofEntityName(definition, proof.Source);
            var entity = definition.Sources.Count == 0
                ? null
                : definition
                    .Sources[0]
                    .EntityType
                    .Model
                    .FindEntityType(entityName);

            if (entity?.FindPrimaryKey() is { } key)
            {
                AddIndex(
                    indexes,
                    entity,
                    key.Properties,
                    [],
                    true,
                    false,
                    "PrivateProofIdentity");
            }
        }

        var adjacencyChecks = definition.Adjacency is { } adjacency
            ? AddAdjacency(adjacency, policy, indexes, keys, foreignKeys)
            : [];

        for (var index = 0; index < indexes.Count; index++)
        {
            var requirement = indexes[index];

            if (requirement.Purpose is "DefaultOrder" or "Forward" or "Reverse"
                && !requirement.IsUnique
                && !policy.CanCreateOptionalIndex(requirement.Properties))
            {
                // WHY: An optional accelerator must not constrain the full stored value domain.
                // Native ORDER BY remains exact when this complete tuple cannot be indexed.
                indexes[index] = requirement with { CreateWhenMissing = false };
            }
        }

        if (facts.RequiresAccessPathQualification
            || indexes.Any(requirement => !GraphIndexReconciler.HasQualifiedAccessPath(requirement, facts)))
        {
            obligations.Add(GraphSchemaIntegrityObligation.NativeAccessPathQualification);
        }

        return new GraphSchemaPlan(
            definition,
            facts,
            indexes.AsReadOnly(),
            keys.AsReadOnly(),
            foreignKeys.AsReadOnly(),
            proofs.AsReadOnly(),
            kindChecks.AsReadOnly(),
            Array.AsReadOnly(
                obligations
                    .OrderBy(value => value)
                    .ToArray()),
            policy,
            adjacencyChecks);

        void AddProofRange(
            IConventionEntityType entity,
            GraphBoundKey? domain
        )
        {
            var prefix = Tuple([], domain?.Properties ?? []);

            if (prefix.Count == 0)
            {
                // WHY: Fixed and literal-only domains protect the whole physical population.
                // Their existing complete locator supplies a real path without a synthetic column.
                prefix = entity.FindPrimaryKey()
                        ?.Properties
                    ?? entity
                        .GetKeys()
                        .FirstOrDefault()
                        ?.Properties
                    ?? throw new GraphMappingException(
                        GraphMappingFailureReason.SchemaConflict,
                        "A finite Host-read range requires its complete mapped physical locator.");
            }

            // WHY: Repeated dependency domains are valid. The native equality-range guard
            // needs a full left prefix, independently of source identity uniqueness or filtering.
            AddIndex(
                indexes,
                entity,
                prefix,
                [],
                false,
                true,
                "HostReadDomain");
        }

        void AddEndpoint(
            GraphBoundSource edge,
            GraphBoundKey? endpoint
        )
        {
            if (endpoint is null)
            {
                return;
            }

            var candidates = true switch
            {
                _ when endpoint.PrincipalSource is { } selected => [selected],
                _ when endpoint.PrincipalEntityType is { } principal => nodes
                    .Where(node => node.EntityType == principal)
                    .ToArray(),
                _ => nodes,
            };

            if (candidates.Length != 1)
            {
                obligations.Add(GraphSchemaIntegrityObligation.MultiSourceEndpointIntegrity);

                return;
            }

            var node = candidates[0];
            var scope = PhysicalScope(edge, node);

            if (!scope.Complete)
            {
                return;
            }

            IConventionProperty[] dependent;
            IReadOnlyList<IConventionProperty> principalProperties;

            if (endpoint.DependentForeignKey is null
                && endpoint.PrincipalKey is null)
            {
                var address = PhysicalComponents(endpoint.Components, node.Key?.Components ?? []);

                if (!address.Complete)
                {
                    return;
                }

                dependent = scope
                    .Dependent
                    .Concat(address.Dependent)
                    .ToArray();

                principalProperties = scope
                    .Principal
                    .Concat(address.Principal)
                    .ToArray();
            }
            else
            {
                // WHY: A navigation may use a physical storage key distinct from public identity.
                dependent = scope
                    .Dependent
                    .Concat(endpoint.DependentForeignKey ?? endpoint.Properties)
                    .ToArray();

                principalProperties = scope
                    .Principal
                    .Concat(endpoint.PrincipalKey ?? node.Key?.Properties ?? [])
                    .ToArray();
            }

            if (dependent.Length == 0
                || !PreservesPhysicalPairs(dependent, principalProperties))
            {
                obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);

                return;
            }

            AddRelationship(edge, Tuple(dependent), node, Tuple(principalProperties));
        }

        (IReadOnlyList<IConventionProperty> Dependent, IReadOnlyList<IConventionProperty> Principal, bool Complete)
            PhysicalScope(
                GraphBoundSource dependent,
                GraphBoundSource principal
            ) => PhysicalComponents(dependent.GraphKey?.Components ?? [], principal.GraphKey?.Components ?? []);

        (IReadOnlyList<IConventionProperty> Dependent, IReadOnlyList<IConventionProperty> Principal, bool Complete)
            PhysicalComponents(
                IReadOnlyList<GraphBoundKeyComponent> left,
                IReadOnlyList<GraphBoundKeyComponent> right
            )
        {
            var dependentProperties = new List<IConventionProperty>();
            var principalProperties = new List<IConventionProperty>();
            var complete = true;

            if (left.Count != right.Count)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                    "A relationship differs from the complete canonical coordinate shape.");
            }

            for (var index = 0; index < left.Count; index++)
            {
                if (left[index].Property is { } local
                    && right[index].Property is { } target)
                {
                    dependentProperties.Add(local);
                    principalProperties.Add(target);
                }
                else if (left[index].Literal is not { } literal
                    || right[index].Literal != literal)
                {
                    complete = false;
                }
            }

            complete &= PreservesPhysicalPairs(dependentProperties, principalProperties);

            if (!complete)
            {
                // WHY: A missing virtual coordinate cannot become a partial physical FK or
                // a stricter principal uniqueness rule. Runtime checks retain the full address.
                obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);
            }

            return (Tuple(dependentProperties), Tuple(principalProperties), complete);
        }

        bool PreservesPhysicalPairs(
            IReadOnlyList<IConventionProperty> dependent,
            IReadOnlyList<IConventionProperty> principal
        )
        {
            if (dependent.Count != principal.Count)
            {
                return false;
            }

            for (var index = 0; index < dependent.Count; index++)
            {
                for (var previous = 0; previous < index; previous++)
                {
                    if (dependent[index] == dependent[previous] != (principal[index] == principal[previous]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        void AddRelationship(
            GraphBoundSource dependent,
            IReadOnlyList<IConventionProperty> dependentProperties,
            GraphBoundSource principal,
            IReadOnlyList<IConventionProperty> principalProperties
        )
        {
            if (dependentProperties.Count == 0
                || dependentProperties.Count != principalProperties.Count)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.SchemaConflict,
                    "A graph relationship does not preserve the complete native principal address.");
            }

            var principalIsFiltered = IsFiltered(principal);
            var createPrincipal = !principalIsFiltered;
            var hasPrincipal = HasPrincipalKey(facts, principal.EntityType, principalProperties);

            if (principalIsFiltered)
            {
                obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);
            }

            if (dependentProperties
                .Where((property, index) =>
                    (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType)
                    != (Nullable.GetUnderlyingType(principalProperties[index].ClrType)
                        ?? principalProperties[index].ClrType))
                .Any())
            {
                // WHY: EF foreign keys require matching model CLR types even when native converters share a type.
                obligations.Add(GraphSchemaIntegrityObligation.NativeRelationshipIntegrity);
                return;
            }

            if (principalIsFiltered && !hasPrincipal)
            {
                return;
            }

            if (IsFiltered(dependent))
            {
                // WHY: A whole-table FK would impose graph participation rules on unrelated host rows.
                obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);
            }

            if (!keys.Any(key => key.EntityType == principal.EntityType
                && key.Properties.SequenceEqual(principalProperties)))
            {
                keys.Add(
                    new GraphPrincipalKeyRequirement(
                        principal.EntityType,
                        principalProperties,
                        createPrincipal));
            }

            if (!foreignKeys.Any(key => key.EntityType == dependent.EntityType
                && key.PrincipalEntityType == principal.EntityType
                && key.Properties.SequenceEqual(dependentProperties)
                && key.PrincipalProperties.SequenceEqual(principalProperties)))
            {
                foreignKeys.Add(
                    new GraphForeignKeyRequirement(
                        dependent.EntityType,
                        dependentProperties,
                        principal.EntityType,
                        principalProperties,
                        !IsFiltered(dependent)));
            }
        }

        void AddFeature(
            GraphBoundSource source,
            IReadOnlyList<IConventionProperty> scope
        )
        {
            if (!GraphSourceScope.IsAuxiliary(source.Kind))
            {
                return;
            }

            var chain = GraphSourceScope.Resolve(definition, source);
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
            AddIndex(
                indexes,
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

            AddIndex(
                indexes,
                root.EntityType,
                rootPrefix,
                [],
                false,
                true,
                "FeatureGraphScope");

            var physicalScope = definition.FixedInstanceKey is not null
                || (source.GraphKey is not null && principal.GraphKey is not null);

            if (!physicalScope)
            {
                // WHY: An inferred domain can match several physical parents. No child graph
                // column or global principal uniqueness exists to encode that relation as an FK.
                obligations.Add(GraphSchemaIntegrityObligation.NativeRelationshipIntegrity);
            }

            if (principal.Kind == GraphSourceKind.Edge
                && !definition.IsMultigraph)
            {
                AddSimpleOwner(source, owner, principal, scope);

                return;
            }

            var principalIdentity = Identity(definition, principal);

            if (physicalScope)
            {
                var pair = PhysicalScope(source, principal);
                AddRelationship(
                    source,
                    Tuple(pair.Dependent, ownerProperties),
                    principal,
                    Tuple(pair.Principal, principalIdentity));
            }
            else if (HasPrincipalKey(facts, principal.EntityType, principalIdentity))
            {
                // WHY: An actual globally unique Host key can protect existence. It does not
                // prove graph membership, which still requires the complete native owner chain.
                AddRelationship(source, ownerProperties, principal, principalIdentity);
            }
        }

        void AddOwnerLookup(
            GraphBoundSource principal
        )
        {
            var owner = GraphSourceScope.IsAuxiliary(principal.Kind)
                ? GraphSourceScope.OwnerRole(principal)
                    .KeyBinding!.Properties
                : [];

            AddLookup(principal, Identity(definition, principal), owner);

            if (principal.Kind != GraphSourceKind.Edge
                || definition.IsMultigraph)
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
        void AddLookup(
            GraphBoundSource source,
            IReadOnlyList<IConventionProperty> identity,
            IReadOnlyList<IConventionProperty> owner
        ) => AddIndex(
            indexes,
            source.EntityType,
            Tuple(identity, source.GraphKey?.Properties ?? [], owner, Locator(source.EntityType)),
            [],
            false,
            true,
            "FeatureDomainOwner");

        static IReadOnlyList<IConventionProperty> Locator(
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

        void AddSimpleOwner(
            GraphBoundSource source,
            GraphBoundRole role,
            GraphBoundSource principal,
            IReadOnlyList<IConventionProperty> scope
        )
        {
            var layout = SimpleOwnerLayout(role, principal);
            var whole = OwnsWholeTable(source, definitions);

            if (layout is null)
            {
                obligations.Add(GraphSchemaIntegrityObligation.OwnerKindIntegrity);
                obligations.Add(GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity);

                return;
            }

            var sql = whole
                ? policy.OwnerKindCheckSql(source.EntityType, layout.Kind, definition.Kind)
                : null;

            if (sql is not null)
            {
                kindChecks.Add(
                    new GraphOwnerKindCheckRequirement(
                        source.EntityType,
                        layout.Kind,
                        definition.Kind,
                        sql));
            }
            else
            {
                obligations.Add(GraphSchemaIntegrityObligation.OwnerKindIntegrity);
            }

            if (HasJoinBackedIdentity(definition, principal)
                || definition.Kind != GraphKind.Directed
                || layout.RequiresLiteralIntegrity)
            {
                // WHY: Joins and either orientation of an undirected key require a qualified owner resolver.
                obligations.Add(GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity);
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
                    || !policy.OwnerKindColumnsMatch(layout.Kind, parentKind, directed, undirected))
                {
                    obligations.Add(GraphSchemaIntegrityObligation.OwnerKindIntegrity);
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
                obligations.Add(GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity);
                return;
            }

            AddRelationship(source, Tuple(dependent), principal, Tuple(parent));
        }
    }

    /// <summary>Adds persistent storage and complete native witnesses to the same requirement lists.</summary>
    private static IReadOnlyList<GraphAdjacencyCheckRequirement> AddAdjacency(
        GraphBoundAdjacency adjacency,
        IGraphProviderModelPolicy policy,
        List<GraphIndexRequirement> indexes,
        List<GraphPrincipalKeyRequirement> keys,
        List<GraphForeignKeyRequirement> foreignKeys
    )
    {
        var header = adjacency.Table(GraphAdjacencyTableRole.Scope);
        var generation = adjacency.Table(GraphAdjacencyTableRole.Generation);
        var arc = adjacency.Table(
            adjacency.Definition.IsMultigraph
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        Key(header, adjacency.ScopeTuple(header), true);
        Key(generation, Scoped(generation), true);
        var target = Tuple(Scoped(generation), Named(generation, "ShapeDigest"));
        var active = Tuple(target, Named(generation, "CoverageValidated"));
        Key(generation, target);
        Key(generation, active);
        Foreign(generation, adjacency.ScopeTuple(generation), header, adjacency.ScopeTuple(header));
        Foreign(
            header,
            Tuple(
                adjacency.ScopeTuple(header),
                Named(header, "ActiveGeneration", "ActiveShape", "ActiveProof")),
            generation,
            active);

        Foreign(
            header,
            Tuple(adjacency.ScopeTuple(header), Named(header, "TargetGeneration", "TargetShape")),
            generation,
            target);

        foreach (var pair in adjacency.Tables.Where(pair => pair.Key is not GraphAdjacencyTableRole.Scope
            and not GraphAdjacencyTableRole.Generation))
        {
            Foreign(pair.Value, Scoped(pair.Value), generation, Scoped(generation));
        }

        var from = Endpoint(arc, "F", "FromNode");
        var to = Endpoint(arc, "T", "ToNode");
        var kind = Named(arc, "Kind");

        if (adjacency.Definition.IsMultigraph)
        {
            var owner = adjacency.Table(GraphAdjacencyTableRole.MultiOwner);
            var logical = Prefix(owner, "L", adjacency.Originals[0].LogicalComponents.Count);
            var ownerIdentity = Tuple(Scoped(owner), logical);
            Key(owner, ownerIdentity, true);
            Key(owner, Tuple(ownerIdentity, Named(owner, "Kind")));
            var child = Tuple(Scoped(arc), Prefix(arc, "L", logical.Count), kind);
            Key(arc, Tuple(child, Named(arc, "Orientation")), true);
            Foreign(arc, child, owner, Tuple(ownerIdentity, Named(owner, "Kind")), DeleteBehavior.Cascade);
        }
        else
        {
            Key(arc, Tuple(Scoped(arc), kind, from, to), true);
        }

        EndpointLookup(from, to, "AdjacencyOut");
        EndpointLookup(to, from, "AdjacencyIn");

        if (adjacency.CompactNodes)
        {
            var map = adjacency.Table(GraphAdjacencyTableRole.CompactNode);
            Key(map, Named(map, "Node"), true);
            var technical = Tuple(Scoped(map), Named(map, "Node"));
            Key(map, technical);
            Key(map, Tuple(Scoped(map), Prefix(map, "N", adjacency.Endpoints[0].Source.Key!.Components.Count)));
            Foreign(arc, Tuple(Scoped(arc), Named(arc, "FromNode")), map, technical);
            Foreign(arc, Tuple(Scoped(arc), Named(arc, "ToNode")), map, technical);
        }

        if (adjacency.CompactOriginals)
        {
            var map = adjacency.Table(GraphAdjacencyTableRole.CompactOriginal);
            var owner = adjacency.Definition.IsMultigraph
                ? adjacency.Table(GraphAdjacencyTableRole.MultiOwner)
                : arc;

            Key(map, Named(map, "Original"), true);
            var logicalCount = adjacency.Definition.IsMultigraph
                ? adjacency.Originals[0].LogicalComponents.Count
                : 0;

            var technical = Tuple(Scoped(map), Prefix(map, "L", logicalCount), Named(map, "Original"));
            Key(map, technical);
            Foreign(
                owner,
                Tuple(Scoped(owner), Prefix(owner, "L", logicalCount), Named(owner, "Original")),
                map,
                technical);

            // WHY: Use indexed traversal of the original list to append selected adjacency witness requirements in
            // their stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var originalIndex = 0; originalIndex < adjacency.Originals.Count; originalIndex++)
            {
                var original = adjacency.Originals[originalIndex];

                // WHY: Only the selected source witness is populated. Native uniqueness admits the
                // other null groups; an EF principal key would incorrectly make every group required.
                AddIndex(
                    indexes,
                    map,
                    Tuple(
                        Scoped(map),
                        map.FindProperty("Source") is { } source
                            ? [source]
                            : [],
                        original.Witness),
                    [],
                    true,
                    true,
                    "AdjacencyOriginalIdentity");
            }
        }

        // WHY: Use indexed traversal of the original list to append selected adjacency witness requirements in their
        // stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var originalIndex = 0; originalIndex < adjacency.Originals.Count; originalIndex++)
        {
            var original = adjacency.Originals[originalIndex];

            var dependent = (IConventionEntityType)original.Witness[0].DeclaringType;
            Foreign(dependent, original.Witness, original.PrincipalEntity, original.Principal, DeleteBehavior.Cascade);
        }

        // WHY: Use indexed traversal of the endpoint list to append selected adjacency witness requirements in their
        // stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var endpointIndex = 0; endpointIndex < adjacency.Endpoints.Count; endpointIndex++)
        {
            var endpoint = adjacency.Endpoints[endpointIndex];

            // WHY: Use indexed traversal of the use list to append selected adjacency witness requirements in their
            // stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var useIndex = 0; useIndex < endpoint.Uses.Count; useIndex++)
            {
                var use = endpoint.Uses[useIndex];

                Foreign(use.EntityType, use.Witness, endpoint.PrincipalEntity, use.Principal, DeleteBehavior.Cascade);
            }
        }

        var checks = policy.AdjacencyChecks(adjacency);
        var required = adjacency
            .RequiredChecks()
            .ToHashSet();

        if (checks.Count != required.Count
            || checks.Any(check => string.IsNullOrWhiteSpace(check.Sql)
                || !required.Remove((check.EntityType, check.Purpose)))
            || required.Count != 0)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.NativeFacetUnsupported,
                "Selected adjacency requires total native CHECK predicates from the actual provider.");
        }

        return checks;

        void EndpointLookup(
            IReadOnlyList<IConventionProperty> endpoint,
            IReadOnlyList<IConventionProperty> opposite,
            string purpose
        )
        {
            var leading = Tuple(adjacency.ScopeTuple(arc), endpoint, Named(arc, "Generation"));
            var reference = Tuple(leading, kind, opposite);
            var logical = adjacency.Definition.IsMultigraph
                ? Prefix(arc, "L", adjacency.Originals[0].LogicalComponents.Count)
                : [];

            var candidate = Tuple(leading, logical, kind, opposite);

            // WHY: Candidate reads bind both endpoint and original identity. Keep that complete
            // prefix searchable, but never reject an existing wide domain to widen its lookup index.
            var selected = logical.Count != 0 && policy.CanCreateOptionalIndex(candidate)
                ? candidate
                : reference;

            AddIndex(
                indexes,
                arc,
                selected,
                [],
                false,
                true,
                purpose);
        }

        IReadOnlyList<IConventionProperty> Scoped(
            IConventionEntityType entity
        ) => Tuple(adjacency.ScopeTuple(entity), Named(entity, "Generation"));

        static IReadOnlyList<IConventionProperty> Named(
            IConventionEntityType entity,
            params string[] names
        ) => GraphBoundAdjacency.Properties(entity, names);

        static IReadOnlyList<IConventionProperty> Prefix(
            IConventionEntityType entity,
            string prefix,
            int count
        ) => GraphBoundAdjacency.Properties(
            entity,
            Enumerable
                .Range(0, count)
                .Select(index => prefix + index.ToString(CultureInfo.InvariantCulture)));

        IReadOnlyList<IConventionProperty> Endpoint(
            IConventionEntityType entity,
            string prefix,
            string compact
        ) => adjacency.CompactNodes
            ? Named(entity, compact)
            : Prefix(entity, prefix, adjacency.NodeReference.Count);

        void Key(
            IConventionEntityType entity,
            IReadOnlyList<IConventionProperty> properties,
            bool primary = false
        ) => keys.Add(new GraphPrincipalKeyRequirement(entity, properties, true, primary));

        void Foreign(
            IConventionEntityType dependent,
            IReadOnlyList<IConventionProperty> properties,
            IConventionEntityType principal,
            IReadOnlyList<IConventionProperty> principalProperties,
            DeleteBehavior deleteBehavior = DeleteBehavior.Restrict
        )
        {
            Key(principal, principalProperties);
            foreignKeys.Add(
                new GraphForeignKeyRequirement(
                    dependent,
                    properties,
                    principal,
                    principalProperties,
                    true,
                    deleteBehavior));

            AddIndex(
                indexes,
                dependent,
                properties,
                [],
                false,
                true,
                "AdjacencyForeignKey");
        }
    }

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

    internal static bool HasJoinBackedIdentity(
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
            .ToArray())
        : Identity(definition, source);

    internal static IReadOnlyList<IConventionProperty> Identity(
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

        AddIndex(
            indexes,
            source.EntityType,
            properties.AsReadOnly(),
            directions.AsReadOnly(),
            false,
            true,
            purpose);
    }

    private static void AddIndex(
        List<GraphIndexRequirement> indexes,
        IConventionEntityType entity,
        IReadOnlyList<IConventionProperty> properties,
        ReadOnlyCollection<bool> descending,
        bool unique,
        bool createWhenMissing,
        string purpose
    )
    {
        if (properties.Count == 0)
        {
            return;
        }

        var directions = descending.Count == 0
            ? Array.AsReadOnly(new bool[properties.Count])
            : descending;

        if (indexes.Any(index => index.EntityType == entity
            && index.IsUnique == unique
            && index.Properties.SequenceEqual(properties)
            && index.Descending.SequenceEqual(directions)))
        {
            return;
        }

        indexes.Add(new GraphIndexRequirement(entity, properties, directions, unique, createWhenMissing, purpose));
    }
}
