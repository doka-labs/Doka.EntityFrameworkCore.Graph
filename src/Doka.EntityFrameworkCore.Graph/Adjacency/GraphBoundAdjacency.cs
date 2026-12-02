namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns transient adjacency bindings inside the existing compiler and schema pipeline only.</summary>
internal sealed class GraphBoundAdjacency
{
    internal GraphBoundAdjacency(
        GraphBoundDefinition definition,
        GraphAdjacencyDeclaration declaration,
        IReadOnlyList<GraphBoundKeyComponent> scope,
        IReadOnlyList<GraphBoundKeyComponent> nodeReference,
        IReadOnlyList<GraphBoundAdjacencyOriginal> originals,
        IReadOnlyList<GraphBoundAdjacencyEndpoint> endpoints,
        bool compactNodes,
        bool compactOriginals
    )
    {
        Definition = definition;
        Declaration = declaration;
        Scope = GraphAdjacencyDescriptor.Freeze(scope);
        NodeReference = GraphAdjacencyDescriptor.Freeze(nodeReference);
        Originals = GraphAdjacencyDescriptor.Freeze(originals);
        Endpoints = GraphAdjacencyDescriptor.Freeze(endpoints);
        CompactNodes = compactNodes;
        CompactOriginals = compactOriginals;
    }

    internal GraphBoundDefinition Definition { get; }
    internal GraphAdjacencyDeclaration Declaration { get; }
    internal IReadOnlyList<GraphBoundKeyComponent> Scope { get; }
    internal IReadOnlyList<GraphBoundKeyComponent> NodeReference { get; private set; }
    internal IReadOnlyList<GraphBoundAdjacencyOriginal> Originals { get; }
    internal IReadOnlyList<GraphBoundAdjacencyEndpoint> Endpoints { get; }
    internal bool CompactNodes { get; private set; }
    internal bool CompactOriginals { get; private set; }
    internal Dictionary<GraphAdjacencyTableRole, IConventionEntityType> Tables { get; } = [];
    internal List<GraphAdjacencyColumnBinding> Columns { get; } = [];

    /// <summary>
    /// Owns the complete invariant inventory; the native policy supplies each required SQL predicate.
    /// </summary>
    internal IEnumerable<(IConventionEntityType Entity, string Purpose)> RequiredChecks()
    {
        foreach (var (role, entity) in Tables)
        {
            if (Scope.Count == 0)
            {
                yield return (entity, "ScopeSlot");
            }

            if (role is GraphAdjacencyTableRole.Scope)
            {
                foreach (var purpose in new[] { "NextGeneration", "ActiveTuple", "TargetTuple", "DistinctTarget" })
                {
                    yield return (entity, purpose);
                }

                if (Declaration.OnlineRebuild)
                {
                    yield return (entity, "OnlineTuple");
                }

                continue;
            }

            yield return (entity, "Generation");

            if (role is GraphAdjacencyTableRole.Generation)
            {
                yield return (entity, "ShapeFormat");
                yield return (entity, "CoverageProof");

                continue;
            }

            if (entity.FindProperty("FromNode") is not null
                || entity.FindProperty("ToNode") is not null)
            {
                yield return (entity, "NodeReference");
            }

            if (role is not GraphAdjacencyTableRole.CompactOriginal
                && entity.FindProperty("Original") is not null)
            {
                yield return (entity, "OriginalReference");
            }

            if (entity.FindProperty("Kind") is not null)
            {
                yield return (entity, "Kind");
            }

            if (role is GraphAdjacencyTableRole.SimpleArc or GraphAdjacencyTableRole.MultiArc)
            {
                yield return (entity, "Orientation");

                if (!Definition.AllowSelfEdges)
                {
                    yield return (entity, "NoSelf");
                }

                if (Originals.Count == 0)
                {
                    yield return (entity, "NoOriginalSource");
                }
            }

            if (Originals.Any(original => original.Witness.Count != 0 && original.Witness[0].DeclaringType == entity))
            {
                yield return (entity, "OriginalWitness");
            }

            foreach (var side in Enum.GetValues<GraphAdjacencyEndpointSide>())
            {
                if (Endpoints.Any(endpoint => endpoint.Uses.Any(use => use.EntityType == entity && use.Side == side)))
                {
                    yield return (entity, side + "Witness");
                }
            }
        }
    }

    internal void SelectReferences(
        IReadOnlyList<GraphBoundKeyComponent> nodeReference,
        bool compactNodes,
        bool compactOriginals
    )
    {
        NodeReference = GraphAdjacencyDescriptor.Freeze(nodeReference);
        CompactNodes = compactNodes;
        CompactOriginals = compactOriginals;
    }

    internal IConventionEntityType Table(
        GraphAdjacencyTableRole role
    ) => Tables.TryGetValue(role, out var entity)
        ? entity
        : throw new GraphMappingException(
            GraphMappingFailureReason.SchemaConflict,
            "A selected adjacency role is missing its actual model table.");

    internal IReadOnlyList<IConventionProperty> ScopeTuple(
        IConventionEntityType entity
    ) => Properties(
        entity,
        Scope.Count == 0
            ? ["ScopeSlot"]
            : Enumerable
                .Range(0, Scope.Count)
                .Select(index => "S" + index.ToString(CultureInfo.InvariantCulture))
                .ToArray());

    internal static IReadOnlyList<IConventionProperty> Properties(
        IConventionEntityType entity,
        IEnumerable<string> names
    ) => Array.AsReadOnly(
        names
            .Select(name => entity.FindProperty(name)
                ?? throw new GraphMappingException(
                    GraphMappingFailureReason.SchemaConflict,
                    $"An adjacency tuple lost its declared component '{name}'."))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());
}
