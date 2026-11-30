namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Maintains actual derived relationships inside an already protected original mutation.</summary>
/// <remarks>
/// Originals must already exist for insertion and must still exist for removal. This component neither
/// writes Host originals nor grants coverage, activates a generation or owns the Host transaction.
/// </remarks>
internal static partial class MySqlGraphAdjacencyStore
{
    /// <summary>Stores the actual current original in every retained compatible generation.</summary>
    internal static async ValueTask PutOriginalAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken,
        bool republish = false
    )
    {
        Validate(protection, source, root);

        if (protection.GenerationState.TargetGeneration is { } target
            && !protection.GenerationState.IsPartialOnlineGeneration(target))
        {
            throw Invalid("Local derived maintenance cannot consume a bootstrap target protection.");
        }

        await protection
            .RequireOriginalAddressAsync(source, root, row, cancellationToken)
            .ConfigureAwait(false);

        await StoreAsync(
                protection,
                source,
                root,
                row,
                null,
                cancellationToken,
                republish)
            .ConfigureAwait(false);
    }

    /// <summary>Populates only this protection's actual unvalidated target without granting coverage.</summary>
    internal static ValueTask PutTargetOriginalAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        Validate(protection, source, root);
        var target = protection.GenerationState.TargetGeneration
            ?? throw Invalid("Target insertion requires this frame's actual owned bootstrap target.");

        protection.GenerationState.RequireGeneration(target);

        return StoreAsync(protection, source, root, row, target, cancellationToken);
    }

    /// <summary>Releases temporary principal snapshots while retaining the first failure unchanged.</summary>
    private static async ValueTask StoreAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        ulong? target,
        CancellationToken cancellationToken,
        bool republish = false
    )
    {
        var endpoints = await protection
            .ReadOriginalEndpointsAsync(source, root, row, cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            await PutAsync(
                    protection,
                    source,
                    root,
                    row,
                    endpoints,
                    target,
                    republish,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = endpoints.Release(failure);
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Writes selected native layouts once for the owned target or for every retained generation.</summary>
    private static async ValueTask PutAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        MySqlGraphWriteProtection.OriginalEndpoints endpoints,
        ulong? target,
        bool republish,
        CancellationToken cancellationToken
    )
    {
        var generationCount = target is null
            ? protection.GenerationState.Generations.Count
            : 1;

        // WHY: Retained native identities are already captured by this protection; indexing
        // avoids copying them or constructing a new iterator for every original.
        for (var index = 0; index < generationCount; index++)
        {
            var generation = target ?? protection.GenerationState.Generations[index];
            protection.GenerationState.RequireGeneration(generation);
            var participation = GraphAdjacencyMaintenance.ClassifyGeneration(
                generation,
                protection.GenerationState.IsPartialOnlineGeneration(generation)
                    ? generation
                    : null,
                null);

            _ = await GraphAdjacencyMaintenance
                .PublishOriginalAsync<NativePublicationRows, int>(
                    new NativePublicationRows(
                        protection,
                        source,
                        root,
                        row,
                        endpoints,
                        generation,
                        target is null,
                        republish),
                    participation,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        protection.Validate();
    }

    /// <summary>Populates one protected current original in the exact rebuilding generation.</summary>
    internal static async ValueTask PutRebuildOriginalAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        page.RequireRow(scope, row);
        var protection = scope.Protection;
        Validate(protection, page.Source, page.Root);
        var endpoints = await protection
            .ReadOriginalEndpointsAsync(page, row, cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            _ = await GraphAdjacencyMaintenance
                .PublishOriginalAsync<NativePublicationRows, int>(
                    new NativePublicationRows(
                        protection,
                        page.Source,
                        page.Root,
                        row,
                        endpoints,
                        generation,
                        false,
                        false,
                        scope,
                        page),
                    GraphAdjacencyGenerationParticipation.Partial,
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = endpoints.Release(failure);
        GraphReadCleanup.Throw(failure);
        protection.Validate();
    }

    /// <summary>Shares the exact native orientation row construction with writes and validation.</summary>
    private static Dictionary<IProperty, object?> ArcValues(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable arc,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        MySqlGraphWriteProtection.OriginalEndpoints endpoints,
        ulong? original,
        ulong? from,
        ulong? to,
        int orientation,
        MySqlGraphWriteProtection.CurrentPage? page = null
    )
    {
        page?.RequireRow(page.Owner, row);
        var named = protection.Descriptor.IsMultigraph;
        var values = named switch
        {
            true => Scope(protection, arc, generation),
            _ when page is null => OriginalValues(
                protection,
                arc,
                generation,
                source,
                root,
                row,
                original),
            _ => OriginalHeaderValues(
                protection,
                arc,
                generation,
                source,
                root,
                row,
                original),
        };

        if (named)
        {
            Logical(values, arc, source, root, row);
        }

        GraphAdjacencyRowEncoding.AddArc(
            values,
            endpoints.Kind,
            endpoints.Arcs,
            orientation,
            Has(protection.Descriptor.Adjacency!, GraphAdjacencyTableRole.CompactNode),
            from,
            to,
            new NativeRowValues(protection, arc, endpoints.From.Source, endpoints.From.Root, endpoints.From.Values),
            new NativeRowValues(protection, arc, endpoints.To.Source, endpoints.To.Root, endpoints.To.Values));

        return values;
    }

    /// <summary>Binds one read-only original inspection row for a bounded native UNION batch.</summary>
    internal static string BindOriginalInspectionSql(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        MySqlGraphWriteProtection.CurrentPage page,
        object?[] row,
        int ordinal,
        List<MySqlGraphParameter> parameters,
        MySqlGraphMutationScope.NativeObservation observation
    )
    {
        page.RequireRow(scope, row);
        var protection = scope.Protection;
        protection.GenerationState.RequireGeneration(generation);
        Validate(protection, page.Source, page.Root);
        var adjacency = protection.Descriptor.Adjacency!;
        var named = protection.Descriptor.IsMultigraph;
        var arc = protection.Table(
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        var stored = protection.BindStoredOriginalSql(page, row, parameters, observation);
        var structure = protection.BindStoredStructure(page.Source, page.Root, row, stored, parameters);
        var expectedKind = $$"""
            (CASE WHEN {{structure.Directed}} THEN {{
                ((byte)EdgeKind.Directed).ToString(CultureInfo.InvariantCulture)
            }} ELSE {{
                ((byte)EdgeKind.Undirected).ToString(CultureInfo.InvariantCulture)
            }} END)
            """;

        var arcIdentity = Identity(arc, "arc");
        var matchingEndpoints = $$"""
            (CASE WHEN {{
                arc.Column(arc.Property("Orientation"), "arc")
            }} = 0 THEN ({{
                MatchesEndpoint(protection, adjacency, arc, stored, GraphAdjacencyEndpointSide.From, stored.From)
            }} AND {{
                MatchesEndpoint(protection, adjacency, arc, stored, GraphAdjacencyEndpointSide.To, stored.To)
            }}) ELSE ({{
                MatchesEndpoint(protection, adjacency, arc, stored, GraphAdjacencyEndpointSide.From, stored.To)
            }} AND {{
                MatchesEndpoint(protection, adjacency, arc, stored, GraphAdjacencyEndpointSide.To, stored.From)
            }}) END)
            """;

        var arcFrom = $$""" FROM {{arc.Address}} AS `arc` WHERE {{arcIdentity}}""";
        var arcCount = $$"""(SELECT COUNT(*){{arcFrom}} LOCK IN SHARE MODE)""";
        var zeroCount = $$"""
            (SELECT COUNT(*){{arcFrom}} AND {{
                arc.Column(arc.Property("Orientation"), "arc")
            }} = 0 LOCK IN SHARE MODE)
            """;

        var oneCount = $$"""
            (SELECT COUNT(*){{arcFrom}} AND {{
                arc.Column(arc.Property("Orientation"), "arc")
            }} = 1 LOCK IN SHARE MODE)
            """;

        var badArcs = $$"""
            (SELECT COUNT(*){{arcFrom}} AND (NOT {{matchingEndpoints}}
             OR {{arc.Column(arc.Property("Kind"), "arc")}} <> {{expectedKind}}) LOCK IN SHARE MODE)
            """;

        var ownerCount = "0";
        var badOwners = "0";

        if (named)
        {
            var owner = protection.Table(GraphAdjacencyTableRole.MultiOwner);
            var ownerFrom = $$""" FROM {{owner.Address}} AS `owner` WHERE {{Identity(owner, "owner")}}""";
            ownerCount = $$"""(SELECT COUNT(*){{ownerFrom}} LOCK IN SHARE MODE)""";
            badOwners = $$"""
                (SELECT COUNT(*){{ownerFrom}} AND (NOT ({{MatchesOriginal(owner, "owner")}}) OR {{
                    owner.Column(owner.Property("Kind"), "owner")
                }} <>
                 {{expectedKind}}) LOCK IN SHARE MODE)
                """;
        }

        var mapCount = "1";
        var positiveMapCount = "1";

        if (Has(adjacency, GraphAdjacencyTableRole.CompactOriginal))
        {
            var address = MySqlGraphCompactReferences.BindCurrentOriginalAddress(scope, generation, page, row);
            var mapFrom = $$"""
                 FROM {{address.Table.Address}} AS `originalMap` WHERE
                 {{address.Match(parameters, "originalMap")}}
                """;

            mapCount = $$"""(SELECT COUNT(*){{mapFrom}} LOCK IN SHARE MODE)""";
            positiveMapCount = $$"""
                (SELECT COUNT(*){{mapFrom}} AND {{
                    address.Table.Column(address.Table.Property("Original"), "originalMap")
                }} > 0 LOCK IN SHARE MODE)
                """;
        }

        return $$"""
            SELECT {{
                ordinal.ToString(CultureInfo.InvariantCulture)
            }}, {{structure.Self}}, {{structure.Directed}}, {{structure.Undirected}}, {{arcCount}},
             {{zeroCount}}, {{oneCount}}, {{badArcs}}, {{ownerCount}}, {{badOwners}}, {{mapCount}},
             {{positiveMapCount}} FROM {{string.Join(" CROSS JOIN ", stored.Tables)}} WHERE
             {{string.Join(" AND ", stored.Predicates)}} LOCK IN SHARE MODE
            """;

        string Identity(
            MySqlGraphMutationTable table,
            string alias
        )
        {
            var identity = Scope(protection, table, generation);

            if (named)
            {
                Logical(identity, table, page.Source, page.Root, row);
            }

            var result = table.Match(identity, parameters, alias);

            return named
                ? result
                : $$"""{{result}} AND {{MatchesOriginal(table, alias)}}""";
        }

        string MatchesOriginal(
            MySqlGraphMutationTable table,
            string alias
        )
        {
            if (Has(adjacency, GraphAdjacencyTableRole.CompactOriginal))
            {
                var address = MySqlGraphCompactReferences.BindCurrentOriginalAddress(scope, generation, page, row);

                return $$"""
                    EXISTS (SELECT 1 FROM {{address.Table.Address}} AS `originalMap` WHERE
                     {{address.Match(parameters, "originalMap")}} AND {{
                         address.Table.Column(address.Table.Property("Original"), "originalMap")
                     }} = {{
                         table.Column(table.Property("Original"), alias)
                     }} LOCK IN SHARE MODE)
                    """;
            }

            var decoder = table.RequireOriginalWitness(page, row);
            var equality = new string[decoder.WitnessTuple.Count];

            for (var index = 0; index < equality.Length; index++)
            {
                equality[index] = $$"""
                    ({{
                        table.Column(decoder.WitnessTuple[index].Metadata, alias)
                    }} <=> {{
                        stored.OriginalTable.Column(decoder.ScopedPrincipalTuple[index].Metadata, "original")
                    }})
                    """;
            }

            return string.Join(" AND ", equality);
        }
    }

    /// <summary>Removes derived rows before their exact protected original, preserving isolated node maps.</summary>
    internal static async ValueTask RemoveOriginalAsync(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        Validate(protection, source, root);

        var captured = protection.Originals.FirstOrDefault(original => ReferenceEquals(original.Source, source)
            && ReferenceEquals(original.Root, root)
            && ReferenceEquals(original.Values, row));

        if (captured is null)
        {
            throw Invalid("Derived removal requires this operation's actual protected-before original.");
        }

        var shape = await protection
            .ReadStoredOriginalArcsAsync(source, root, row, cancellationToken)
            .ConfigureAwait(false);

        // WHY: RemoveOriginalAsync walks protection.GenerationState.Generations in stored order, completing each
        // native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < protection.GenerationState.Generations.Count; index++)
        {
            var generation = protection.GenerationState.Generations[index];
            protection.GenerationState.RequireGeneration(generation);
            var participation = GraphAdjacencyMaintenance.ClassifyGeneration(
                generation,
                protection.GenerationState.IsPartialOnlineGeneration(generation)
                    ? generation
                    : null,
                null);

            await GraphAdjacencyMaintenance
                .WithdrawOriginalAsync<NativeWithdrawalRows,
                    NativeOriginalAddress>(
                    new NativeWithdrawalRows(protection, generation, captured, shape),
                    participation,
                    GraphAdjacencyWithdrawalIntent.ProtectedBeforeHost,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await WithdrawRetiringOriginalAsync(protection, captured, cancellationToken)
            .ConfigureAwait(false);

        protection.Validate();
    }

    private static void Validate(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root
    )
    {
        protection.Validate();

        if (protection.Descriptor.Adjacency is null
            || source.Kind is not GraphSourceKind.Edge
            || protection.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw Invalid("Derived maintenance requires an actual configured original source from this graph.");
        }

        root.ValidateOwner(protection.Frame, source, protection.GraphKey, protection);
    }

    private static bool Has(
        GraphAdjacencyDescriptor adjacency,
        GraphAdjacencyTableRole role
    ) => adjacency.Tables.Any(table => table.Role == role);

    private static Dictionary<IProperty, object?> Scope(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        ulong generation
    )
    {
        var values = protection.ScopeValues(table);
        values.Add(table.Property("Generation"), generation);

        return values;
    }

    private static void Logical(
        Dictionary<IProperty, object?> values,
        MySqlGraphMutationTable table,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        var key = source.Key ?? throw Invariant("A named original lost its complete canonical identity.");
        var reader = new NativeRowValues(null, table, source, root, row);
        GraphAdjacencyRowEncoding.AddCanonicalExact(
            values,
            "L",
            key.Components.Count,
            reader.CanonicalValues(),
            reader);
    }

    /// <summary>Binds one exact original witness or scoped compact reference using the selected model role.</summary>
    private static Dictionary<IProperty, object?> OriginalValues(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        ulong? reference
    )
    {
        var values = OriginalHeaderValues(
            protection,
            table,
            generation,
            source,
            root,
            row,
            reference);

        if (reference is not null)
        {
            return values;
        }

        var decoder = protection.Descriptor.Adjacency!.Originals.Single(original =>
            original.SourcePaths.Contains(source.Path));

        GraphAdjacencyRowEncoding.AddOriginalWitness(
            values,
            decoder,
            new NativeRowValues(protection, table, source, root, row));

        return values;
    }

    private static Dictionary<IProperty, object?> OriginalHeaderValues(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        ulong? reference
    )
    {
        var values = Scope(protection, table, generation);

        var decoder = reference is null
            ? protection.Descriptor.Adjacency!.Originals.Single(original =>
                original.SourcePaths.Contains(source.Path))
            : null;

        var reader = new NativeRowValues(protection, table, source, root, row);
        GraphAdjacencyRowEncoding.AddOriginalHeader(
            values,
            protection.Descriptor.IsMultigraph,
            reference,
            reference is not null
                ? table.Property("Original")
                : null,
            decoder,
            reader);

        return values;
    }

    private static ValueTask<ulong> NodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        MySqlGraphWriteProtection.ProtectedRow node,
        CancellationToken cancellationToken
    ) => MySqlGraphCompactReferences.ResolveNodeAsync(
        protection,
        generation,
        node.Source,
        node.Root,
        node.Values,
        cancellationToken);

    /// <summary>Copies the selected physical witness and canonical coordinates without reinterpreting a key.</summary>
    internal static void AddEndpointValues(
        Dictionary<IProperty, object?> values,
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow node,
        GraphAdjacencyEndpointSide side
    )
    {
        var decoder = MySqlGraphCompactReferences.EndpointDescriptor(protection, node.Source, side);
        GraphAdjacencyRowEncoding.AddEndpoint(
            values,
            decoder,
            new NativeRowValues(protection, null, node.Source, node.Root, node.Values));
    }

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
        var adjacency = protection.Descriptor.Adjacency!;
        var from = Has(adjacency, GraphAdjacencyTableRole.CompactNode)
            ? [table.Property("FromNode")]
            : adjacency
                .Endpoints
                .First(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.From)
                .CanonicalEqualityTuple
                .Select(property => property.Metadata)
                .ToArray();

        var to = Has(adjacency, GraphAdjacencyTableRole.CompactNode)
            ? [table.Property("ToNode")]
            : adjacency
                .Endpoints
                .First(endpoint => endpoint.Side is GraphAdjacencyEndpointSide.To)
                .CanonicalEqualityTuple
                .Select(property => property.Metadata)
                .ToArray();

        List<MySqlGraphParameter> parameters = [];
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

        var sql = $$"""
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

        List<string> alternatives = [];

        // WHY: The compiler can select narrow physical anchors or several literal families.
        // Join each complete actual FK witness and compare its canonical principal coordinates;
        // independent valid endpoint/original FKs do not prove that they represent the same edge.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var endpointIndex = 0; endpointIndex < adjacency.Endpoints.Count; endpointIndex++)
        {
            var endpoint = adjacency.Endpoints[endpointIndex];

            if (endpoint.Side != side)
            {
                continue;
            }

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

            alternatives.Add(
                $$"""
                EXISTS (SELECT 1 FROM {{principal.Address}} AS `endpoint` WHERE
                 {{string.Join(" AND ", predicates)}} LOCK IN SHARE MODE)
                """);
        }

        if (alternatives.Count == 0)
        {
            throw Invariant("A retained orientation lost its complete native endpoint decoder.");
        }

        return $$"""({{string.Join(" OR ", alternatives)}})""";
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

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    /// <summary>Retains native protected-row access and decoder selection outside shared composition.</summary>
    private readonly struct NativeRowValues
        : IGraphAdjacencyEndpointValues
    {
        private readonly MySqlGraphWriteProtection? _protection;
        private readonly MySqlGraphMutationTable? _table;
        private readonly GraphSourceDescriptor _source;
        private readonly MySqlGraphWriterSourceQuery.BoundRoot _root;
        private readonly object?[] _row;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public NativeRowValues(
            MySqlGraphWriteProtection? protection,
            MySqlGraphMutationTable? table,
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            object?[] row
        )
        {
            _protection = protection;
            _table = table;
            _source = source;
            _root = root;
            _row = row;
        }

        /// <inheritdoc />
        public IProperty Property(
            string name
        ) => _table!.Property(name);

        /// <inheritdoc />
        public IProperty? FindProperty(
            string name
        ) => _table!.Metadata.FindProperty(name);

        /// <inheritdoc />
        public IProperty WitnessColumn(
            IProperty selected
        ) => selected;

        /// <inheritdoc />
        public object? PrincipalValue(
            IProperty property,
            StoreObjectIdentifier address
        ) => _root.Value(_row, property);

        /// <inheritdoc />
        public object?[] CanonicalValues() => _root.Components(
            _source.Key
            ?? throw Invariant("A named original lost its complete canonical identity."),
            _row);

        /// <inheritdoc />
        public GraphAdjacencyEndpointWitnessDescriptor Endpoint(
            GraphAdjacencyEndpointSide side
        ) => MySqlGraphCompactReferences.EndpointDescriptor(_protection!, _source, side);
    }
}
