namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Derives native journal storage, event bodies and their exact catalog fingerprints together.</summary>
internal sealed class MySqlGraphJournalSchema
{
    internal MySqlGraphJournalSchema(MySqlGraphJournalDefinition mapping)
    {
        // WHY: Create empty copies in the original comparison domain instead of parsing server
        // types. The outer join makes absent sides nullable even for non-null principal keys.
        List<string> install =
        [
            MySqlGraphJournalCatalog.InstallationCheck(mapping),
            $"""
            CREATE TABLE doka_graph_capture (
                owner_id BIGINT UNSIGNED NOT NULL PRIMARY KEY
            ) ENGINE=InnoDB AS SELECT 0 AS owner_id, `{mapping.InstanceKey}` AS inventory
            FROM `{mapping.InstanceTable}` WHERE 0
            """,
            $"""
            CREATE TABLE doka_graph_changes (
                id BIGINT UNSIGNED NOT NULL AUTO_INCREMENT PRIMARY KEY,
                owner_id BIGINT UNSIGNED NOT NULL,
                kind CHAR(1) CHARACTER SET ascii NOT NULL,
                KEY doka_graph_owner (owner_id, id),
                FOREIGN KEY (owner_id) REFERENCES doka_graph_capture(owner_id) ON DELETE CASCADE
            ) ENGINE=InnoDB AS SELECT
                0 AS owner_id, 'E' AS kind,
                n.`{mapping.NodeKey}` AS old_source, n.`{mapping.NodeKey}` AS old_target,
                n.`{mapping.NodeKey}` AS new_source, n.`{mapping.NodeKey}` AS new_target
            FROM (SELECT 1) AS seed LEFT JOIN `{mapping.NodeTable}` AS n ON 0 WHERE 0
            """,
        ];

        List<string> remove = [];
        List<string> checks = [];

        foreach (var operation in new[] { "INSERT", "UPDATE", "DELETE" })
        {
            Add("I", operation, mapping.InstanceTable, mapping.InstanceKey);
            Add("N", operation, mapping.NodeTable, mapping.NodeScope);
            Add("E", operation, mapping.EdgeTable, mapping.EdgeScope);
        }

        remove.Add("DROP TABLE doka_graph_changes");
        remove.Add("DROP TABLE doka_graph_capture");
        Install = install.AsReadOnly();
        Remove = remove.AsReadOnly();
        TriggerProof = string.Join(" OR ", checks);

        void Add(string kind, string operation, string table, string scope)
        {
            var name = $"doka_graph_{kind}_{operation}";
            var body = Body(mapping, kind, operation, scope);
            var fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(body)));
            install.Add($"CREATE TRIGGER {name} AFTER {operation} ON `{table}` FOR EACH ROW {body}");
            remove.Add($"DROP TRIGGER {name}");
            checks.Add($"""
                (BINARY TRIGGER_NAME = '{name}' AND BINARY EVENT_OBJECT_TABLE = '{table}'
                    AND EVENT_MANIPULATION = '{operation}' AND SHA2(ACTION_STATEMENT, 256) = '{fingerprint}')
                """);
        }
    }

    internal IReadOnlyList<string> Install { get; }
    internal IReadOnlyList<string> Remove { get; }
    internal string TriggerProof { get; }

    private static string Body(MySqlGraphJournalDefinition mapping, string kind, string operation, string scope)
    {
        var before = operation is not "INSERT";
        var after = operation is not "DELETE";
        var oldMatch = before ? $"c.inventory = OLD.`{scope}`" : "0";
        var newMatch = after ? $"c.inventory = NEW.`{scope}`" : "0";
        // WHY: Instance keys and node keys need not share a storage type. Only edge and
        // node events have endpoint images. The registration already identifies the instance.
        var source = kind == "N" ? mapping.NodeKey : mapping.Source;

        // WHY: Keep this a single line so migration indentation and OS line endings cannot
        // change the fingerprint. Updates crossing scopes contribute only their matching side.
        var body = $"""
            BEGIN DECLARE dg_locked INT;
            IF @@session.foreign_key_checks = 0 OR @@session.unique_checks = 0 THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Graph journal requires key checks'; END IF;
            {Guard("OLD", before)} {Guard("NEW", after)}
            INSERT INTO doka_graph_changes (owner_id, kind, old_source, old_target, new_source, new_target)
            SELECT c.owner_id, '{kind}',
            {Coordinate("OLD", oldMatch, source, before && kind != "I")},
            {Coordinate("OLD", oldMatch, mapping.Target, before && kind == "E")},
            {Coordinate("NEW", newMatch, source, after && kind != "I")},
            {Coordinate("NEW", newMatch, mapping.Target, after && kind == "E")}
            FROM doka_graph_capture AS c WHERE c.owner_id = CONNECTION_ID() AND ({oldMatch} OR {newMatch}); END
            """;

        return body.ReplaceLineEndings(" ");

        string Guard(string side, bool present)
        {
            // WHY: Instance DML already owns its row. Other writers take a shared current
            // lock that conflicts with the journal group's exclusive instance barrier.
            if (!present || kind == "I")
            {
                return string.Empty;
            }

            return $"""
                SELECT COUNT(*) INTO dg_locked FROM `{mapping.InstanceTable}` AS anchor
                WHERE anchor.`{mapping.InstanceKey}` = {side}.`{scope}` LOCK IN SHARE MODE;
                IF dg_locked <> 1 THEN SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Missing graph instance'; END IF;
                """;
        }

        static string Coordinate(string side, string matches, string key, bool present) => present
            ? $"CASE WHEN {matches} THEN {side}.`{key}` ELSE NULL END"
            : "NULL";
    }
}
