namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Renders the shared adjacency invariants using native identifiers and scalar mappings.</summary>
internal static class GraphRelationalAdjacencyChecks
{
    internal static IReadOnlyList<GraphAdjacencyCheckRequirement> Checks(
        GraphBoundAdjacency adjacency,
        IRelationalTypeMappingSource mappings,
        ISqlGenerationHelper sql
    )
    {
        var checks = new List<GraphAdjacencyCheckRequirement>();

        foreach (var pair in adjacency.Tables)
        {
            var role = pair.Key;
            var entity = pair.Value;
            AddScopeChecks(adjacency, sql, checks, entity, role);

            if (role is GraphAdjacencyTableRole.Scope)
            {
                continue;
            }

            AddGenerationChecks(sql, checks, entity, role);

            if (role is GraphAdjacencyTableRole.Generation)
            {
                continue;
            }

            AddArcChecks(adjacency, sql, checks, entity, role);
            AddOriginalChecks(adjacency, mappings, sql, checks, entity);
            AddEndpointChecks(adjacency, mappings, sql, checks, entity);
        }

        return checks.AsReadOnly();
    }

    /// <summary>Adds scope publication and optional online-marker tuple invariants.</summary>
    private static void AddScopeChecks(
        GraphBoundAdjacency adjacency,
        ISqlGenerationHelper sql,
        List<GraphAdjacencyCheckRequirement> checks,
        IConventionEntityType entity,
        GraphAdjacencyTableRole role
    )
    {
        if (adjacency.Scope.Count == 0)
        {
            Add(checks, entity, "ScopeSlot", $"{Named(sql, entity, "ScopeSlot")} = 1");
        }

        if (role is GraphAdjacencyTableRole.Scope)
        {
            Add(checks, entity, "NextGeneration", $"{Named(sql, entity, "NextGeneration")} > 0");
            Add(
                checks,
                entity,
                "ActiveTuple",
                Optional(
                    sql,
                    entity,
                    ["ActiveGeneration", "ActiveShape", "ActiveProof"],
                    $"""
                    {Named(sql, entity, "ActiveGeneration")} > 0
                    AND {Named(sql, entity, "ActiveProof")} = 1
                    """));

            Add(
                checks,
                entity,
                "TargetTuple",
                Optional(
                    sql,
                    entity,
                    ["TargetGeneration", "TargetShape"],
                    $"{Named(sql, entity, "TargetGeneration")} > 0"));

            Add(
                checks,
                entity,
                "DistinctTarget",
                $"""
                {Named(sql, entity, "ActiveGeneration")} IS NULL
                OR {Named(sql, entity, "TargetGeneration")} IS NULL
                OR {Named(sql, entity, "ActiveGeneration")} <> {Named(sql, entity, "TargetGeneration")}
                """);

            if (adjacency.Declaration.OnlineRebuild)
            {
                var phase = Named(sql, entity, "OnlinePhase");
                var current = Named(sql, entity, "OnlineGeneration");
                var previous = Named(sql, entity, "OnlinePreviousGeneration");
                var active = Named(sql, entity, "ActiveGeneration");
                var target = Named(sql, entity, "TargetGeneration");
                Add(
                    checks,
                    entity,
                    "OnlineTuple",
                    Optional(
                        sql,
                        entity,
                        [
                            "OnlineToken", "OnlineGeneration", "OnlinePreviousGeneration", "OnlinePhase",
                            "OnlineRevision",
                        ],
                        $"""
                        {Named(sql, entity, "OnlineRevision")} > 0
                        AND {current} > 0
                        AND {previous} > 0
                        AND {current} <> {previous}
                        AND {active} IS NOT NULL
                        AND (({phase} IN (1, 2)
                        AND {active} = {previous}
                        AND {target} IS NOT NULL
                        AND {target} = {current})
                        OR ({phase} IN (3, 4, 6)
                        AND {active} = {current}
                        AND {target} IS NULL)
                        OR ({phase} = 5
                        AND {active} = {previous}
                        AND {target} IS NULL))
                        """));
            }
        }
    }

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
                var clauses = new List<string>();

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
                clauses.AddRange(LiteralClauses(mappings, sql, entity, "S", original.Sources[0].GraphKey));
                clauses.AddRange(
                    LiteralClauses(
                        mappings,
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
                clauses.AddRange(LiteralClauses(mappings, sql, entity, "S", selected.Endpoint.Source.GraphKey));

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
                    clauses.Add($"{Column(sql, property)} = {mapping.GenerateSqlLiteral(literal.Value)}");
                }

                choices.Add($"({string.Join(" AND ", clauses.DefaultIfEmpty("1 = 1"))})");
            }

