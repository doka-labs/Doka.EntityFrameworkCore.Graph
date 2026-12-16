namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Builds the reachability difference of one save from its verified edge changes and the live edges.</summary>
/// <remarks>
/// Every statement starts at a changed endpoint pair and seeks the edge keys. No statement reads an unrelated part of
/// the graph instance.
/// </remarks>
internal sealed class GraphRelationalSavedPaths
{
    private const int Lost = (int)GraphDirectEdgeChangeKind.Removed;
    private const int Gained = (int)GraphDirectEdgeChangeKind.Added;

    private readonly GraphSourceDescriptor _edge;
    private readonly string[] _keys;
    private readonly GraphSourceDescriptor _node;
    private readonly string _ordered;
    private readonly string[] _origins;
    private readonly GraphRelationalSetStorage _tables;

    /// <param name="tables">The owner of the result roles and the bound scope parameters.</param>
    /// <param name="node">The only node source.</param>
    /// <param name="edge">The only edge source.</param>
    /// <param name="ordered">The join operator that keeps the frontier before the edge seek.</param>
    internal GraphRelationalSavedPaths(
        GraphRelationalSetStorage tables,
        GraphSourceDescriptor node,
        GraphSourceDescriptor edge,
        string ordered
    )
    {
        _tables = tables;
        _node = node;
        _edge = edge;
        _ordered = ordered;
        _origins = Names("O");
        _keys = Names("K");
    }

    private string Kind => _tables.Quote("EffectKind");

    /// <summary>Selects each endpoint pair whose membership differs between the original and the saved edges.</summary>
    /// <remarks>
    /// The live edges and the exact net change give the original number of parallel edges. An edge that only moved to
    /// another key, or that was replaced by a parallel edge, keeps its endpoint pair.
    /// </remarks>
    internal string ChangedPairs(
        string changes
    )
    {
        var pairs = List("c", [.. _origins, .. _keys]);
        var grouped = Names("S")
            .Concat(Names("T"))
            .ToArray();

        var named = string.Join(
            ", ",
            grouped.Zip(
                [.. _origins, .. _keys],
                (change, pair) => $"{_tables.Quote(change)} AS {_tables.Quote(pair)}"));

        var condition = $"""
            {Scope("e", _edge.GraphKey)} AND {Seek("e", _edge.SourceKey!, "c", _origins)}
                    AND {Seek("e", _edge.TargetKey!, "c", _keys)}
            """;

        return $$"""
            SELECT {{List("m", [.. _origins, .. _keys])}},
                CASE WHEN m.dg_live > 0 THEN {{Gained}} ELSE {{Lost}} END AS {{Kind}}
            FROM (
                SELECT {{pairs}}, c.dg_net, (SELECT COUNT(*) FROM {{Table(_edge)}} AS e WHERE {{condition}}) AS dg_live
                FROM (
                    SELECT {{named}}, SUM(CASE WHEN {{Kind}} = {{Gained}} THEN 1 ELSE -1 END) AS dg_net
                    FROM ({{changes}}) AS dg_change WHERE {{Kind}} IN ({{Gained}}, {{Lost}})
                    GROUP BY {{string.Join(", ", grouped.Select(_tables.Quote))}}
                ) AS c
            ) AS m
            WHERE (m.dg_live > 0 AND m.dg_live <= m.dg_net) OR (m.dg_live = 0 AND m.dg_net < 0)
            """;
    }

    /// <summary>Selects the start of every edge that ends at one frontier row and is not an origin yet.</summary>
    internal string Predecessors(
        string frontier,
        string known
    ) => $$"""
        SELECT DISTINCT {{EdgeList("e", _edge.SourceKey!, _keys)}} FROM ({{frontier}}) AS w
        JOIN {{Table(_edge)}} AS e ON {{Scope("e", _edge.GraphKey)}} AND {{Seek("e", _edge.TargetKey!, "w", _keys)}}
        WHERE NOT EXISTS (
            SELECT 1 FROM ({{known}}) AS k WHERE {{Seek("e", _edge.SourceKey!, "k", _keys)}})
        """;

    /// <summary>Extends one frontier by one edge on each side and omits pairs that this side already visited.</summary>
    /// <param name="frontier">Selects the origin, the reached key and the side of every frontier row.</param>
    /// <param name="pairs">Selects the changed endpoint pairs.</param>
    /// <param name="known">Selects the visited pairs of both sides, or null for the first wave.</param>
    internal string Successors(
        string frontier,
        string pairs,
        string? known
    )
    {
        var seen = known is null
            ? string.Empty
            : $$"""
             WHERE NOT EXISTS (
                SELECT 1 FROM ({{known}}) AS k
                WHERE {{Same("k", [.. _origins, .. _keys], "n", [.. _origins, .. _keys])}} AND k.{{Kind}} = n.{{Kind}})
            """;

        return $$"""
            SELECT DISTINCT {{List("n", [.. _origins, .. _keys])}}, n.{{Kind}} FROM (
                SELECT {{Reached()}}, w.{{Kind}} FROM ({{frontier}}) AS w
                JOIN {{Table(_edge)}} AS e ON {{Follow("w")}}
                WHERE w.{{Kind}} = {{Gained}} OR {{Original(pairs)}}
                UNION ALL
                SELECT {{List("w", _origins)}}, {{List("l", _keys)}}, w.{{Kind}} FROM ({{frontier}}) AS w
                JOIN ({{pairs}}) AS l ON {{Same("l", _origins, "w", _keys)}} AND l.{{Kind}} = {{Lost}}
                WHERE w.{{Kind}} = {{Lost}}
            ) AS n{{seen}}
            """;
    }

