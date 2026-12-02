namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphAdjacencyStore
{
    /// <summary>Checks native orientation completeness and reciprocity without live node population reads.</summary>
    private static async ValueTask<GraphAdjacencyContributionEvidence> ReadOrientationEvidenceAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> identity,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        EdgeKind kind,
        GraphArcSet arcs,
        CancellationToken cancellationToken
    )
    {
        List<MySqlGraphParameter> parameters = [];
        var sql = OrientationEvidenceSql(
            protection,
            table,
            identity,
            source,
            root,
            row,
            parameters);

        RelationalDataReader? reader = null;
        Exception? failure = null;
        var reserved = false;
        var evidence = new GraphAdjacencyContributionEvidence(true, 0, 0);

        try
        {
            protection.Validate();
            protection.Frame.Execution.Retain(1);
            reserved = true;
            reader = await MySqlGraphCommand
                .ReadAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            while (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                protection.Frame.Execution.AcquireTransition();
                var orientation = reader.DbDataReader.GetByte(0);
                var storedKind = reader.DbDataReader.GetByte(1);
                var isSelf = reader.DbDataReader.GetBoolean(2);
                var reciprocal = reader.DbDataReader.GetBoolean(3);
                var matchesOriginal = reader.DbDataReader.GetBoolean(4);

                evidence = GraphAdjacencyMaintenance.ObserveNativeOrientation(
                    evidence,
                    orientation,
                    storedKind,
                    kind,
                    arcs.Count,
                    matchesOriginal,
                    isSelf,
                    reciprocal);
            }

            _ = GraphAdjacencyMaintenance.RequireContribution(evidence, arcs.Count);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        if (reserved)
        {
            failure = MySqlGraphMutationCleanup.Release(
                protection.Frame.Boundary,
                protection.Frame.Execution,
                1,
                failure);
        }

        GraphReadCleanup.Throw(failure);
        protection.Validate();

        return evidence;
    }

    /// <summary>Renders the orientation, self, mirror and original-match evidence of one stored arc.</summary>
    private static string OrientationEvidenceSql(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> identity,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        List<MySqlGraphParameter> parameters
    )
    {
        var adjacency = protection.Descriptor.Adjacency!;
        var from = EndpointColumns(adjacency, table, GraphAdjacencyEndpointSide.From, "FromNode");
        var to = EndpointColumns(adjacency, table, GraphAdjacencyEndpointSide.To, "ToNode");
        var current = table.Match(identity, parameters, "arc");
        List<string> mirror = [table.Match(identity, parameters, "mirror")];
        var self = new string[from.Length];

        for (var index = 0; index < from.Length; index++)
        {
            self[index] = $$"""({{table.Column(from[index], "arc")}} <=> {{table.Column(to[index], "arc")}})""";
            mirror.Add($$"""{{table.Column(from[index], "arc")}} <=> {{table.Column(to[index], "mirror")}}""");
            mirror.Add($$"""{{table.Column(to[index], "arc")}} <=> {{table.Column(from[index], "mirror")}}""");
        }

        mirror.Add(
            $$"""
            {{
                table.Column(table.Property("Kind"), "arc")
            }} = {{
                table.Column(table.Property("Kind"), "mirror")
            }}
            """);

        mirror.Add(
            $$"""
            {{
                table.Column(table.Property("Orientation"), "mirror")
            }} = 1 - {{
                table.Column(table.Property("Orientation"), "arc")
            }}
            """);

        var stored = protection.BindStoredOriginalSql(source, root, row, parameters);
        var expected = $$"""
            CASE WHEN {{
                table.Column(table.Property("Orientation"), "arc")
            }} = 0 THEN ({{
                MatchesEndpoint(protection, adjacency, table, stored, GraphAdjacencyEndpointSide.From, stored.From)
            }} AND {{
                MatchesEndpoint(protection, adjacency, table, stored, GraphAdjacencyEndpointSide.To, stored.To)
            }}) ELSE ({{
                MatchesEndpoint(protection, adjacency, table, stored, GraphAdjacencyEndpointSide.From, stored.To)
            }} AND {{
                MatchesEndpoint(protection, adjacency, table, stored, GraphAdjacencyEndpointSide.To, stored.From)
            }}) END
            """;

        return $$"""
            SELECT {{
                table.Column(table.Property("Orientation"), "arc")
            }}, {{
                table.Column(table.Property("Kind"), "arc")
            }}, ({{string.Join(" AND ", self)}}), EXISTS (SELECT 1 FROM {{table.Address}} AS
             `mirror` WHERE {{string.Join(" AND ", mirror)}}), ({{expected}}) FROM {{table.Address}} AS `arc`
             CROSS JOIN {{string.Join(" CROSS JOIN ", stored.Tables)}} WHERE {{current}} AND
             {{string.Join(" AND ", stored.Predicates)}} ORDER BY {{
                 table.Column(table.Property("Orientation"), "arc")
             }} LIMIT 3 LOCK IN SHARE MODE
            """;
    }

    private static IProperty[] EndpointColumns(
        GraphAdjacencyDescriptor adjacency,
        MySqlGraphMutationTable table,
        GraphAdjacencyEndpointSide side,
        string compactName
    )
    {
        if (Has(adjacency, GraphAdjacencyTableRole.CompactNode))
        {
            return [table.Property(compactName)];
        }

        // WHY: Select the first witness of this side in declaration order, as First would.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < adjacency.Endpoints.Count; index++)
        {
            if (adjacency.Endpoints[index].Side == side)
            {
                return adjacency
                    .Endpoints[index]
                    .CanonicalEqualityTuple
                    .Select(property => property.Metadata)
                    .ToArray();
            }
        }

        throw new InvalidOperationException("Sequence contains no matching element");
    }

    /// <summary>Shares exact native endpoint correspondence between removal and maintenance inspection.</summary>
    private static string MatchesEndpoint(
        MySqlGraphWriteProtection protection,
        GraphAdjacencyDescriptor adjacency,
        MySqlGraphMutationTable table,
        MySqlGraphWriteProtection.StoredOriginalSql stored,
        GraphAdjacencyEndpointSide side,
        IReadOnlyList<string> expectedParts
    )
    {
        if (Has(adjacency, GraphAdjacencyTableRole.CompactNode))
        {
            return MatchesCompactEndpoint(protection, adjacency, table, side, expectedParts);
        }

        List<string> alternatives = [];

        // WHY: The compiler can select narrow physical anchors or several literal families.
        // Join each complete actual FK witness and compare its canonical principal coordinates;
        // independent valid endpoint/original FKs do not prove that they represent the same edge.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var endpointIndex = 0; endpointIndex < adjacency.Endpoints.Count; endpointIndex++)
        {
            var endpoint = adjacency.Endpoints[endpointIndex];

            if (endpoint.Side == side)
            {
                alternatives.Add(MatchesWitnessEndpoint(protection, table, stored, endpoint, expectedParts));
            }
        }

        if (alternatives.Count == 0)
        {
            throw Invariant("A retained orientation lost its complete native endpoint decoder.");
        }

        return $$"""({{string.Join(" OR ", alternatives)}})""";
    }

    private static string MatchesCompactEndpoint(
        MySqlGraphWriteProtection protection,
        GraphAdjacencyDescriptor adjacency,
        MySqlGraphMutationTable table,
        GraphAdjacencyEndpointSide side,
        IReadOnlyList<string> expectedParts
    )
    {
        var map = protection.Table(GraphAdjacencyTableRole.CompactNode);
        List<string> predicates = [];

        // WHY: MatchesEndpoint appends protection.ScopeValues(map) .Keys entries directly in their existing
        // traversal order.
        // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
        foreach (var property in protection.ScopeValues(map)
            .Keys)
        {
            predicates.Add(
                $$"""
                {{map.Column(property, "endpoint")}} = {{
                    table.Column(table.Property(property.Name), "arc")
                }}
                """);
        }

        predicates.Add(
            $$"""
            {{
                map.Column(map.Property("Generation"), "endpoint")
            }} = {{
                table.Column(table.Property("Generation"), "arc")
            }}
            """);

        predicates.Add(
            $$"""
            {{
                map.Column(map.Property("Node"), "endpoint")
            }} = {{
                table.Column(
                    table.Property(
                        side is GraphAdjacencyEndpointSide.From
                            ? "FromNode"
                            : "ToNode"),
                    "arc")
            }}
            """);

        var canonical = adjacency.Endpoints.First(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.Node)
            .CanonicalEqualityTuple;

        // WHY: MatchesEndpoint appends canonical entries directly in their existing traversal order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < canonical.Count; index++)
        {
            predicates.Add(
                $$"""
                {{
                    map.Column(canonical[index].Metadata, "endpoint")
                }} <=> {{expectedParts[index]}}
                """);
        }

        return $$"""
            EXISTS (SELECT 1 FROM {{map.Address}} AS `endpoint` WHERE {{string.Join(" AND ", predicates)}}
             LOCK IN SHARE MODE)
            """;
    }

    private static string MatchesWitnessEndpoint(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        MySqlGraphWriteProtection.StoredOriginalSql stored,
        GraphAdjacencyEndpointWitnessDescriptor endpoint,
        IReadOnlyList<string> expectedParts
    )
    {
        var metadata = protection.Frame.Lease.Context.Model.FindEntityType(endpoint.PrincipalEntityName)
            ?? throw Invariant("A retained endpoint lost its actual physical principal metadata.");

        var principal = new MySqlGraphMutationTable(
            metadata,
            protection.Frame.Lease.Context.GetService<ISqlGenerationHelper>());

        var predicates = new List<string>(endpoint.PrincipalTuple.Count + expectedParts.Count);

        // WHY: MatchesEndpoint appends endpoint.PrincipalTuple entries directly in their existing traversal
        // order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < endpoint.PrincipalTuple.Count; index++)
        {
            predicates.Add(
                $$"""
                {{
                    principal.Column(endpoint.PrincipalTuple[index].Metadata, "endpoint")
                }} = {{
                    table.Column(endpoint.WitnessTuple[index].Metadata, "arc")
                }}
                """);
        }

        var canonical = stored.PrincipalParts(endpoint.CanonicalKey, principal, "endpoint");

        // WHY: MatchesEndpoint appends canonical entries directly in their existing traversal order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < canonical.Count; index++)
        {
            predicates.Add($$"""{{canonical[index]}} <=> {{expectedParts[index]}}""");
        }

        return $$"""
            EXISTS (SELECT 1 FROM {{principal.Address}} AS `endpoint` WHERE
             {{string.Join(" AND ", predicates)}} LOCK IN SHARE MODE)
            """;
    }

    private static async ValueTask<bool> ExistsAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        Dictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        Exception? failure = null;
        var exists = false;
        var reserved = false;

        try
        {
            protection.Validate();
            var parameters = new List<MySqlGraphParameter>(values.Count);
            var predicate = table.Match(values, parameters);
            protection.Frame.Execution.Retain(1);
            reserved = true;
            reader = await MySqlGraphCommand
                .ReadAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    $$"""SELECT 1 FROM {{table.Address}} WHERE {{predicate}} LIMIT 1 LOCK IN SHARE MODE""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            exists = await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            if (exists)
            {
                protection.Frame.Execution.AcquireTransition();
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        if (reserved)
        {
            failure = MySqlGraphMutationCleanup.Release(
                protection.Frame.Boundary,
                protection.Frame.Execution,
                1,
                failure);
        }

        GraphReadCleanup.Throw(failure);
        protection.Validate();

        return exists;
    }
}
