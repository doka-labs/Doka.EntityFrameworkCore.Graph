namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Qualifies the installed objects while the caller owns the physical metadata locks.</summary>
internal static class MySqlGraphJournalCatalog
{
    /// <summary>Rejects corrupt existing rows before any implicit-commit DDL can install a partial journal.</summary>
    internal static string InstallationCheck(
        MySqlGraphJournalDefinition mapping
    )
    {
        var qualification = Qualification(mapping, null);
        var dangling = $"""
            EXISTS (
                SELECT 1 FROM `{mapping.NodeTable}` AS n
                LEFT JOIN `{mapping.InstanceTable}` AS i ON i.`{mapping.InstanceKey}` = n.`{mapping.NodeScope}`
                WHERE i.`{mapping.InstanceKey}` IS NULL
            ) OR EXISTS (
                SELECT 1 FROM `{mapping.EdgeTable}` AS e
                LEFT JOIN `{mapping.NodeTable}` AS s ON s.`{mapping.NodeScope}` = e.`{mapping.EdgeScope}`
                    AND s.`{mapping.NodeKey}` = e.`{mapping.Source}`
                LEFT JOIN `{mapping.NodeTable}` AS t ON t.`{mapping.NodeScope}` = e.`{mapping.EdgeScope}`
                    AND t.`{mapping.NodeKey}` = e.`{mapping.Target}`
                WHERE s.`{mapping.NodeKey}` IS NULL OR t.`{mapping.NodeKey}` IS NULL
            )
            """;

        // WHY: MySQL has no anonymous compound blocks. A failed preflight deliberately
        // raises ER_SUBQUERY_NO_1_ROW (1242) before the first implicit-commit DDL statement.
        return mapping.IsMySql
            ? $"""
            SELECT IF(({qualification}) = 1 AND NOT ({dangling}), 1, (SELECT 1 UNION ALL SELECT 2))
            """
            : $"""
            BEGIN NOT ATOMIC
                IF ({qualification}) <> 1 THEN
                    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Graph journal requires a qualified schema';
                END IF;
                IF {dangling} THEN
                    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Graph journal requires intact graph references';
                END IF;
            END
            """;
    }

    /// <summary>Checks the host roles before deployment and the complete installation before every capture.</summary>
    internal static string Qualification(
        MySqlGraphJournalDefinition mapping,
        string? triggers
    )
    {
        var installed = triggers is not null;
        var tables = $"'{mapping.InstanceTable}', '{mapping.NodeTable}', '{mapping.EdgeTable}'";

        if (installed)
        {
            tables += ", 'doka_graph_capture', 'doka_graph_changes'";
        }

        var count = installed
            ? "5"
            : "4";

        var triggerProof = installed
            ? $"COUNT(*) = 9 AND SUM(ACTION_TIMING = 'AFTER' AND ({triggers})) = 9"
            : "COUNT(*) = 0";

        // WHY: BASE TABLE excludes system-versioned tables, which carry additional history semantics.
        return $"""
            SELECT IF(
                @@lower_case_table_names = 0 AND @@session.foreign_key_checks = 1 AND @@session.unique_checks = 1
                AND (SELECT COUNT(*) FROM information_schema.TABLES
                    WHERE TABLE_SCHEMA = DATABASE() AND BINARY TABLE_SCHEMA = BINARY DATABASE()
                    AND BINARY TABLE_NAME IN ({tables})
                    AND TABLE_TYPE = 'BASE TABLE' AND ENGINE = 'InnoDB') = {(installed ? "5" : "3")}
                AND (SELECT {triggerProof}
                    FROM information_schema.TRIGGERS
                    WHERE TRIGGER_SCHEMA = DATABASE() AND BINARY TRIGGER_SCHEMA = BINARY DATABASE()
                    AND BINARY EVENT_OBJECT_TABLE IN ({tables}))
                AND (SELECT COUNT(*) FROM information_schema.REFERENTIAL_CONSTRAINTS
                    WHERE CONSTRAINT_SCHEMA = DATABASE() AND BINARY CONSTRAINT_SCHEMA = BINARY DATABASE()
                    AND BINARY TABLE_NAME IN ({tables})) = {count}
                AND ({Keys(mapping, tables, installed ? "8" : "6")})
                AND ({Columns(mapping, tables, installed ? "15" : "6")})
                AND ({ForeignKeys(mapping, tables, count)})
            , 1, 0)
            """;
    }

