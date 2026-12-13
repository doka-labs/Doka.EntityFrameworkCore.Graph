namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Builds native set transitions over the transaction's current edges and first-touch images.</summary>
internal sealed class MySqlGraphJournalWalk
{
    private const int Origins = 2;
    private const int Old = (int)GraphDirectEdgeChangeKind.Removed;
    private const int Current = (int)GraphDirectEdgeChangeKind.Added;
    private readonly string _edges;
    private readonly string _graph;
    private readonly MySqlGraphJournalDefinition _mapping;
    private readonly string _reverse;
    private readonly string _walk;

    internal MySqlGraphJournalWalk(MySqlGraphJournalLease journal, string graph, string walk)
    {
        _mapping = journal.Definition;
        _reverse = journal.ReverseIndex;
        _graph = graph;
        _walk = walk;
        _edges = $"`{_mapping.EdgeTable}`";
    }

    private const string Events = """
        SELECT id, old_source AS s, old_target AS t, 1 AS existed
        FROM doka_graph_changes WHERE owner_id = CONNECTION_ID() AND kind = 'E' AND old_source IS NOT NULL
        UNION ALL
        SELECT id, new_source, new_target, 0
        FROM doka_graph_changes WHERE owner_id = CONNECTION_ID() AND kind = 'E' AND new_source IS NOT NULL
        """;

    // WHY: Only the first event for a native pair determines its initial membership. On
    // an update with equal old and new coordinates the old side wins the same-id tie.
    private const string Prior = $"""
        SELECT s, t, existed FROM (
            SELECT s, t, existed, ROW_NUMBER() OVER (PARTITION BY s, t ORDER BY id, existed DESC) AS position_id
            FROM ({Events}) AS events
        ) AS ranked WHERE position_id = 1
        """;

    // WHY: A payload update or an add followed by a delete may touch the root of a large
    // component without changing its topology. Only changed membership seeds the walks.
    internal string Seed => $"""
        INSERT INTO {_walk} (O0, K0, side, depth)
        SELECT DISTINCT p.s, p.s, {Origins}, 0 FROM ({Prior}) AS p
        LEFT JOIN {_edges} AS live FORCE INDEX (PRIMARY)
            ON live.`{_mapping.EdgeScope}` = {_graph}
            AND live.`{_mapping.Source}` = p.s AND live.`{_mapping.Target}` = p.t
        WHERE p.existed <> (live.`{_mapping.Source}` IS NOT NULL)
        LOCK IN SHARE MODE
        """;

    // WHY: Run both finite frontiers on the server. Each insertion must prove its own
    // warning count before the next statement can replace the diagnostics area.
    internal string Traverse => $"""
        BEGIN NOT ATOMIC
            DECLARE dg_depth BIGINT DEFAULT 0;
            DECLARE dg_rows BIGINT;
            DECLARE dg_warnings BIGINT;
            REPEAT
                {Predecessors};
                {VerifyWave}
            UNTIL dg_rows = 0 END REPEAT;
            SET dg_depth = 0;
            {Expand(first: true)};
            {VerifyWave}
            WHILE dg_rows > 0 DO
                {Expand(first: false)};
                {VerifyWave}
            END WHILE;
        END
        """;

    /// <summary>Checks each transition before advancing its frontier or accepting exhaustion.</summary>
    internal const string VerifyWave = """
        SET dg_rows = ROW_COUNT(), dg_warnings = @@warning_count;
        IF dg_rows < 0 OR dg_warnings <> 0 THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Graph frontier lacks an exact transition';
        END IF;
        SET dg_depth = dg_depth + 1;
        """;

    // WHY: The prefix before the first changed edge survives in the final graph.
    // Its reverse closure covers origins of both gained and lost positive paths.
    private string Predecessors => $"""
        INSERT INTO {_walk} (O0, K0, side, depth)
        SELECT DISTINCT e.`{_mapping.Source}`, e.`{_mapping.Source}`, {Origins}, dg_depth + 1
        FROM {_walk} AS w STRAIGHT_JOIN {_edges} AS e FORCE INDEX ({_reverse})
            ON e.`{_mapping.EdgeScope}` = {_graph} AND e.`{_mapping.Target}` = w.K0
        LEFT JOIN {_walk} AS seen ON seen.side = {Origins}
            AND seen.O0 = e.`{_mapping.Source}` AND seen.K0 = e.`{_mapping.Source}`
        WHERE w.side = {Origins} AND w.depth = dg_depth AND seen.side IS NULL
        LOCK IN SHARE MODE
        """;

