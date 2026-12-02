namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Renders the shared adjacency invariants using native identifiers and scalar mappings.</summary>
internal static partial class GraphRelationalAdjacencyChecks
{
    internal static IReadOnlyList<GraphAdjacencyCheckRequirement> Checks(
        GraphBoundAdjacency adjacency,
        IRelationalTypeMappingSource mappings,
        ISqlGenerationHelper sql,
        Func<RelationalTypeMapping, object?, string> literal
    )
    {
        List<GraphAdjacencyCheckRequirement> checks = [];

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
            AddOriginalChecks(adjacency, mappings, literal, sql, checks, entity);
            AddEndpointChecks(adjacency, mappings, literal, sql, checks, entity);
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

    private static IEnumerable<string> LiteralClauses(
        IRelationalTypeMappingSource mappings,
        Func<RelationalTypeMapping, object?, string> literalOf,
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

            yield return $"{Column(sql, property)} = {literalOf(mapping, literal.Value)}";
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