    /// <summary>Returns the eligible native reverse index name, or null when none covers all coordinates.</summary>
    internal static string ReverseIndexSql(
        MySqlGraphJournalDefinition mapping
    ) => $"""
        SELECT MIN(INDEX_NAME) FROM (
            SELECT INDEX_NAME FROM information_schema.STATISTICS
            WHERE TABLE_SCHEMA = DATABASE() AND BINARY TABLE_SCHEMA = BINARY DATABASE()
                AND TABLE_NAME = '{mapping.EdgeTable}' AND BINARY TABLE_NAME = '{mapping.EdgeTable}'
                AND INDEX_TYPE = 'BTREE' AND {(mapping.IsMySql ? "IS_VISIBLE = 'YES'" : "IGNORED = 'NO'")}
                AND SUB_PART IS NULL
            GROUP BY INDEX_NAME
            HAVING SUM((SEQ_IN_INDEX = 1 AND BINARY COLUMN_NAME = '{mapping.EdgeScope}')
                OR (SEQ_IN_INDEX = 2 AND BINARY COLUMN_NAME = '{mapping.Target}')
                OR (SEQ_IN_INDEX = 3 AND BINARY COLUMN_NAME = '{mapping.Source}')) = 3
        ) AS dg_reverse
        """;

    /// <summary>Selects the best index that finds the edges at one endpoint, alone or within the graph key.</summary>
    internal static string EndpointIndexSql(
        MySqlGraphJournalDefinition mapping,
        string endpoint,
        string opposite
    ) => $"""
        SELECT INDEX_NAME FROM information_schema.STATISTICS
        WHERE TABLE_SCHEMA = DATABASE() AND BINARY TABLE_SCHEMA = BINARY DATABASE()
            AND TABLE_NAME = '{mapping.EdgeTable}' AND BINARY TABLE_NAME = '{mapping.EdgeTable}'
            AND INDEX_TYPE = 'BTREE' AND {(mapping.IsMySql ? "IS_VISIBLE = 'YES'" : "IGNORED = 'NO'")}
            AND SUB_PART IS NULL
        GROUP BY INDEX_NAME
        HAVING MAX(SEQ_IN_INDEX = 1 AND BINARY COLUMN_NAME = '{endpoint}') = 1
            OR (MAX(SEQ_IN_INDEX = 1 AND BINARY COLUMN_NAME = '{mapping.EdgeScope}') = 1
                AND MAX(SEQ_IN_INDEX = 2 AND BINARY COLUMN_NAME = '{endpoint}') = 1)
        ORDER BY INDEX_NAME = 'PRIMARY' DESC,
            MAX(SEQ_IN_INDEX <= 3 AND BINARY COLUMN_NAME = '{opposite}') DESC, INDEX_NAME
        LIMIT 1
        """;

