namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphIndexPlanner
{
    private readonly partial struct Requirements
    {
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
    }
}
