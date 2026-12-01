namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphIndexPlanner
{
    /// <summary>Accumulates schema requirement families in plan order using stack-owned coordination.</summary>
    private readonly partial struct Requirements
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
    }
}
