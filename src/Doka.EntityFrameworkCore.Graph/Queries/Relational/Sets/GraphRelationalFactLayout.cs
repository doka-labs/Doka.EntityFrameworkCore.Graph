namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Proves the native joins identify exactly one original and one principal on either side.</summary>
internal static class GraphRelationalFactLayout
{
    /// <summary>Proves a single physical row is the complete, unambiguous node identity.</summary>
    internal static bool CoversNodes(
        GraphSourceDescriptor node
    ) => PhysicalSource(node)
        && CoversPrimaryKey(node, node.Key!, null, exact: false)
        && PlainKey(node.Key!)
        && (node.GraphKey is null || PlainKey(node.GraphKey));

    /// <summary>Projects the complete scoped key set using the storage owner's bound scope values.</summary>
    internal static string Nodes(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node
    )
    {
        var metadata = node.Metadata;
        var table = tables.Quote(metadata.GetTableName()!);
        if (metadata.GetSchema() is { } schema)
        {
            table = $"{tables.Quote(schema)}.{table}";
        }

        var columns = node.Key!.Components.Select((component, index)
            => $$"""{{tables.Quote(component.Property!.NativeFacts[0].ColumnName!)}} AS {{
                tables.Quote("K" + index.ToString(CultureInfo.InvariantCulture))}}""");

        var conditions = tables
            .GraphValues()
            .Select((value, index)
                => $"{tables.Quote(node.GraphKey!.Components[index].Property!.NativeFacts[0].ColumnName!)} = {value}");

        var where = node.GraphKey is null
            ? string.Empty
            : $" WHERE {string.Join(" AND ", conditions)}";

        return $$"""SELECT {{string.Join(", ", columns)}}{{tables.ScopeColumnsSql()}} FROM {{table}}{{where}}""";
    }

    internal static bool Covers(
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge
    ) => node.GraphKey?.Components.Count == edge.GraphKey?.Components.Count
        && PhysicalSource(node)
        && PhysicalSource(edge)
        && CoversPrimaryKey(node, node.Key!, null, exact: false)
        && CoversPrimaryKey(edge, edge.SourceKey!, edge.TargetKey!, exact: true)
        && SameDomain(node.Key!, edge.SourceKey!)
        && SameDomain(node.Key!, edge.TargetKey!)
        && (node.GraphKey is null || SameDomain(node.GraphKey, edge.GraphKey!));

    /// <summary>Proves named original identity when only the positive endpoint relation is consumed.</summary>
    internal static bool CoversNamedPairs(
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge
    ) => node.GraphKey?.Components.Count == edge.GraphKey?.Components.Count
        && CoversNodes(node)
        && PhysicalSource(edge)
        && edge.Key is { } key
        && PlainKey(key)
        && CoversPrimaryKey(edge, key, null, exact: false)
        && SameDomain(node.Key!, edge.SourceKey!)
        && SameDomain(node.Key!, edge.TargetKey!)
        && (node.GraphKey is null || SameDomain(node.GraphKey, edge.GraphKey!));

