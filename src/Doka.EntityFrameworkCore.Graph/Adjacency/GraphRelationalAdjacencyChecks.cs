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

            if (adjacency.Scope.Count == 0)
            {
                Add(entity, "ScopeSlot", Named(entity, "ScopeSlot") + " = 1");
            }

            if (role is GraphAdjacencyTableRole.Scope)
            {
                Add(entity, "NextGeneration", Named(entity, "NextGeneration") + " > 0");
                Add(
                    entity,
                    "ActiveTuple",
                    Optional(
                        entity,
                        ["ActiveGeneration", "ActiveShape", "ActiveProof"],
                        Named(entity, "ActiveGeneration") + " > 0 AND " + Named(entity, "ActiveProof") + " = 1"));

                Add(
                    entity,
                    "TargetTuple",
                    Optional(
                        entity,
                        ["TargetGeneration", "TargetShape"],
                        Named(entity, "TargetGeneration") + " > 0"));

                Add(
                    entity,
                    "DistinctTarget",
                    Named(entity, "ActiveGeneration")
                    + " IS NULL OR "
                    + Named(entity, "TargetGeneration")
                    + " IS NULL OR "
                    + Named(entity, "ActiveGeneration")
                    + " <> "
                    + Named(entity, "TargetGeneration"));

                if (adjacency.Declaration.OnlineRebuild)
                {
                    var phase = Named(entity, "OnlinePhase");
                    var current = Named(entity, "OnlineGeneration");
                    var previous = Named(entity, "OnlinePreviousGeneration");
                    var active = Named(entity, "ActiveGeneration");
                    var target = Named(entity, "TargetGeneration");
                    Add(
                        entity,
                        "OnlineTuple",
                        Optional(
                            entity,
                            [
                                "OnlineToken", "OnlineGeneration", "OnlinePreviousGeneration", "OnlinePhase",
                                "OnlineRevision",
                            ],
                            Named(entity, "OnlineRevision")
                            + " > 0 AND "
                            + current
                            + " > 0 AND "
                            + previous
                            + " > 0 AND "
                            + current
                            + " <> "
                            + previous
                            + " AND "
                            + active
                            + " IS NOT NULL AND (("
                            + phase
                            + " IN (1, 2) AND "
                            + active
                            + " = "
                            + previous
                            + " AND "
                            + target
                            + " IS NOT NULL AND "
                            + target
                            + " = "
                            + current
                            + ") OR ("
                            + phase
                            + " IN (3, 4, 6) AND "
                            + active
                            + " = "
                            + current
                            + " AND "
                            + target
                            + " IS NULL) OR ("
                            + phase
                            + " = 5 AND "
                            + active
                            + " = "
                            + previous
                            + " AND "
                            + target
                            + " IS NULL))"));
                }

                continue;
            }

            Add(entity, "Generation", Named(entity, "Generation") + " > 0");

            // WHY: Generated identifiers are checked by their allocator and every consuming reference;
            // this common predicate set must also work on engines forbidding identity-column CHECKs.
            if (entity.FindProperty("FromNode") is not null
                || entity.FindProperty("ToNode") is not null)
            {
                Add(
                    entity,
                    "NodeReference",
                    Named(entity, "FromNode")
                    + " > 0 AND "
                    + Named(entity, "ToNode")
                    + " > 0");
            }

            if (role is not GraphAdjacencyTableRole.CompactOriginal
                && entity.FindProperty("Original") is not null)
            {
                Add(entity, "OriginalReference", Named(entity, "Original") + " > 0");
            }

            if (role is GraphAdjacencyTableRole.Generation)
            {
                Add(entity, "ShapeFormat", Named(entity, "ShapeFormat") + " > 0");
                Add(entity, "CoverageProof", Named(entity, "CoverageValidated") + " IN (0, 1)");

                continue;
            }

            if (entity.FindProperty("Kind") is not null)
            {
                var kind = Named(entity, "Kind");
                Add(
                    entity,
                    "Kind",
                    adjacency.Definition.Kind switch
                    {
                        GraphKind.Directed => kind + " = 0",
                        GraphKind.Undirected => kind + " = 1",
                        GraphKind.Mixed => kind + " IN (0, 1)",
                        _ => throw Unsupported("The adjacency structural kind is unknown."),
                    });
            }

            if (role is GraphAdjacencyTableRole.SimpleArc or GraphAdjacencyTableRole.MultiArc)
            {
                var self = Same(Endpoint(entity, "From", "F"), Endpoint(entity, "To", "T"));
                Add(
                    entity,
                    "Orientation",
                    Named(entity, "Orientation")
                    + " = 0 OR ("
                    + Named(entity, "Kind")
                    + " = 1 AND "
                    + Named(entity, "Orientation")
                    + " = 1 AND NOT ("
                    + self
                    + "))");

                if (!adjacency.Definition.AllowSelfEdges)
                {
                    Add(entity, "NoSelf", "NOT (" + self + ")");
                }

                if (adjacency.Originals.Count == 0)
                {
                    Add(entity, "NoOriginalSource", "0 = 1");
                }
            }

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
                            Named(entity, "Source")
                            + " = "
                            + original.Slot.ToString(CultureInfo.InvariantCulture));
                    }

                    clauses.AddRange(original.Selected.Select(property => Column(property) + " IS NOT NULL"));
                    clauses.AddRange(
                        originals
                            .Where(other => other != original)
                            .SelectMany(other => other.Selected)
                            .Select(property => Column(property) + " IS NULL"));

                    clauses.AddRange(original.Equalities.Select(Equal));
                    clauses.AddRange(LiteralClauses(entity, "S", original.Sources[0].GraphKey));
                    clauses.AddRange(
                        LiteralClauses(
                            entity,
                            "L",
                            adjacency.Definition.IsMultigraph
                                ? original.Sources[0].Key
                                : null));

                    return "(" + string.Join(" AND ", clauses.DefaultIfEmpty("1 = 1")) + ")";
                });

                Add(entity, "OriginalWitness", string.Join(" OR ", choices));
            }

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
                        .Select(property => Column(property) + " IS NOT NULL")
                        .ToList();

                    clauses.AddRange(
                        endpoints
                            .Where(other => other.Endpoint != selected.Endpoint)
                            .SelectMany(other => other.Use.Selected)
                            .Select(property => Column(property) + " IS NULL"));

                    clauses.AddRange(selected.Use.Equalities.Select(Equal));
                    clauses.AddRange(LiteralClauses(entity, "S", selected.Endpoint.Source.GraphKey));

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
                        clauses.Add(Column(property) + " = " + mapping.GenerateSqlLiteral(literal.Value));
                    }

                    choices.Add("(" + string.Join(" AND ", clauses.DefaultIfEmpty("1 = 1")) + ")");
                }

                Add(entity, side + "Witness", string.Join(" OR ", choices));
            }
        }

        return checks.AsReadOnly();

        IEnumerable<string> LiteralClauses(
            IConventionEntityType entity,
            string prefix,
            GraphBoundKey? key
        )
        {
            foreach (var component in key?.Components ?? [])
            {
                if (component.Literal is not { } literal)
                {
                    continue;
                }

                var property = entity.FindProperty(prefix + component.Index.ToString(CultureInfo.InvariantCulture))
                    ?? throw Unsupported("A canonical literal lost its actual destination coordinate.");

                var mapping = mappings.FindMapping((IProperty)property)
                    ?? throw Unsupported("A canonical literal destination has no qualified native mapping.");

                GraphModelValidator.ValidateSelectedMapping(property, mapping);

                yield return Column(property) + " = " + mapping.GenerateSqlLiteral(literal.Value);
            }
        }

        string Column(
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

        string Named(
            IConventionEntityType entity,
            string name
        ) => Column(
            entity.FindProperty(name)
            ?? throw Unsupported("An adjacency invariant is missing its native field."));

        string Equal(
            GraphAdjacencyColumnEquality pair
        ) => Column(pair.Left) + " = " + Column(pair.Right);

        string Same(
            IReadOnlyList<IConventionProperty> first,
            IReadOnlyList<IConventionProperty> second
        )
        {
            if (first.Count == 0
                || first.Count != second.Count)
            {
                throw Unsupported("A self comparison requires both complete native endpoint tuples.");
            }

            return string.Join(
                " AND ",
                first.Select((property, index) =>
                    Column(property) + " = " + Column(second[index])));
        }

        IReadOnlyList<IConventionProperty> Endpoint(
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

        string Optional(
            IConventionEntityType entity,
            IReadOnlyList<string> names,
            string condition
        ) => "("
            + string.Join(" AND ", names.Select(name => Named(entity, name) + " IS NULL"))
            + ") OR ("
            + string.Join(" AND ", names.Select(name => Named(entity, name) + " IS NOT NULL"))
            + " AND "
            + condition
            + ")";

        void Add(
            IConventionEntityType entity,
            string purpose,
            string predicate
        ) => checks.Add(
            new GraphAdjacencyCheckRequirement(
                entity,
                Array.AsReadOnly(
                    entity
                        .GetProperties()
                        .ToArray()),
                purpose,
                "(" + predicate + ")"));
    }

    private static GraphMappingException Unsupported(
        string message
    ) => new(GraphMappingFailureReason.NativeFacetUnsupported, message);
}