    /// <summary>Selects the pairs of both sides in one statement whose recursion has no depth limit.</summary>
    /// <param name="pairs">Selects the changed endpoint pairs.</param>
    /// <param name="lateral">Whether one correlated step reads the live and the lost edges.</param>
    internal string Walks(
        string pairs,
        bool lateral
    )
    {
        var sources = Columns(_keys);
        var columns = Columns([.. _origins, .. _keys]);
        var lost = $"JOIN ({pairs}) AS l ON {Same("l", _origins, "w", _keys)} AND l.{Kind} = {Lost}";
        var start = $"(SELECT {Aliases(_keys, _origins)}, {sources} FROM dg_sources) AS w";

        // WHY: PostgreSQL permits one recursive reference. SQLite has no LATERAL, but it evaluates several recursive
        // terms. Both forms keep the edge seek and the few lost pairs apart, so neither materializes the edges.
        var original = lateral
            ? $$"""
            SELECT {{List("w", _origins)}}, {{List("n", _keys)}} FROM {{start}} CROSS JOIN LATERAL ({{Step()}}) AS n
            UNION
            SELECT {{List("w", _origins)}}, {{List("n", _keys)}} FROM dg_old AS w CROSS JOIN LATERAL ({{Step()}}) AS n
            """
            : $$"""
            SELECT {{Reached()}} FROM {{start}} {{_ordered}} {{Table(_edge)}} AS e ON {{Follow("w")}}
            WHERE {{Original(pairs)}}
            UNION
            SELECT {{List("w", _origins)}}, {{List("l", _keys)}} FROM {{start}} {{lost}}
            UNION
            SELECT {{Reached()}} FROM dg_old AS w {{_ordered}} {{Table(_edge)}} AS e ON {{Follow("w")}}
            WHERE {{Original(pairs)}}
            UNION
            SELECT {{List("w", _origins)}}, {{List("l", _keys)}} FROM dg_old AS w {{lost}}
            """;

        // WHY: Up to the first changed edge, a path exists in both graphs. The predecessors in the saved edges
        // therefore include every origin of a lost path as well.
        return $$"""
            WITH RECURSIVE dg_sources ({{sources}}) AS (
                SELECT {{List("c", _origins)}} FROM ({{pairs}}) AS c
                UNION
                SELECT {{EdgeList("e", _edge.SourceKey!, _keys)}} FROM dg_sources AS w
                {{_ordered}} {{Table(_edge)}} AS e
                    ON {{Scope("e", _edge.GraphKey)}} AND {{Seek("e", _edge.TargetKey!, "w", _keys)}}
            ), dg_new ({{columns}}) AS (
                SELECT {{Reached()}} FROM {{start}} {{_ordered}} {{Table(_edge)}} AS e ON {{Follow("w")}}
                UNION
                SELECT {{Reached()}} FROM dg_new AS w {{_ordered}} {{Table(_edge)}} AS e ON {{Follow("w")}}
            ), dg_old ({{columns}}) AS (
                {{original}}
            )
            SELECT {{columns}}, {{Lost}} AS {{Kind}} FROM dg_old
            UNION ALL
            SELECT {{columns}}, {{Gained}} AS {{Kind}} FROM dg_new
            """;

        string Step() => $$"""
            SELECT {{EdgeList("e", _edge.TargetKey!, _keys)}} FROM {{Table(_edge)}} AS e
            WHERE {{Follow("w")}} AND {{Original(pairs)}}
            UNION ALL
            SELECT {{List("l", _keys)}} FROM ({{pairs}}) AS l
            WHERE {{Same("l", _origins, "w", _keys)}} AND l.{{Kind}} = {{Lost}}
            """;
    }

