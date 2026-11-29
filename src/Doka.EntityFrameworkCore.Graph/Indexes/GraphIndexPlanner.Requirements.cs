namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphIndexPlanner
{
    /// <summary>Accumulates schema requirement families in plan order using stack-owned coordination.</summary>
    private readonly struct Requirements
    {
        private readonly GraphBoundDefinition _definition;
        private readonly IGraphProviderModelPolicy _policy;
        private readonly IReadOnlyList<GraphBoundDefinition>? _definitions;
        private readonly GraphProviderModelFacts _facts;
        private readonly List<GraphIndexRequirement> _indexes;
        private readonly List<GraphPrincipalKeyRequirement> _keys;
        private readonly List<GraphForeignKeyRequirement> _foreignKeys;
        private readonly List<GraphPrivateProofRequirement> _proofs;
        private readonly List<GraphOwnerKindCheckRequirement> _kindChecks;
        private readonly HashSet<GraphSchemaIntegrityObligation> _obligations;
        private readonly GraphBoundSource[] _nodes;
        private readonly GraphBoundSource[] _instances;

        // WHY: This value groups existing owned requirement buffers without allocating a builder object or delegates.
        internal Requirements(
            GraphBoundDefinition definition,
            IGraphProviderModelPolicy policy,
            IReadOnlyList<GraphBoundDefinition>? definitions
        )
        {
            _definition = definition;
            _policy = policy;
            _definitions = definitions;
            _facts = _policy.Capture(_definition);

            _indexes = [];
            _keys = [];
            _foreignKeys = [];
            _proofs = [];
            _kindChecks = [];
            _obligations = [];
            _nodes = _definition
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            _instances = _definition
                .Sources
                .Where(source => source.Kind == GraphSourceKind.Instance)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        /// <summary>Combines source, proof and adjacency requirements before qualifying native access paths.</summary>
        internal GraphSchemaPlan Build()
        {
            var facts = _facts;

            if (_nodes.Length > 1)
            {
                _obligations.Add(GraphSchemaIntegrityObligation.MultiSourceNodeIdentity);
            }

            if (_definition.Sources.Count(source => source.Kind is GraphSourceKind.Edge) > 1)
            {
                _obligations.Add(GraphSchemaIntegrityObligation.MultiSourceEdgeIdentity);
            }

            AddSources();
            AddHostReadProofs();
            AddPrivateProofs();

            var adjacencyChecks = _definition.Adjacency is { } adjacency
                ? new AdjacencyRequirements(adjacency, _policy, _indexes, _keys, _foreignKeys).Build()
                : [];

            for (var index = 0; index < _indexes.Count; index++)
            {
                var requirement = _indexes[index];

                if (requirement.Purpose is "DefaultOrder" or "Forward" or "Reverse"
                    && !requirement.IsUnique
                    && !_policy.CanCreateOptionalIndex(requirement.Properties))
                {
                    // WHY: An optional accelerator must not constrain the full stored value domain.
                    // Native ORDER BY remains exact when this complete tuple cannot be indexed.
                    _indexes[index] = requirement with { CreateWhenMissing = false };
                }
            }

            if (facts.RequiresAccessPathQualification
                || _indexes.Any(requirement => !GraphIndexReconciler.HasQualifiedAccessPath(requirement, facts)))
            {
                _obligations.Add(GraphSchemaIntegrityObligation.NativeAccessPathQualification);
            }

            return new GraphSchemaPlan(
                _definition,
                facts,
                _indexes.AsReadOnly(),
                _keys.AsReadOnly(),
                _foreignKeys.AsReadOnly(),
                _proofs.AsReadOnly(),
                _kindChecks.AsReadOnly(),
                Array.AsReadOnly(
                    _obligations
                        .OrderBy(value => value)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray()),
                _policy,
                adjacencyChecks);
        }

        /// <summary>Plans each source through its identity, relationship, feature and proof owners.</summary>
        private void AddSources()
        {
            // WHY: Indexed traversal preserves the stored source requirement order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < _definition.Sources.Count; sourceIndex++)
            {
                AddSource(_definition.Sources[sourceIndex]);
            }
        }

        /// <summary>Plans ordered access paths and physical relationships for one declared source.</summary>
        private void AddSource(
            GraphBoundSource source
        )
        {
            var scope = source.GraphKey?.Properties ?? [];
            var identity = Identity(_definition, source);
            AddSourceIdentity(source, scope, identity);

            if (source.Order.Count > 0)
            {
                AddOrderedIndex(_indexes, source, scope, identity, "DefaultOrder");
            }

            if (source.Kind == GraphSourceKind.Edge)
            {
                AddOrderedIndex(
                    _indexes,
                    source,
                    Tuple(scope, source.SourceKey?.Properties ?? []),
                    identity,
                    "Forward");

                AddOrderedIndex(
                    _indexes,
                    source,
                    Tuple(scope, source.TargetKey?.Properties ?? []),
                    identity,
                    "Reverse");

                AddEndpoint(source, source.SourceKey);
                AddEndpoint(source, source.TargetKey);
            }

            if (_instances.Length == 1
                && source.Kind != GraphSourceKind.Instance
                && scope.Count > 0
                && _instances[0].GraphKey is { } graphKey)
            {
                _ = graphKey;
                var pair = PhysicalScope(source, _instances[0]);

                if (pair.Complete
                    && pair.Dependent.Count > 0)
                {
                    AddRelationship(source, pair.Dependent, _instances[0], pair.Principal);
                }
            }

            AddFeature(source, scope);

            AddSourceProof(source, identity);
        }

        /// <summary>Owns identity uniqueness requirements and their unresolved integrity obligations.</summary>
        private void AddSourceIdentity(
            GraphBoundSource source,
            IReadOnlyList<IConventionProperty> scope,
            IReadOnlyList<IConventionProperty> identity
        )
        {
            var completeIdentity = Tuple(scope, identity);
            var filtered = IsFiltered(source);

            // WHY: Owner-derived scope is not a physical column. A rule key must not become
            // globally unique merely because its canonical graph address is resolved through an owner.
            var canCreateIdentity = !filtered
                && !(GraphSourceScope.IsAuxiliary(source.Kind)
                    && source.GraphKey is null
                    && _definition.FixedInstanceKey is null)
                && (source.Kind != GraphSourceKind.Edge
                    || _definition.IsMultigraph
                    || _definition.Kind == GraphKind.Directed);

            if (filtered
                && completeIdentity.Count > 0
                && !HasPrincipalKey(_facts, source.EntityType, completeIdentity))
            {
                _obligations.Add(GraphSchemaIntegrityObligation.FilteredSourceIdentity);
            }

            if (source.Kind == GraphSourceKind.Edge
                && _definition is { IsMultigraph: false, Kind: GraphKind.Undirected or GraphKind.Mixed })
            {
                // WHY: Ordered pair uniqueness does not prevent the reverse representation of an undirected edge.
                _obligations.Add(GraphSchemaIntegrityObligation.UndirectedSimpleIdentity);
            }

            if (completeIdentity.Count > 0
                && source.Kind is GraphSourceKind.Instance
                    or GraphSourceKind.Node
                    or GraphSourceKind.HostNode
                    or GraphSourceKind.Edge
                    or GraphSourceKind.Recurrence)
            {
                GraphIndexRequirement.AddTo(
                    _indexes,
                    source.EntityType,
                    completeIdentity,
                    [],
                    true,
                    canCreateIdentity,
                    "Identity");
            }
        }

        /// <summary>Derives private storage requirements from the exact owner address.</summary>
        private void AddSourceProof(
            GraphBoundSource source,
            IReadOnlyList<IConventionProperty> identity
        )
        {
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
                        .Resolve(_definition, source)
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

                _proofs.Add(
                    new GraphPrivateProofRequirement(
                        source,
                        storage,
                        proofGraph?.Properties ?? [],
                        proofIdentity,
                        proofGraph?.Components,
                        ownerComponents));

                if (ownerComponents.Any(component => component.Literal is not null)
                    && HasJoinBackedIdentity(_definition, source))
                {
                    _obligations.Add(GraphSchemaIntegrityObligation.JoinBackedOwnerIntegrity);
                }
            }
        }

        /// <summary>Collects the complete physical ranges used by declared Host-read proofs.</summary>
        private void AddHostReadProofs()
        {
            // WHY: Keep ordered index access to assemble requirements in their existing source and proof order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var proofIndex = 0; proofIndex < _definition.HostReadProofs.Count; proofIndex++)
            {
                var proof = _definition.HostReadProofs[proofIndex];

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
        }

        /// <summary>Adds instance proof storage and existing private address identity paths.</summary>
        private void AddPrivateProofs()
        {
            if (_definition.PrivateInstanceProofs is { } instanceStorage)
            {
                // WHY: A global proof spans every actual instance branch. One branch's literal
                // coordinates cannot become a restriction on the complete logical instance family.
                var family = _definition.FixedInstanceKey is null
                    ? Array.AsReadOnly(
                        _instances
                            .Select(instance => instance.GraphKey!)

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray())
                    : null;

                _proofs.Add(
                    new GraphPrivateProofRequirement(
                        null,
                        instanceStorage,
                        [],
                        [],
                        InstanceGraphFamily: family));
            }

            // WHY: Keep ordered index access to assemble requirements in their existing source and proof order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var proofIndex = 0; proofIndex < _proofs.Count; proofIndex++)
            {
                var proof = _proofs[proofIndex];

                var entityName = GraphConstraintReconciler.ProofEntityName(_definition, proof.Source);
                var entity = _definition.Sources.Count == 0
                    ? null
                    : _definition
                        .Sources[0]
                        .EntityType
                        .Model
                        .FindEntityType(entityName);

                if (entity?.FindPrimaryKey() is { } key)
                {
                    GraphIndexRequirement.AddTo(
                        _indexes,
                        entity,
                        key.Properties,
                        [],
                        true,
                        false,
                        "PrivateProofIdentity");
                }
            }
        }

        /// <summary>Adds a complete physical equality range for one declared Host-read domain.</summary>
        private void AddProofRange(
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
            GraphIndexRequirement.AddTo(
                _indexes,
                entity,
                prefix,
                [],
                false,
                true,
                "HostReadDomain");
        }

        /// <summary>
        /// Resolves one endpoint to a complete physical principal or records its remaining obligation.
        /// </summary>
        private void AddEndpoint(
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
                _ when endpoint.PrincipalEntityType is { } principal => _nodes
                    .Where(node => node.EntityType == principal)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                _ => _nodes,
            };

            if (candidates.Length != 1)
            {
                _obligations.Add(GraphSchemaIntegrityObligation.MultiSourceEndpointIntegrity);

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

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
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

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();

                principalProperties = scope
                    .Principal
                    .Concat(endpoint.PrincipalKey ?? node.Key?.Properties ?? [])
                    .ToArray();
            }

            if (dependent.Length == 0
                || !PreservesPhysicalPairs(dependent, principalProperties))
            {
                _obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);

                return;
            }

            AddRelationship(edge, Tuple(dependent), node, Tuple(principalProperties));
        }

        /// <summary>Matches dependent and principal graph coordinates without inventing physical columns.</summary>
        private (
            IReadOnlyList<IConventionProperty> Dependent,
            IReadOnlyList<IConventionProperty> Principal,
            bool Complete
            )
            PhysicalScope(
                GraphBoundSource dependent,
                GraphBoundSource principal
            ) => PhysicalComponents(dependent.GraphKey?.Components ?? [], principal.GraphKey?.Components ?? []);

        /// <summary>Captures congruent mapped pairs and records missing canonical-coordinate integrity.</summary>
        private (
            IReadOnlyList<IConventionProperty> Dependent,
            IReadOnlyList<IConventionProperty> Principal,
            bool Complete
            )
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
                _obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);
            }

            return (Tuple(dependentProperties), Tuple(principalProperties), complete);
        }

        /// <summary>Requires repeated dependent columns to preserve exactly the principal alias pattern.</summary>
        private static bool PreservesPhysicalPairs(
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

        /// <summary>Collects one complete qualified native key and foreign-key requirement.</summary>
        private void AddRelationship(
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
            var hasPrincipal = HasPrincipalKey(_facts, principal.EntityType, principalProperties);

            if (principalIsFiltered)
            {
                _obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);
            }

            if (dependentProperties
                .Where((property, index) =>
                    (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType)
                    != (Nullable.GetUnderlyingType(principalProperties[index].ClrType)
                        ?? principalProperties[index].ClrType))
                .Any())
            {
                // WHY: EF foreign keys require matching model CLR types even when native converters share a type.
                _obligations.Add(GraphSchemaIntegrityObligation.NativeRelationshipIntegrity);
                return;
            }

            if (principalIsFiltered && !hasPrincipal)
            {
                return;
            }

            if (IsFiltered(dependent))
            {
                // WHY: A whole-table FK would impose graph participation rules on unrelated host rows.
                _obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);
            }

            if (_keys.All(key => !(key.EntityType == principal.EntityType
                && key.Properties.SequenceEqual(principalProperties))))
            {
                _keys.Add(
                    new GraphPrincipalKeyRequirement(
                        principal.EntityType,
                        principalProperties,
                        createPrincipal));
            }

            if (_foreignKeys.All(key => !(key.EntityType == dependent.EntityType
                && key.PrincipalEntityType == principal.EntityType
                && key.Properties.SequenceEqual(dependentProperties)
                && key.PrincipalProperties.SequenceEqual(principalProperties))))
            {
                _foreignKeys.Add(
                    new GraphForeignKeyRequirement(
                        dependent.EntityType,
                        dependentProperties,
                        principal.EntityType,
                        principalProperties,
                        !IsFiltered(dependent)));
            }
        }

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
