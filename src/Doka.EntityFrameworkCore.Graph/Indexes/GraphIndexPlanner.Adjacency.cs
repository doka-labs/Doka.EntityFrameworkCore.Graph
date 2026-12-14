namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphIndexPlanner
{
    /// <summary>Plans only derived adjacency tables, their generation fences and exact native witnesses.</summary>
    private readonly struct AdjacencyRequirements
    {
        private readonly GraphBoundAdjacency _adjacency;
        private readonly IGraphProviderModelPolicy _policy;
        private readonly List<GraphIndexRequirement> _indexes;
        private readonly List<GraphPrincipalKeyRequirement> _keys;
        private readonly List<GraphForeignKeyRequirement> _foreignKeys;
        private readonly IConventionEntityType _header;
        private readonly IConventionEntityType _generation;
        private readonly IConventionEntityType _arc;

        internal AdjacencyRequirements(
            GraphBoundAdjacency adjacency,
            IGraphProviderModelPolicy policy,
            List<GraphIndexRequirement> indexes,
            List<GraphPrincipalKeyRequirement> keys,
            List<GraphForeignKeyRequirement> foreignKeys
        )
        {
            _adjacency = adjacency;
            _policy = policy;
            _indexes = indexes;
            _keys = keys;
            _foreignKeys = foreignKeys;

            _header = _adjacency.Table(GraphAdjacencyTableRole.Scope);
            _generation = _adjacency.Table(GraphAdjacencyTableRole.Generation);
            _arc = _adjacency.Table(
                _adjacency.Definition.IsMultigraph
                    ? GraphAdjacencyTableRole.MultiArc
                    : GraphAdjacencyTableRole.SimpleArc);
        }

        /// <summary>Combines generation fences, original/endpoint identities and native check coverage.</summary>
        internal IReadOnlyList<GraphAdjacencyCheckRequirement> Build()
        {
            AddGeneration();
            var from = Endpoint(_arc, "F", "FromNode");
            var to = Endpoint(_arc, "T", "ToNode");
            var kind = Named(_arc, "Kind");
            AddArcIdentity(from, to, kind);
            AddCompactNodes();
            AddCompactOriginals();
            AddWitnessRelationships();

            return QualifyChecks();
        }

        /// <summary>Builds generation ownership and active/target publication fences.</summary>
        private void AddGeneration()
        {
            Key(_header, _adjacency.ScopeTuple(_header), true);
            Key(_generation, Scoped(_generation), true);
            var target = Tuple(Scoped(_generation), Named(_generation, "ShapeDigest"));
            var active = Tuple(target, Named(_generation, "CoverageValidated"));
            Key(_generation, target);
            Key(_generation, active);
            Foreign(_generation, _adjacency.ScopeTuple(_generation), _header, _adjacency.ScopeTuple(_header));
            Foreign(
                _header,
                Tuple(
                    _adjacency.ScopeTuple(_header),
                    Named(_header, "ActiveGeneration", "ActiveShape", "ActiveProof")),
                _generation,
                active);

            Foreign(
                _header,
                Tuple(_adjacency.ScopeTuple(_header), Named(_header, "TargetGeneration", "TargetShape")),
                _generation,
                target);

            foreach (var pair in _adjacency.Tables.Where(pair => pair.Key is not GraphAdjacencyTableRole.Scope
                and not GraphAdjacencyTableRole.Generation))
            {
                Foreign(pair.Value, Scoped(pair.Value), _generation, Scoped(_generation));
            }
        }

        /// <summary>Plans the selected simple or multiple original identity and both read directions.</summary>
        private void AddArcIdentity(
            IReadOnlyList<IConventionProperty> from,
            IReadOnlyList<IConventionProperty> to,
            IReadOnlyList<IConventionProperty> kind
        )
        {
            if (_adjacency.Definition.IsMultigraph)
            {
                var owner = _adjacency.Table(GraphAdjacencyTableRole.MultiOwner);
                var logical = Prefix(owner, "L", _adjacency.Originals[0].LogicalComponents.Count);
                var ownerIdentity = Tuple(Scoped(owner), logical);
                Key(owner, ownerIdentity, true);
                Key(owner, Tuple(ownerIdentity, Named(owner, "Kind")));
                var child = Tuple(Scoped(_arc), Prefix(_arc, "L", logical.Count), kind);
                Key(_arc, Tuple(child, Named(_arc, "Orientation")), true);
                Foreign(_arc, child, owner, Tuple(ownerIdentity, Named(owner, "Kind")), DeleteBehavior.Cascade);
            }
            else
            {
                Key(_arc, Tuple(Scoped(_arc), kind, from, to), true);
            }

            EndpointLookup(from, to, kind, "AdjacencyOut");
            EndpointLookup(to, from, kind, "AdjacencyIn");
        }

        /// <summary>Plans optional compact endpoint identity and complete transport relationships.</summary>
        private void AddCompactNodes()
        {
            if (_adjacency.CompactNodes)
            {
                var map = _adjacency.Table(GraphAdjacencyTableRole.CompactNode);
                Key(map, Named(map, "Node"), true);
                var technical = Tuple(Scoped(map), Named(map, "Node"));
                Key(map, technical);
                Key(map, Tuple(Scoped(map), Prefix(map, "N", _adjacency.Endpoints[0].Source.Key!.Components.Count)));
                Foreign(_arc, Tuple(Scoped(_arc), Named(_arc, "FromNode")), map, technical);
                Foreign(_arc, Tuple(Scoped(_arc), Named(_arc, "ToNode")), map, technical);
            }
        }

        /// <summary>Plans optional compact original identity and source-qualified witness uniqueness.</summary>
        private void AddCompactOriginals()
        {
            if (_adjacency.CompactOriginals)
            {
                var map = _adjacency.Table(GraphAdjacencyTableRole.CompactOriginal);
                var owner = _adjacency.Definition.IsMultigraph
                    ? _adjacency.Table(GraphAdjacencyTableRole.MultiOwner)
                    : _arc;

                Key(map, Named(map, "Original"), true);
                var logicalCount = _adjacency.Definition.IsMultigraph
                    ? _adjacency.Originals[0].LogicalComponents.Count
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
                for (var originalIndex = 0; originalIndex < _adjacency.Originals.Count; originalIndex++)
                {
                    var original = _adjacency.Originals[originalIndex];

                    // WHY: Only the selected source witness is populated. Native uniqueness admits the
                    // other null groups; an EF principal key would incorrectly make every group required.
                    GraphIndexRequirement.AddTo(
                        _indexes,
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
        }

        /// <summary>Attaches every selected original and endpoint to its complete native principal.</summary>
        private void AddWitnessRelationships()
        {
            // WHY: Append original adjacency witnesses by their existing ordered index.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var originalIndex = 0; originalIndex < _adjacency.Originals.Count; originalIndex++)
            {
                var original = _adjacency.Originals[originalIndex];

                var dependent = (IConventionEntityType)original.Witness[0].DeclaringType;
                Foreign(
                    dependent,
                    original.Witness,
                    original.PrincipalEntity,
                    original.Principal,
                    GraphAdjacencyDescriptor.OriginalDelete(dependent.Model, _policy.ProviderName));
            }

            // WHY: Append endpoint adjacency witnesses by their existing ordered index.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var endpointIndex = 0; endpointIndex < _adjacency.Endpoints.Count; endpointIndex++)
            {
                var endpoint = _adjacency.Endpoints[endpointIndex];

                // WHY: Use indexed traversal of the use list to append selected adjacency witness requirements in their
                // stored order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var useIndex = 0; useIndex < endpoint.Uses.Count; useIndex++)
                {
                    var use = endpoint.Uses[useIndex];

                    Foreign(
                        use.EntityType,
                        use.Witness,
                        endpoint.PrincipalEntity,
                        use.Principal,
                        GraphAdjacencyEndpointDeletion.For(_policy.ProviderName, _adjacency.CompactNodes));
                }
            }
        }

        /// <summary>Requires total provider CHECK coverage for the selected derived layout.</summary>
        private IReadOnlyList<GraphAdjacencyCheckRequirement> QualifyChecks()
        {
            var checks = _policy.AdjacencyChecks(_adjacency);
            var required = _adjacency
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
        }

        /// <summary>Chooses the complete searchable read prefix without narrowing a wide stored domain.</summary>
        private void EndpointLookup(
            IReadOnlyList<IConventionProperty> endpoint,
            IReadOnlyList<IConventionProperty> opposite,
            IReadOnlyList<IConventionProperty> kind,
            string purpose
        )
        {
            var leading = Tuple(_adjacency.ScopeTuple(_arc), endpoint, Named(_arc, "Generation"));
            var reference = Tuple(leading, kind, opposite);
            var logical = _adjacency.Definition.IsMultigraph
                ? Prefix(_arc, "L", _adjacency.Originals[0].LogicalComponents.Count)
                : [];

            var candidate = Tuple(leading, logical, kind, opposite);

            // WHY: Candidate reads bind both endpoint and original identity. Keep that complete
            // prefix searchable, but never reject an existing wide domain to widen its lookup index.
            var selected = logical.Count != 0 && _policy.CanCreateOptionalIndex(candidate)
                ? candidate
                : reference;

            GraphIndexRequirement.AddTo(
                _indexes,
                _arc,
                selected,
                [],
                false,
                true,
                purpose);
        }

        /// <summary>Builds the exact adjacency scope and generation tuple.</summary>
        private IReadOnlyList<IConventionProperty> Scoped(
            IConventionEntityType entity
        ) => Tuple(_adjacency.ScopeTuple(entity), Named(entity, "Generation"));

        /// <summary>Resolves required physical properties in the supplied name order.</summary>
        private static IReadOnlyList<IConventionProperty> Named(
            IConventionEntityType entity,
            params string[] names
        ) => GraphBoundAdjacency.Properties(entity, names);

        /// <summary>Resolves the complete ordered canonical component prefix.</summary>
        private static IReadOnlyList<IConventionProperty> Prefix(
            IConventionEntityType entity,
            string prefix,
            int count
        ) => GraphBoundAdjacency.Properties(
            entity,
            Enumerable
                .Range(0, count)
                .Select(index => prefix + index.ToString(CultureInfo.InvariantCulture)));

        /// <summary>Selects compact transport or the complete canonical endpoint tuple.</summary>
        private IReadOnlyList<IConventionProperty> Endpoint(
            IConventionEntityType entity,
            string prefix,
            string compact
        ) => _adjacency.CompactNodes
            ? Named(entity, compact)
            : Prefix(entity, prefix, _adjacency.NodeReference.Count);

        /// <summary>Adds one planned principal-key requirement to the existing plan buffer.</summary>
        private void Key(
            IConventionEntityType entity,
            IReadOnlyList<IConventionProperty> properties,
            bool primary = false
        ) => _keys.Add(new GraphPrincipalKeyRequirement(entity, properties, true, primary));

        /// <summary>Plans the complete principal, relationship and dependent access path together.</summary>
        private void Foreign(
            IConventionEntityType dependent,
            IReadOnlyList<IConventionProperty> properties,
            IConventionEntityType principal,
            IReadOnlyList<IConventionProperty> principalProperties,
            DeleteBehavior deleteBehavior = DeleteBehavior.Restrict
        )
        {
            Key(principal, principalProperties);
            _foreignKeys.Add(
                new GraphForeignKeyRequirement(
                    dependent,
                    properties,
                    principal,
                    principalProperties,
                    true,
                    deleteBehavior));

            GraphIndexRequirement.AddTo(
                _indexes,
                dependent,
                properties,
                [],
                false,
                true,
                "AdjacencyForeignKey");
        }
    }
}