    private static string Keys(
        MySqlGraphJournalDefinition m,
        string tables,
        string count
    )
    {
        var checks = new[]
        {
            Primary(m.InstanceTable, m.InstanceKey),
            Primary(m.NodeTable, m.NodeScope, m.NodeKey),
            Primary(m.EdgeTable, m.EdgeScope, m.Source, m.Target),
            Primary("doka_graph_capture", "owner_id"),
            Primary("doka_graph_changes", "id"),
        };

        // WHY: Requiring every ordinal also excludes hidden additional key components.
        return $"""
            SELECT COUNT(*) = {count} AND SUM({string.Join(" OR ", checks)}) = {count}
            FROM information_schema.KEY_COLUMN_USAGE
            WHERE TABLE_SCHEMA = DATABASE() AND BINARY TABLE_SCHEMA = BINARY DATABASE()
                AND BINARY TABLE_NAME IN ({tables}) AND CONSTRAINT_NAME = 'PRIMARY'
            """;

        static string Primary(
            string table,
            params string[] names
        )
        {
            var fields = names.Select((name, index)
                => FormattableString.Invariant($"(ORDINAL_POSITION = {index + 1} AND BINARY COLUMN_NAME = '{name}')"));

            return $"(BINARY TABLE_NAME = '{table}' AND ({string.Join(" OR ", fields)}))";
        }
    }

    private static string Columns(
        MySqlGraphJournalDefinition m,
        string tables,
        string count
    )
    {
        // WHY: Compare the private images with the current physical type and collation after
        // every schema change. A narrower column could collapse distinct touched addresses.
        return $"""
            SELECT COUNT(*) = {count}
                AND COUNT(DISTINCT CASE WHEN role = 'scope' THEN domain END) = 1
                AND COUNT(DISTINCT CASE WHEN role = 'node' THEN domain END) = 1
            FROM (
                SELECT CONCAT(COLUMN_TYPE, '/', COALESCE(COLLATION_NAME, '')) AS domain, CASE
                    WHEN BINARY TABLE_NAME = 'doka_graph_capture' AND COLUMN_NAME = 'inventory' THEN 'scope'
                    WHEN BINARY TABLE_NAME = 'doka_graph_changes'
                        AND COLUMN_NAME IN ('old_source', 'old_target', 'new_source', 'new_target')
                        AND IS_NULLABLE = 'YES' THEN 'node'
                    WHEN IS_NULLABLE <> 'NO' THEN NULL
                    WHEN BINARY TABLE_NAME IN ('doka_graph_capture', 'doka_graph_changes')
                        AND COLUMN_NAME = 'owner_id' AND COLUMN_TYPE LIKE 'bigint% unsigned' THEN 'owner'
                    WHEN BINARY TABLE_NAME = 'doka_graph_changes' AND COLUMN_NAME = 'id'
                        AND COLUMN_TYPE LIKE 'bigint% unsigned' AND EXTRA = 'auto_increment' THEN 'sequence'
                    WHEN BINARY TABLE_NAME = 'doka_graph_changes' AND COLUMN_NAME = 'kind'
                        AND COLUMN_TYPE = 'char(1)' AND CHARACTER_SET_NAME = 'ascii' THEN 'kind'
                    WHEN DATA_TYPE NOT IN ('varchar','char','tinyint','smallint','mediumint','int','bigint') THEN NULL
                    WHEN BINARY TABLE_NAME = '{m.InstanceTable}' AND BINARY COLUMN_NAME = '{m.InstanceKey}' THEN 'scope'
                    WHEN BINARY TABLE_NAME = '{m.NodeTable}' AND BINARY COLUMN_NAME = '{m.NodeScope}' THEN 'scope'
                    WHEN BINARY TABLE_NAME = '{m.EdgeTable}' AND BINARY COLUMN_NAME = '{m.EdgeScope}' THEN 'scope'
                    WHEN BINARY TABLE_NAME = '{m.NodeTable}' AND BINARY COLUMN_NAME = '{m.NodeKey}' THEN 'node'
                    WHEN BINARY TABLE_NAME = '{m.EdgeTable}' AND BINARY COLUMN_NAME IN ('{m.Source}', '{m.Target}')
                        THEN 'node'
                END AS role
                FROM information_schema.COLUMNS
                WHERE TABLE_SCHEMA = DATABASE() AND BINARY TABLE_SCHEMA = BINARY DATABASE()
                    AND BINARY TABLE_NAME IN ({tables})
                    AND {(m.IsMySql ? "GENERATION_EXPRESSION = ''" : "IS_GENERATED = 'NEVER'")}
            ) AS dg_columns WHERE role IS NOT NULL
            """;
    }

