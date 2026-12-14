namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Builds native set transitions over the transaction's current edges and first-touch images.</summary>
internal sealed class MySqlGraphJournalWalk
{
    private const int Origins = 2;
    private const int Old = (int)GraphDirectEdgeChangeKind.Removed;
    private const int Current = (int)GraphDirectEdgeChangeKind.Added;

    // WHY: Unpivot both images with one event-table reference. MySQL cannot open a
    // transaction-local temporary table separately for the old and new sides of a UNION.
    private const string Events = """
        SELECT id, IF(existed, old_source, new_source) AS s, IF(existed, old_target, new_target) AS t, existed
        FROM doka_graph_changes CROSS JOIN (SELECT 1 AS existed UNION ALL SELECT 0) AS image
        WHERE owner_id = CONNECTION_ID() AND kind = 'E' AND IF(existed, old_source, new_source) IS NOT NULL
        """;

    // WHY: Only the first event for a native pair determines its initial membership. On
    // an update with equal old and new coordinates the old side wins the same-id tie.
    private const string Prior = $"""
        SELECT s, t, existed FROM (
            SELECT s, t, existed, ROW_NUMBER() OVER (PARTITION BY s, t ORDER BY id, existed DESC) AS position_id
            FROM ({Events}) AS events
        ) AS ranked WHERE position_id = 1
        """;

    /// <summary>Checks each transition before advancing its frontier or accepting exhaustion.</summary>
    internal const string VerifyWave = """
        SET dg_rows = ROW_COUNT(), dg_warnings = @@warning_count;
        IF dg_rows < 0 OR dg_warnings <> 0 THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Graph frontier lacks an exact transition';
        END IF;
        SET dg_depth = dg_depth + 1;
        """;

    // WHY: Native equality can collapse different spellings. Resolve removed pairs against
    // the first original node image, including a deletion followed by a case-only replacement.
    private const string Originals = """
        WITH originals AS (
            SELECT old_source AS k, ROW_NUMBER() OVER (PARTITION BY old_source ORDER BY id) AS position_id
            FROM doka_graph_changes WHERE owner_id = CONNECTION_ID() AND kind = 'N' AND old_source IS NOT NULL
        )
        """;

    private readonly string _edges;
    private readonly string _graph;
    private readonly MySqlGraphJournalDefinition _mapping;
    private readonly string _reverse;
    private readonly string _walk;

    internal MySqlGraphJournalWalk(
        MySqlGraphJournalLease journal,
        string graph,
        string walk
    )
    {
        _mapping = journal.Definition;
        _reverse = journal.ReverseIndex;
        _graph = graph;
        _walk = walk;
        _edges = $"`{_mapping.EdgeTable}`";
    }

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

    // WHY: The prefix before the first changed edge survives in the final graph.
    // Its reverse closure covers origins of both gained and lost positive paths.
    private string Predecessors => Reverse(_walk, "dg_depth", true);