    /// <summary>Proves that the edge rows alone determine the paths between the stored node keys.</summary>
    internal static bool CoversSavedPaths(
        GraphModelDescriptor model
    ) => model is { Kind: GraphKind.Directed, Adjacency: null }
        && model
            .Sources
            .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .Take(2)
            .ToArray() is [var node]
        && model
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Edge)
                .Take(2)
                .ToArray() is
            [
                {
                    EdgeKind: null,
                    SourceKey.BindingKind: not GraphEndpointBindingKind.PrincipalJoin,
                    TargetKey.BindingKind: not GraphEndpointBindingKind.PrincipalJoin,
                } edge,
            ]
        && (model.IsMultigraph
            ? CoversNamedPairs(node, edge)
            : Covers(node, edge));

    private static bool PhysicalSource(
        GraphSourceDescriptor source
    )
    {
        var metadata = source.Metadata;

        // WHY: An optional dependent may be absent even when its shared table row exists. Only an
        // independent physical table has the exact row membership used by the direct native joins.
        var mappings = metadata
            .GetTableMappings()
            .Take(2)
            .ToArray();

        return mappings is [{ Table.IsShared: false } mapping]
            && !mapping.Table.IsOptional(metadata)
            && !metadata.IsOwned()
            && metadata.BaseType is null
            && !metadata
                .GetDerivedTypes()
                .Any()
            && metadata.GetDeclaredQueryFilters()
                .Count
            == 0
            && metadata.GetTableName() is not null
            && metadata.GetViewName() is null
            && metadata.GetSqlQuery() is null
            && metadata.GetFunctionName() is null
            && !source.Roles.Any(role => role.Kind is GraphRoleKind.SourceFilter);
    }

    private static bool CoversPrimaryKey(
        GraphSourceDescriptor source,
        GraphKeyDescriptor first,
        GraphKeyDescriptor? second,
        bool exact
    )
    {
        if (source.Metadata.FindPrimaryKey() is not { } primary)
        {
            return false;
        }

        var properties = (source.GraphKey?.Properties ?? [])
            .Concat(first.Properties)
            .Concat(second?.Properties ?? []);

        var mapped = properties
            .Select(property => property.Metadata)
            .ToHashSet();

        // WHY: A physical surrogate outside the mapped tuple could hide conflicting logical claims. A key
        // inside the tuple, for example one that is unique across graphs, already makes the tuple unique. Reads of
        // unnamed edges force the primary index as an incident prefix, so their key must be the complete tuple.
        return exact
            ? mapped.SetEquals(primary.Properties)
            : mapped.IsSupersetOf(primary.Properties);
    }

    private static bool PlainKey(
        GraphKeyDescriptor key
    ) => key.Components.All(component
        => component.Property is
            { IsNullable: false, NativeFacts: [{ ColumnName: not null }], ClrType.IsEnum: false } property
        && Type.GetTypeCode(property.ClrType) is TypeCode.String or TypeCode.Int32 or TypeCode.Int64
        && property.Metadata.GetRelationalTypeMapping()
            .Converter is null);

    private static bool SameDomain(
        GraphKeyDescriptor first,
        GraphKeyDescriptor second
    )
    {
        if (first.Components.Count != second.Components.Count
            || !PlainKey(first)
            || !PlainKey(second))
        {
            return false;
        }

        for (var index = 0; index < first.Components.Count; index++)
        {
            var left = first.Components[index].Property!;
            var right = second.Components[index].Property!;
            var a = left.NativeFacts[0];
            var b = right.NativeFacts[0];
            if (left.ClrType != right.ClrType
                || a.ColumnType != b.ColumnType
                || a.Collation != b.Collation)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Projects canonical principal values, preserving edge orientation independently of traversal.</summary>
    internal static string Projection(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        bool oriented,
        bool exposeMissing = false,
        Func<GraphSourceDescriptor, string>? beforeSource = null,
        string? edgeHint = null,
        string principalJoin = "JOIN",
        bool distinct = false
    ) => BuildProjection(
        tables,
        node,
        edge,
        direction,
        oriented,
        exposeMissing,
        null,
        beforeSource: beforeSource,
        edgeHint: edgeHint,
        principalJoin: principalJoin,
        distinct: distinct);

    /// <summary>Exposes the raw incident key only for comparison with a known principal frontier.</summary>
    internal static string FrontierProjection(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        string indexHint
    ) => BuildProjection(
        tables,
        node,
        edge,
        direction,
        false,
        true,
        indexHint);

    /// <summary>Projects physical keys for equality only after proving both endpoint joins.</summary>
    internal static string ComparisonProjection(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        Func<GraphSourceDescriptor, string>? beforeSource = null
    ) => BuildProjection(
        tables,
        node,
        edge,
        direction,
        false,
        false,
        null,
        comparisonOnly: true,
        beforeSource: beforeSource);

    /// <summary>Keeps missing endpoints distinguishable when storing scalar pairs under a primary key.</summary>
    internal static string CheckedPairProjection(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        bool distinct
    ) => BuildProjection(
        tables,
        node,
        edge,
        direction,
        false,
        true,
        null,
        checkedPair: true,
        distinct: distinct);

    private static string BuildProjection(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        GraphTraversalDirection direction,
        bool oriented,
        bool exposeMissing,
        string? frontierIndexHint,
        bool comparisonOnly = false,
        Func<GraphSourceDescriptor, string>? beforeSource = null,
        bool checkedPair = false,
        string? edgeHint = null,
        string principalJoin = "JOIN",
        bool distinct = false
    )
    {
        var forward = direction is GraphTraversalDirection.Forward;
        var nodes = Table(node);
        List<string> from = [];
        List<string> to = [];
        var scope = AddJoinConditions(tables, node, edge, from, to);
        var columns = ProjectedColumns(
            tables,
            node.Key!,
            edge,
            forward,
            oriented,
            comparisonOnly,
            frontierIndexHint is not null,
            checkedPair);

        var join = exposeMissing
            ? "LEFT JOIN"
            : principalJoin;

        var predicate = scope.Count == 0
            ? "1 = 1"
            : string.Join(" AND ", scope);

        if (comparisonOnly)
        {
            return $$"""
                SELECT {{string.Join(", ", columns)}} FROM {{Table(edge)}} AS e WHERE {{predicate}}
                """;
        }

        if (frontierIndexHint is not null)
        {
            var alias = forward
                ? "t"
                : "s";

            var condition = string.Join(
                " AND ",
                forward
                    ? to
                    : from);

            return $$"""
                SELECT {{string.Join(", ", columns)}}
                FROM {{Table(edge)}} AS e{{frontierIndexHint}}
                LEFT JOIN {{nodes}} AS {{alias}} ON {{condition}}
                WHERE {{predicate}}
                """;
        }

        var quantifier = distinct
            ? "DISTINCT "
            : string.Empty;

        return $$"""
            SELECT {{quantifier}}{{string.Join(", ", columns)}}
            FROM {{Table(edge)}} AS e{{edgeHint}}
            {{join}} {{nodes}} AS s ON {{string.Join(" AND ", from)}}
            {{join}} {{nodes}} AS t ON {{string.Join(" AND ", to)}}
            WHERE {{predicate}}
            """;

        string Table(
            GraphSourceDescriptor source
        )
        {
            if (beforeSource is not null)
            {
                return beforeSource(source);
            }

            return source.Metadata.GetSchema() is { } schema
                ? $"{tables.Quote(schema)}.{tables.Quote(source.Metadata.GetTableName()!)}"
                : tables.Quote(source.Metadata.GetTableName()!);
        }
    }

    /// <summary>Adds the endpoint join conditions and returns the bound scope conditions on the edge.</summary>
    private static List<string> AddJoinConditions(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        List<string> from,
        List<string> to
    )
    {
        var graph = tables
            .GraphValues()
            .ToArray();

        var key = node.Key!;
        List<string> scope = [];

        for (var index = 0; index < graph.Length; index++)
        {
            var graphColumn = Column(tables, node.GraphKey!, index);
            var inventory = Column(tables, edge.GraphKey!, index);
            scope.Add($"e.{inventory} = {graph[index]}");
            from.Add($"s.{graphColumn} = e.{inventory}");
            to.Add($"t.{graphColumn} = e.{inventory}");
        }

        for (var index = 0; index < key.Components.Count; index++)
        {
            var column = Column(tables, key, index);
            from.Add($"e.{Column(tables, edge.SourceKey!, index)} = s.{column}");
            to.Add($"e.{Column(tables, edge.TargetKey!, index)} = t.{column}");
        }

        return scope;
    }

    private static List<string> ProjectedColumns(
        GraphRelationalSetStorage tables,
        GraphKeyDescriptor key,
        GraphSourceDescriptor edge,
        bool forward,
        bool oriented,
        bool comparisonOnly,
        bool seekOrigin,
        bool checkedPair
    )
    {
        List<string> columns = [];

        for (var index = 0; index < key.Components.Count; index++)
        {
            var column = Column(tables, key, index);
            var suffix = index.ToString(CultureInfo.InvariantCulture);

            if (oriented)
            {
                columns.Add($"""s.{column} AS {tables.Quote("S" + suffix)}""");
                columns.Add($"""t.{column} AS {tables.Quote("T" + suffix)}""");
            }

            // WHY: A join from a known principal can seek the edge directly on its foreign key.
            // That raw key is only a comparison operand. The caller must publish the principal spelling.
            var origin = comparisonOnly || seekOrigin
                ? $"e.{Column(tables, forward ? edge.SourceKey! : edge.TargetKey!, index)}"
                : $"{(forward ? "s" : "t")}.{column}";

            var target = comparisonOnly
                ? $"e.{Column(tables, forward ? edge.TargetKey! : edge.SourceKey!, index)}"
                : $"{(forward ? "t" : "s")}.{column}";

            if (checkedPair)
            {
                // WHY: A missing join cannot use a shared sentinel. Each physical key must survive
                // until the ordered integrity check, including several missing targets of one source.
                var sourceKey = Column(
                    tables,
                    forward
                        ? edge.SourceKey!
                        : edge.TargetKey!,
                    index);

                var targetKey = Column(
                    tables,
                    forward
                        ? edge.TargetKey!
                        : edge.SourceKey!,
                    index);

                columns.Add($"COALESCE({origin}, e.{sourceKey})");
                columns.Add($"COALESCE({target}, e.{targetKey})");
                columns.Add($"{origin} IS NULL OR {target} IS NULL");

                continue;
            }

            columns.Add($"""{origin} AS {tables.Quote("O" + suffix)}""");
            columns.Add($"""{target} AS {tables.Quote("K" + suffix)}""");
        }

        if (oriented)
        {
            columns.Add($"""{(int)EdgeKind.Directed} AS {tables.Quote("Kind")}""");
        }

        return columns;
    }

    private static string Column(
        GraphRelationalSetStorage tables,
        GraphKeyDescriptor descriptor,
        int index
    ) => tables.Quote(descriptor.Components[index].Property!.NativeFacts[0].ColumnName!);
}