    private static string ForeignKeys(
        MySqlGraphJournalDefinition m,
        string tables,
        string count
    )
    {
        // WHY: Restrict both catalog inputs before the binary join. A binary expression alone can
        // force the server to enumerate foreign keys across unrelated databases.
        // Cascades bypass row triggers. Verify actual referential actions, not just EF metadata.
        return $"""
            SELECT COUNT(*) = {count} AND SUM(BINARY parent_schema = BINARY DATABASE()) = {count}
                AND COUNT(DISTINCT table_name, first_key, COALESCE(second_key, '')) = {count} AND SUM(
                (table_name = 'doka_graph_changes' AND parent = 'doka_graph_capture'
                    AND del = 'CASCADE' AND upd IN ('NO ACTION', 'RESTRICT')
                    AND arity = 1 AND first_key = 'owner_id' AND first_parent = 'owner_id')
                OR (del IN ('NO ACTION', 'RESTRICT') AND upd IN ('NO ACTION', 'RESTRICT') AND (
                    (parent = '{m.InstanceTable}' AND first_parent = '{m.InstanceKey}' AND arity = 1 AND (
                        (table_name = '{m.NodeTable}' AND first_key = '{m.NodeScope}')
                        OR (table_name = '{m.EdgeTable}' AND first_key = '{m.EdgeScope}')))
                    OR (table_name = '{m.EdgeTable}' AND parent = '{m.NodeTable}' AND arity = 2
                        AND first_key = '{m.EdgeScope}' AND first_parent = '{m.NodeScope}'
                        AND second_key IN ('{m.Source}', '{m.Target}') AND second_parent = '{m.NodeKey}')))
            ) = {count}
            FROM (
                SELECT BINARY k.TABLE_NAME AS table_name, BINARY k.REFERENCED_TABLE_NAME AS parent,
                    k.REFERENCED_TABLE_SCHEMA AS parent_schema,
                    r.DELETE_RULE AS del, r.UPDATE_RULE AS upd, COUNT(*) AS arity,
                    MAX(IF(k.ORDINAL_POSITION = 1, k.COLUMN_NAME, NULL)) AS first_key,
                    MAX(IF(k.ORDINAL_POSITION = 1, k.REFERENCED_COLUMN_NAME, NULL)) AS first_parent,
                    MAX(IF(k.ORDINAL_POSITION = 2, k.COLUMN_NAME, NULL)) AS second_key,
                    MAX(IF(k.ORDINAL_POSITION = 2, k.REFERENCED_COLUMN_NAME, NULL)) AS second_parent
                FROM information_schema.KEY_COLUMN_USAGE k JOIN information_schema.REFERENTIAL_CONSTRAINTS r
                    ON BINARY r.CONSTRAINT_SCHEMA = BINARY k.TABLE_SCHEMA
                    AND BINARY r.CONSTRAINT_NAME = BINARY k.CONSTRAINT_NAME
                    AND BINARY r.TABLE_NAME = BINARY k.TABLE_NAME
                WHERE k.TABLE_SCHEMA = DATABASE() AND BINARY k.TABLE_SCHEMA = BINARY DATABASE()
                    AND r.CONSTRAINT_SCHEMA = DATABASE() AND BINARY r.CONSTRAINT_SCHEMA = BINARY DATABASE()
                    AND BINARY k.TABLE_NAME IN ({tables})
                    AND k.REFERENCED_TABLE_SCHEMA IS NOT NULL
                GROUP BY k.TABLE_NAME, k.REFERENCED_TABLE_NAME, k.REFERENCED_TABLE_SCHEMA,
                    k.CONSTRAINT_NAME, r.DELETE_RULE, r.UPDATE_RULE
            ) AS dg_constraints
            """;
    }
}