            Add(checks, entity, side + "Witness", string.Join(" OR ", choices));
        }
    }

    private static IEnumerable<string> LiteralClauses(
        IRelationalTypeMappingSource mappings,
        ISqlGenerationHelper sql,
        IConventionEntityType entity,
        string prefix,
        GraphBoundKey? key
    )
    {
        var components = key?.Components ?? [];

        // WHY: Use indexed traversal of the component list to validate literal coordinates in their canonical
        // stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < components.Count; componentIndex++)
        {
            var component = components[componentIndex];

            if (component.Literal is not { } literal)
            {
                continue;
            }

            var property = entity.FindProperty(prefix + component.Index.ToString(CultureInfo.InvariantCulture))
                ?? throw Unsupported("A canonical literal lost its actual destination coordinate.");

            var mapping = mappings.FindMapping((IProperty)property)
                ?? throw Unsupported("A canonical literal destination has no qualified native mapping.");

            GraphModelValidator.ValidateSelectedMapping(property, mapping);

            yield return $"{Column(sql, property)} = {mapping.GenerateSqlLiteral(literal.Value)}";
        }
    }

    private static string Column(
        ISqlGenerationHelper sql,
        IConventionProperty property
    )
    {
        var entity = (IConventionEntityType)property.DeclaringType;
        var table = StoreObjectIdentifier.Create(entity, StoreObjectType.Table)
            ?? throw Unsupported("An adjacency CHECK requires its actual physical table.");

        return sql.DelimitIdentifier(
            property.GetColumnName(table)
            ?? throw Unsupported("An adjacency CHECK component has no actual native column."));
    }

    private static string Named(
        ISqlGenerationHelper sql,
        IConventionEntityType entity,
        string name
    ) => Column(
        sql,
        entity.FindProperty(name)
        ?? throw Unsupported("An adjacency invariant is missing its native field."));

    private static string Equal(
        ISqlGenerationHelper sql,
        GraphAdjacencyColumnEquality pair
    ) => $"{Column(sql, pair.Left)} = {Column(sql, pair.Right)}";

    private static string Same(
        ISqlGenerationHelper sql,
        IReadOnlyList<IConventionProperty> first,
        IReadOnlyList<IConventionProperty> second
    ) => first.Count == 0
        || first.Count != second.Count
            ? throw Unsupported("A self comparison requires both complete native endpoint tuples.")
            : string.Join(
                " AND ",
                first.Select((property, index) => $"{Column(sql, property)} = {Column(sql, second[index])}"));

    private static IReadOnlyList<IConventionProperty> Endpoint(
        GraphBoundAdjacency adjacency,
        IConventionEntityType entity,
        string compact,
        string prefix
    ) => adjacency.CompactNodes
        ? GraphBoundAdjacency.Properties(entity, [compact + "Node"])
        : GraphBoundAdjacency.Properties(
            entity,
            Enumerable
                .Range(0, adjacency.NodeReference.Count)
                .Select(index => prefix + index.ToString(CultureInfo.InvariantCulture)));

    private static string Optional(
        ISqlGenerationHelper sql,
        IConventionEntityType entity,
        IReadOnlyList<string> names,
        string condition
    ) => $"({string.Join(" AND ", names
        .Select(name => $"{Named(sql, entity, name)} IS NULL"))}) OR ({string.Join(" AND ", names
        .Select(name => $"{Named(sql, entity, name)} IS NOT NULL"))} AND {condition})";

    private static void Add(
        List<GraphAdjacencyCheckRequirement> checks,
        IConventionEntityType entity,
        string purpose,
        string predicate
    ) => checks.Add(
        new GraphAdjacencyCheckRequirement(
            entity,
            Array.AsReadOnly(
                entity
                    .GetProperties()

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()),
            purpose,
            $"({predicate})"));

    private static GraphMappingException Unsupported(
        string message
    ) => new(GraphMappingFailureReason.NativeFacetUnsupported, message);
}
