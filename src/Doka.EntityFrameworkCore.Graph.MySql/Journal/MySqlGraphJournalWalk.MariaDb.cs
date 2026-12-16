namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphJournalWalk
{
    // WHY: A pure insertion or deletion is monotone. A changed positive path must contain
    // s -> t. Its prefix to s and suffix from t can both avoid that edge, even for a cycle.
    // Subtract positive paths in the unchanged graph to exclude every alternative route.
    private string StarDifference => $"""
        SELECT s.`{_mapping.NodeKey}` AS O0, t.`{_mapping.NodeKey}` AS K0, dg_kind AS EffectKind
        FROM {_walk} AS origin
        CROSS JOIN {_walk} AS target
        LEFT JOIN {_walk} AS other ON other.side = 0 AND other.O0 = origin.O0 AND other.K0 = target.K0
        LEFT JOIN `{_mapping.NodeTable}` AS s
            ON s.`{_mapping.NodeScope}` = {_graph} AND s.`{_mapping.NodeKey}` = origin.O0
        LEFT JOIN `{_mapping.NodeTable}` AS t
            ON t.`{_mapping.NodeScope}` = {_graph} AND t.`{_mapping.NodeKey}` = target.K0
        WHERE origin.side = {Origins} AND target.side = 1 AND other.side IS NULL
        LOCK IN SHARE MODE
        """;

    // WHY: Count the actual event stream, including node changes. Only pure, one-direction
    // stars can bypass first-touch ranking. Primary-key uniqueness makes their events distinct.
    internal string ClassifyAndSeed => $"""
        BEGIN NOT ATOMIC
            DECLARE dg_count BIGINT;
            DECLARE dg_rows BIGINT;
            DECLARE dg_warnings BIGINT;
            DECLARE dg_kind INT;
            DECLARE dg_axis INT;
            SELECT COUNT(*),
                CASE WHEN COUNT(*) = 0 OR SUM(kind = 'E') <> COUNT(*) THEN 2
                    WHEN COUNT(old_source) = 0 AND COUNT(new_source) = COUNT(*) THEN {Current}
                    WHEN COUNT(new_source) = 0 AND COUNT(old_source) = COUNT(*) THEN {Old}
                    ELSE 2 END,
                CASE WHEN MIN(COALESCE(old_source, new_source)) = MAX(COALESCE(old_source, new_source)) THEN 1
                    WHEN MIN(COALESCE(old_target, new_target)) = MAX(COALESCE(old_target, new_target)) THEN 2
                    ELSE 0 END
            INTO dg_count, dg_kind, dg_axis FROM doka_graph_changes WHERE owner_id = CONNECTION_ID();
            IF @@warning_count <> 0 OR dg_kind IS NULL THEN
                SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Unknown Graph event shape';
            END IF;
            IF dg_kind = 2 OR dg_axis = 0 THEN
                SET dg_kind = 2, dg_axis = 0;
                {Seed};
            ELSE
                INSERT INTO {_walk} (O0, K0, side, depth)
                SELECT DISTINCT COALESCE(old_source, new_source), COALESCE(old_source, new_source), {Origins}, 0
                FROM doka_graph_changes WHERE owner_id = CONNECTION_ID();
            END IF;
            SET dg_rows = ROW_COUNT(), dg_warnings = @@warning_count;
            SELECT IF(dg_warnings = 0, dg_rows, -1), dg_count, dg_kind, dg_axis;
        END
        """;

    // WHY: Side 1 is the one reflexive suffix closure. Side 0 starts from the origin markers
    // without recording their zero-hop pairs, so a positive self-pair can still be emitted.
    private string Wave(
        MySqlGraphJournalSeed seed
    )
    {
        // WHY: The live graph already excludes deletions. For additions, the shared source
        // and depth-zero target markers describe the exact new edges of an outgoing star.
        // Incoming stars use the dual test against the depth-zero source and target markers.
        var exclusion = seed switch
        {
            { Direction: Old } => string.Empty,
            { Axis: 1 } => $"""
                LEFT JOIN {_walk} AS added ON added.side = 1 AND added.depth = 0
                    AND added.O0 = w.K0 AND added.K0 = e.`{_mapping.Target}`
                """,
            _ => $"""
                LEFT JOIN {_walk} AS root ON root.side = {Origins} AND root.depth = 0
                    AND root.O0 = w.K0 AND root.K0 = w.K0
                LEFT JOIN {_walk} AS added ON added.side = 1 AND added.depth = 0 AND root.side IS NOT NULL
                    AND added.O0 = e.`{_mapping.Target}` AND added.K0 = e.`{_mapping.Target}`
                """,
        };

        var predicate = seed.Direction == Old
            ? string.Empty
            : " AND added.side IS NULL";

        return $"""
            INSERT INTO {_walk} (O0, K0, side, depth)
            SELECT DISTINCT w.O0, e.`{_mapping.Target}`, IF(w.side = 1, 1, 0), dg_depth + 1
            FROM {_walk} AS w STRAIGHT_JOIN {_edges} AS e FORCE INDEX ({_forward})
                ON e.`{_mapping.EdgeScope}` = {_graph} AND e.`{_mapping.Source}` = w.K0
            {exclusion}
            LEFT JOIN {_walk} AS seen ON seen.side = IF(w.side = 1, 1, 0)
                AND seen.O0 = w.O0 AND seen.K0 = e.`{_mapping.Target}`
            WHERE ((w.side = {Origins} AND dg_depth = 0) OR (w.side IN (0, 1) AND w.depth = dg_depth))
                AND seen.side IS NULL{predicate}
            LOCK IN SHARE MODE
            """;
    }

    internal string Traverse(
        MySqlGraphJournalSeed seed,
        string? split,
        bool inline
    )
    {
        var body = seed.Axis == 0
            ? General(split)
            : Star(seed, split);

        var rows = inline
            ? InlineRows(split)
            : string.Empty;

        return $"""
            BEGIN NOT ATOMIC
                DECLARE dg_depth BIGINT DEFAULT 0;
                DECLARE dg_rows BIGINT DEFAULT 0;
                DECLARE dg_warnings BIGINT;
                DECLARE dg_kind INT DEFAULT {seed.Direction};
                REPEAT
                    {Predecessors};
                    {VerifyWave}
                UNTIL dg_rows = 0 END REPEAT;
                SET dg_depth = 0;
                {body}
                SELECT dg_rows, dg_kind;
                {rows}
            END
            """;
    }

    private string General(
        string? split
    ) => $"""
        {Expand(first: true)};
        {VerifyWave}
        WHILE dg_rows > 0 DO
            {Expand(first: false)};
            {VerifyWave}
        END WHILE;
        {Publish(Difference, split)};
        {VerifyWave}
        """;

    // WHY: A common source gives every prefix access to every changed target. With
    // a common target, each prefix need only reach one changed source. In either
    // orientation the changed pairs are the same Cartesian product minus alternatives.
    private string Star(
        MySqlGraphJournalSeed seed,
        string? split
    )
    {
        var hub = seed.Axis == 1
            ? "COALESCE(old_source, new_source)"
            : "COALESCE(old_target, new_target)";

        return $"""
            INSERT INTO {_walk} (O0, K0, side, depth)
            SELECT DISTINCT {hub}, COALESCE(old_target, new_target), 1, 0
            FROM doka_graph_changes WHERE owner_id = CONNECTION_ID();
            {VerifyWave}
            SET dg_depth = 0;
            REPEAT
                {Wave(seed)};
                {VerifyWave}
            UNTIL dg_rows = 0 END REPEAT;
            {Publish(StarDifference, split)};
            {VerifyWave}
            """;
    }

    private string Publish(
        string difference,
        string? split
    ) => split is null
        ? $"""
        INSERT INTO {_walk} (G0, O0, K0, side, depth)
        SELECT {_graph}, O0, K0, EffectKind + 3, ROW_NUMBER() OVER () FROM ({difference}) AS effects
        """
        : $"""
        INSERT INTO {split} (G0, O0, K0, EffectKind, `Sequence`)
        SELECT {_graph}, O0, K0, EffectKind, ROW_NUMBER() OVER () FROM ({difference}) AS effects
        """;

    private string InlineRows(
        string? split
    )
    {
        var rows = split is null
            ? $"SELECT O0, K0, side - 3 FROM {_walk} WHERE side IN (3, 4) ORDER BY depth"
            : $"SELECT O0, K0, EffectKind FROM {split} ORDER BY `Sequence`";

        return $"""
            IF dg_rows BETWEEN 1 AND {MySqlGraphPairProjection.InlineLimit} THEN
                {rows};
            END IF;
            """;
    }
}