    internal string Difference => _mapping.IsMySql
        ? MySqlDifference
        : $"""
        {Originals}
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

    // WHY: One visit per pair and side makes a single occurrence the symmetric difference.
    // Count only positive paths. The zero-length origin markers are not visits.
    // Project the two endpoints through one original-key lookup. Each endpoint contributes
    // exactly one non-null value to its aggregate, even when both refer to the same node.
    private string MySqlDifference => $"""
        {Originals}
        SELECT MAX(IF(endpoint.origin, COALESCE(a.k, n.`{_mapping.NodeKey}`), NULL)) AS O0,
            MAX(IF(endpoint.origin, NULL, COALESCE(a.k, n.`{_mapping.NodeKey}`))) AS K0,
            w.side AS EffectKind
        FROM (
            SELECT O0, K0, side, COUNT(*) OVER (PARTITION BY O0, K0) AS copies
            FROM {_walk} WHERE side <> {Origins}
        ) AS w
        CROSS JOIN (SELECT 1 AS origin UNION ALL SELECT 0) AS endpoint
        LEFT JOIN `{_mapping.NodeTable}` AS n ON n.`{_mapping.NodeScope}` = {_graph}
            AND n.`{_mapping.NodeKey}` = IF(endpoint.origin, w.O0, w.K0)
        LEFT JOIN originals AS a ON w.side = {Old} AND a.position_id = 1 AND a.k = IF(endpoint.origin, w.O0, w.K0)
        WHERE w.copies = 1
        GROUP BY w.O0, w.K0, w.side
        LOCK IN SHARE MODE
        """;

    /// <summary>Returns a negative receipt for an unknown count or any native warning.</summary>
    internal static string CountStatement(
        string statement
    ) => $"""
        BEGIN NOT ATOMIC
            DECLARE dg_rows BIGINT;
            DECLARE dg_warnings BIGINT;
            {statement};
            SET dg_rows = ROW_COUNT(), dg_warnings = @@warning_count;
            SELECT IF(dg_warnings = 0, dg_rows, -1);
        END
        """;

    // WHY: Run both finite frontiers on the server. Each insertion must prove its own
    // warning count before the next statement can replace the diagnostics area.
    internal string Traverse(
        string projection
    ) => $"""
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
            {projection};
            {VerifyWave}
            SELECT dg_rows;
        END
        """;

    // WHY: MySQL cannot reopen a temporary table. Stage candidates in a second relation
    // and subtract previous visits there. MariaDB can exclude them in the same statement.
    internal string Reverse(
        string target
    ) => Reverse(target, "@dg_depth", false);

    private string Reverse(
        string target,
        string depth,
        bool excludeVisited
    )
    {
        var seen = excludeVisited
            ? $"""
            LEFT JOIN {_walk} AS seen ON seen.side = {Origins}
                AND seen.O0 = e.`{_mapping.Source}` AND seen.K0 = e.`{_mapping.Source}`
            """
            : string.Empty;

        return $"""
            INSERT INTO {target} (O0, K0, side, depth)
            SELECT DISTINCT e.`{_mapping.Source}`, e.`{_mapping.Source}`, {Origins}, {depth} + 1
            FROM {_walk} AS w STRAIGHT_JOIN {_edges} AS e FORCE INDEX ({_reverse})
                ON e.`{_mapping.EdgeScope}` = {_graph} AND e.`{_mapping.Target}` = w.K0
            {seen}
            WHERE w.side = {Origins} AND w.depth = {depth}{(excludeVisited ? " AND seen.side IS NULL" : string.Empty)}
            LOCK IN SHARE MODE
            """;
    }

    // WHY: The first wave starts both sides from separate origin rows. A positive
    // return to an origin must not be discarded as an already visited zero-hop pair.
    private string Expand(
        bool first
    )
    {
        var source = first
            ? $"w.side = {Origins}"
            : $"w.side <> {Origins} AND w.depth = dg_depth";

        var side = first
            ? "sides.side"
            : "w.side";

        var both = first
            ? $"CROSS JOIN (SELECT {Old} AS side UNION ALL SELECT {Current}) AS sides"
            : string.Empty;

        var initial = first
            ? source
            : $"w.side = {Old} AND w.depth = dg_depth";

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

    // WHY: Even multiple references to a materialized CTE over the temporary table
    // cause ER_CANT_REOPEN_TABLE. The two correlated seeks share one outer visit. The
    // initial side's single first-touch bit overrides the live row, whose bit is NULL.
    internal string Forward(
        string target,
        bool first
    )
    {
        var source = first
            ? $"w.side = {Origins}"
            : $"w.side IN ({Current}, {Old}) AND w.depth = @dg_depth";

        var side = first
            ? "sides.side"
            : "w.side";

        var both = first
            ? $"CROSS JOIN (SELECT {Old} AS side UNION ALL SELECT {Current}) AS sides"
            : string.Empty;

        return $"""
            INSERT INTO {target} (O0, K0, side, depth)
            WITH prior AS ({Prior})
            SELECT DISTINCT w.O0, step.K0, {side}, @dg_depth + 1
            FROM {_walk} AS w {both}
            JOIN LATERAL (
                SELECT facts.K0 FROM (
                    (SELECT e.`{_mapping.Target}` AS K0, NULL AS existed
                    FROM {_edges} AS e FORCE INDEX (PRIMARY)
                    WHERE e.`{_mapping.EdgeScope}` = {_graph} AND e.`{_mapping.Source}` = w.K0
                    LOCK IN SHARE MODE)
                    UNION ALL
                    SELECT p.t, p.existed FROM prior AS p WHERE p.s = w.K0 AND {side} = {Old}
                ) AS facts
                GROUP BY facts.K0 HAVING COALESCE(MAX(facts.existed), 1) = 1
            ) AS step ON TRUE
            WHERE {source}
            """;
    }
}
