namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalAdjacencyChecks
{
    /// <summary>Adds common generation references and generation-publication invariants.</summary>
    private static void AddGenerationChecks(
        ISqlGenerationHelper sql,
        List<GraphAdjacencyCheckRequirement> checks,
        IConventionEntityType entity,
        GraphAdjacencyTableRole role
    )
    {
        Add(checks, entity, "Generation", $"{Named(sql, entity, "Generation")} > 0");

        // WHY: Generated identifiers are checked by their allocator and every consuming reference;
        // this common predicate set must also work on engines forbidding identity-column CHECKs.
        if (entity.FindProperty("FromNode") is not null
            || entity.FindProperty("ToNode") is not null)
        {
            Add(
                checks,
                entity,
                "NodeReference",
                $"{Named(sql, entity, "FromNode")} > 0 AND {Named(sql, entity, "ToNode")} > 0");
        }

        if (role is not GraphAdjacencyTableRole.CompactOriginal
            && entity.FindProperty("Original") is not null)
        {
            Add(checks, entity, "OriginalReference", $"{Named(sql, entity, "Original")} > 0");
        }

        if (role is GraphAdjacencyTableRole.Generation)
        {
            Add(checks, entity, "ShapeFormat", $"{Named(sql, entity, "ShapeFormat")} > 0");
            Add(checks, entity, "CoverageProof", $"{Named(sql, entity, "CoverageValidated")} IN (0, 1)");
        }
    }

    /// <summary>Adds structural kind, orientation and self-edge constraints.</summary>
    private static void AddArcChecks(
        GraphBoundAdjacency adjacency,
        ISqlGenerationHelper sql,
        List<GraphAdjacencyCheckRequirement> checks,
        IConventionEntityType entity,
        GraphAdjacencyTableRole role
    )
    {
        if (entity.FindProperty("Kind") is not null)
        {
            var kind = Named(sql, entity, "Kind");
            Add(
                checks,
                entity,
                "Kind",
                adjacency.Definition.Kind switch
                {
                    GraphKind.Directed => $"{kind} = 0",
                    GraphKind.Undirected => $"{kind} = 1",
                    GraphKind.Mixed => $"{kind} IN (0, 1)",
                    _ => throw Unsupported("The adjacency structural kind is unknown."),
                });
        }

        if (role is GraphAdjacencyTableRole.SimpleArc or GraphAdjacencyTableRole.MultiArc)
        {
            var self = Same(sql, Endpoint(adjacency, entity, "From", "F"), Endpoint(adjacency, entity, "To", "T"));
            Add(
                checks,
                entity,
                "Orientation",
                $"""
                {Named(sql, entity, "Orientation")} = 0
                OR ({Named(sql, entity, "Kind")} = 1
                AND {Named(sql, entity, "Orientation")} = 1
                AND NOT ({self}))
                """);

            if (!adjacency.Definition.AllowSelfEdges)
            {
                Add(checks, entity, "NoSelf", $"NOT ({self})");
            }

            if (adjacency.Originals.Count == 0)
            {
                Add(checks, entity, "NoOriginalSource", "0 = 1");
            }
        }
    }

    /// <summary>Adds the mutually exclusive original-source witness alternatives.</summary>
    private static void AddOriginalChecks(
        GraphBoundAdjacency adjacency,
        IRelationalTypeMappingSource mappings,
        Func<RelationalTypeMapping, object?, string> literalOf,
        ISqlGenerationHelper sql,
        List<GraphAdjacencyCheckRequirement> checks,
        IConventionEntityType entity
    )
    {
        var originals = adjacency
            .Originals
            .Where(original => original.Witness.Count > 0
                && original.Witness[0].DeclaringType == entity)
            .ToArray();

        if (originals.Length > 0)
        {
            var choices = originals.Select(original =>
            {
                List<string> clauses = [];

                if (entity.FindProperty("Source") is not null)
                {
                    clauses.Add(
                        $"{Named(sql, entity, "Source")} = {original.Slot.ToString(CultureInfo.InvariantCulture)}");
                }

                clauses.AddRange(original.Selected.Select(property => $"{Column(sql, property)} IS NOT NULL"));

                clauses.AddRange(
                    originals
                        .Where(other => other != original)
                        .SelectMany(other => other.Selected)
                        .Select(property => $"{Column(sql, property)} IS NULL"));

                clauses.AddRange(original.Equalities.Select(pair => Equal(sql, pair)));
                clauses.AddRange(LiteralClauses(mappings, literalOf, sql, entity, "S", original.Sources[0].GraphKey));
                clauses.AddRange(
                    LiteralClauses(
                        mappings,
                        literalOf,
                        sql,
                        entity,
                        "L",
                        adjacency.Definition.IsMultigraph
                            ? original.Sources[0].Key
                            : null));

                return $"({string.Join(" AND ", clauses.DefaultIfEmpty("1 = 1"))})";
            });

            Add(checks, entity, "OriginalWitness", string.Join(" OR ", choices));
        }
    }

    /// <summary>Adds complete endpoint witnesses and their canonical literal obligations.</summary>
    private static void AddEndpointChecks(
        GraphBoundAdjacency adjacency,
        IRelationalTypeMappingSource mappings,
        Func<RelationalTypeMapping, object?, string> literalOf,
        ISqlGenerationHelper sql,
        List<GraphAdjacencyCheckRequirement> checks,
        IConventionEntityType entity
    )
    {
        foreach (var side in new[]
            {
                GraphAdjacencyEndpointSide.From, GraphAdjacencyEndpointSide.To, GraphAdjacencyEndpointSide.Node,
            })
        {
            var endpoints = adjacency
                .Endpoints
                .SelectMany(endpoint => endpoint
                    .Uses
                    .Where(use => use.Side == side && use.EntityType == entity)
                    .Select(use => (Endpoint: endpoint, Use: use)))
                .ToArray();

            if (endpoints.Length == 0)
            {
                continue;
            }

            var choices = new List<string>(endpoints.Length);

            foreach (var selected in endpoints)
            {
                var clauses = selected
                    .Use
                    .Selected
                    .Select(property => $"{Column(sql, property)} IS NOT NULL")
                    .ToList();

                clauses.AddRange(
                    endpoints
                        .Where(other => other.Endpoint != selected.Endpoint)
                        .SelectMany(other => other.Use.Selected)
                        .Select(property => $"{Column(sql, property)} IS NULL"));

                clauses.AddRange(selected.Use.Equalities.Select(pair => Equal(sql, pair)));
                clauses.AddRange(
                    LiteralClauses(mappings, literalOf, sql, entity, "S", selected.Endpoint.Source.GraphKey));

                foreach (var coordinate in selected.Endpoint.Source.Key!.Components.Where(component =>
                    component.Literal is not null))
                {
                    var component = coordinate.Index;
                    var literal = coordinate.Literal!;
                    var prefix = side switch
                    {
                        GraphAdjacencyEndpointSide.From => "F",
                        GraphAdjacencyEndpointSide.To => "T",
                        _ => "N",
                    };

                    var property = entity.FindProperty(prefix + component.ToString(CultureInfo.InvariantCulture))
                        ?? throw Unsupported("A selected endpoint kind has no native equality column.");

                    var mapping = mappings.FindMapping((IProperty)property)
                        ?? throw Unsupported("A selected endpoint kind has no native literal mapping.");

                    GraphModelValidator.ValidateSelectedMapping(property, mapping);
                    clauses.Add($"{Column(sql, property)} = {literalOf(mapping, literal.Value)}");
                }

                choices.Add($"({string.Join(" AND ", clauses.DefaultIfEmpty("1 = 1"))})");
            }

            Add(checks, entity, side + "Witness", string.Join(" OR ", choices));
        }
    }
}