    // WHY: The first wave starts both sides from separate origin rows. A positive
    // return to an origin must not be discarded as an already visited zero-hop pair.
    private string Expand(bool first)
    {
        var source = first ? $"w.side = {Origins}" : $"w.side <> {Origins} AND w.depth = dg_depth";
        var side = first ? "sides.side" : "w.side";
        var both = first ? $"CROSS JOIN (SELECT {Old} AS side UNION ALL SELECT {Current}) AS sides" : string.Empty;
        var initial = first ? source : $"w.side = {Old} AND w.depth = dg_depth";

        // WHY: The old walk reads unchanged live edges plus the original images of touched
        // pairs. Keep the two seeks separate so MariaDB never materializes the whole graph.
        return $"""
            INSERT INTO {_walk} (O0, K0, side, depth)
            WITH prior AS ({Prior})
            SELECT DISTINCT step.O0, step.K0, step.side, dg_depth + 1
            FROM (
                (SELECT w.O0, e.`{_mapping.Target}` AS K0, {side} AS side
                FROM {_walk} AS w {both} STRAIGHT_JOIN {_edges} AS e FORCE INDEX (PRIMARY)
                    ON e.`{_mapping.EdgeScope}` = {_graph} AND e.`{_mapping.Source}` = w.K0
                LEFT JOIN prior AS p ON p.s = w.K0 AND p.t = e.`{_mapping.Target}`
                WHERE {source} AND ({side} = {Current} OR p.s IS NULL)
                LOCK IN SHARE MODE)
                UNION ALL
                SELECT w.O0, p.t, {Old} FROM {_walk} AS w JOIN prior AS p ON p.s = w.K0
                WHERE {initial} AND p.existed = 1
            ) AS step
            LEFT JOIN {_walk} AS seen ON seen.side = step.side AND seen.O0 = step.O0 AND seen.K0 = step.K0
            WHERE seen.side IS NULL
            """;
    }

    // WHY: Native equality can collapse different spellings. Resolve removed pairs against
    // the first original node image, including a deletion followed by a case-only replacement.
    internal string Difference => $"""
        WITH originals AS (
            SELECT old_source AS k, ROW_NUMBER() OVER (PARTITION BY old_source ORDER BY id) AS position_id
            FROM doka_graph_changes WHERE owner_id = CONNECTION_ID() AND kind = 'N' AND old_source IS NOT NULL
        )
        SELECT CASE WHEN w.side = {Old} THEN COALESCE(a.k, s.`{_mapping.NodeKey}`)
                ELSE s.`{_mapping.NodeKey}` END AS O0,
            CASE WHEN w.side = {Old} THEN COALESCE(b.k, t.`{_mapping.NodeKey}`)
                ELSE t.`{_mapping.NodeKey}` END AS K0,
            w.side AS EffectKind
        FROM {_walk} AS w
        LEFT JOIN {_walk} AS other ON other.O0 = w.O0 AND other.K0 = w.K0 AND other.side = 1 - w.side
        LEFT JOIN `{_mapping.NodeTable}` AS s ON s.`{_mapping.NodeScope}` = {_graph} AND s.`{_mapping.NodeKey}` = w.O0
        LEFT JOIN `{_mapping.NodeTable}` AS t ON t.`{_mapping.NodeScope}` = {_graph} AND t.`{_mapping.NodeKey}` = w.K0
        LEFT JOIN originals AS a ON a.k = w.O0 AND a.position_id = 1
        LEFT JOIN originals AS b ON b.k = w.K0 AND b.position_id = 1
        WHERE w.side <> {Origins} AND other.side IS NULL
        LOCK IN SHARE MODE
        """;
}