    /// <summary>Keeps each pair that exists on exactly one side and publishes the stored node keys.</summary>
    /// <param name="walks">Selects the visited pairs of both sides.</param>
    /// <param name="changes">Selects the verified edge changes.</param>
    internal string Difference(
        string walks,
        string changes
    )
    {
        string[] pairs = [.. _origins, .. _keys];

        // WHY: A save can delete a node together with its edges. Only the removed edges still name its stored key,
        // which can differ from the key of a later node under a case-insensitive collation.
        var retired = $$"""
            SELECT {{Aliases(Names("S"), _keys)}} FROM ({{changes}}) AS dg_start WHERE {{Kind}} = {{Lost}}
            UNION
            SELECT {{Aliases(Names("T"), _keys)}} FROM ({{changes}}) AS dg_end WHERE {{Kind}} = {{Lost}}
            """;

        var keys = Columns(_keys);
        var unique = $$"""
            SELECT {{string.Join(", ", _keys.Select(key => $"MIN({_tables.Quote(key)}) AS {_tables.Quote(key)}"))}}
            FROM ({{retired}}) AS dg_retired GROUP BY {{keys}}
            """;

        return $$"""
            SELECT {{Stored("a", "s", _origins)}}, {{Stored("b", "t", _keys)}}, p.{{Kind}} FROM (
                SELECT {{Columns(pairs)}}, MIN({{Kind}}) AS {{Kind}} FROM ({{walks}}) AS dg_walk
                GROUP BY {{Columns(pairs)}} HAVING COUNT(*) = 1
            ) AS p
            LEFT JOIN {{Table(_node)}} AS s
                ON {{Scope("s", _node.GraphKey)}} AND {{Seek("s", _node.Key!, "p", _origins)}}
            LEFT JOIN {{Table(_node)}} AS t
                ON {{Scope("t", _node.GraphKey)}} AND {{Seek("t", _node.Key!, "p", _keys)}}
            LEFT JOIN ({{unique}}) AS a ON p.{{Kind}} = {{Lost}} AND {{Same("a", _keys, "p", _origins)}}
            LEFT JOIN ({{unique}}) AS b ON p.{{Kind}} = {{Lost}} AND {{Same("b", _keys, "p", _keys)}}
            """;

        string Stored(
            string old,
            string live,
            string[] names
        ) => string.Join(
            ", ",
            names.Select((name, index) =>
            {
                var previous = $"{old}.{_tables.Quote(_keys[index])}";
                var stored = $"{live}.{Column(_node.Key!, index)}";

                return $"COALESCE({previous}, {stored}) AS {_tables.Quote(name)}";
            }));
    }

    /// <summary>Excludes a live edge whose endpoint pair did not exist before the save.</summary>
    private string Original(
        string pairs
    ) => $$"""
        NOT EXISTS (SELECT 1 FROM ({{pairs}}) AS g WHERE {{Seek("e", _edge.SourceKey!, "g", _origins)}}
            AND {{Seek("e", _edge.TargetKey!, "g", _keys)}} AND g.{{Kind}} = {{Gained}})
        """;

    private string Follow(
        string frontier
    ) => $"{Scope("e", _edge.GraphKey)} AND {Seek("e", _edge.SourceKey!, frontier, _keys)}";

    /// <summary>Projects the origin of one frontier row and the end of the edge that it follows.</summary>
    private string Reached() => $"{List("w", _origins)}, {EdgeList("e", _edge.TargetKey!, _keys)}";

    private string Scope(
        string alias,
        GraphKeyDescriptor? graph
    )
    {
        var values = _tables
            .GraphValues()
            .ToArray();

        return graph is null || values.Length == 0
            ? "1 = 1"
            : string.Join(" AND ", values.Select((value, index) => $"{alias}.{Column(graph, index)} = {value}"));
    }

    private string Seek(
        string alias,
        GraphKeyDescriptor key,
        string frontier,
        string[] names
    ) => string.Join(
        " AND ",
        names.Select((name, index) => $"{alias}.{Column(key, index)} = {frontier}.{_tables.Quote(name)}"));

    private string Same(
        string left,
        string[] first,
        string right,
        string[] second
    ) => string.Join(
        " AND ",
        first.Select((name, index) => $"{left}.{_tables.Quote(name)} = {right}.{_tables.Quote(second[index])}"));

    private string List(
        string alias,
        string[] names
    ) => string.Join(", ", names.Select(name => $"{alias}.{_tables.Quote(name)}"));

    private string Aliases(
        string[] names,
        string[] aliases
    ) => string.Join(", ", names.Select((name, index) => $"{_tables.Quote(name)} AS {_tables.Quote(aliases[index])}"));

    private string EdgeList(
        string alias,
        GraphKeyDescriptor key,
        string[] names
    ) => string.Join(", ", names.Select((name, index) => $"{alias}.{Column(key, index)} AS {_tables.Quote(name)}"));

    private string Columns(
        string[] names
    ) => string.Join(", ", names.Select(_tables.Quote));

    private string[] Names(
        string prefix
    ) => _node.Key!
        .Components
        .Select((_, index) => prefix + index.ToString(CultureInfo.InvariantCulture))
        .ToArray();

    private string Column(
        GraphKeyDescriptor key,
        int index
    ) => _tables.Quote(key.Components[index].Property!.NativeFacts[0].ColumnName!);

    private string Table(
        GraphSourceDescriptor source
    )
    {
        var name = _tables.Quote(source.Metadata.GetTableName()!);

        return source.Metadata.GetSchema() is { } schema
            ? $"{_tables.Quote(schema)}.{name}"
            : name;
    }
}
