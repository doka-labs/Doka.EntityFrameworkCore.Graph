namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Derives native journal storage, event bodies and their exact catalog fingerprints together.</summary>
internal sealed class MySqlGraphJournalSchema
{
    internal MySqlGraphJournalSchema(
        MySqlGraphJournalDefinition mapping,
        string? ownershipDigest = null
    )
    {
        // WHY: Create empty copies in the original comparison domain instead of parsing server
        // types. The outer join makes absent sides nullable even for non-null principal keys.
        const string owner = "FOREIGN KEY (owner_id) REFERENCES doka_graph_capture(owner_id) ON DELETE CASCADE";
        var inlineOwner = mapping.IsMySql
            ? string.Empty
            : $", {owner}";

        var index = $"KEY doka_graph_owner (owner_id, id){inlineOwner}";
        var comment = ownershipDigest switch
        {
            null => string.Empty,
            { Length: 64 } when ownershipDigest.All(char.IsAsciiHexDigit) => $" COMMENT='dg1:{ownershipDigest}'",
            _ => throw new ArgumentException("Expected a SHA-256 ownership digest.", nameof(ownershipDigest)),
        };

        List<string> install =
        [
            MySqlGraphJournalCatalog.InstallationCheck(mapping),
            $"""
            CREATE TABLE doka_graph_capture (
                owner_id BIGINT UNSIGNED NOT NULL PRIMARY KEY
            ) ENGINE=InnoDB{comment} AS SELECT 0 AS owner_id, `{mapping.InstanceKey}` AS inventory
            FROM `{mapping.InstanceTable}` WHERE 0
            """,
            $"CREATE TABLE doka_graph_changes{EventDeclaration(mapping, index, comment)}",
        ];

        if (mapping.IsMySql)
        {
            // WHY: MySQL forbids a foreign key in CREATE TABLE AS SELECT. Preserve the native
            // column domains and complete the cascade before installing the first trigger.
            install.Add($"ALTER TABLE doka_graph_changes ADD {owner}");
        }

        List<string> remove = [];
        List<string> checks = [];
        List<string>? names = ownershipDigest is null
            ? null
            : [];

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
        TriggerNames = names?.AsReadOnly();

        void Add(
            string kind,
            string operation,
            string table,
            string scope
        )
        {
            var name = $"doka_graph_{kind}_{operation}";
            names?.Add(name);
            var legacy = Body(mapping, kind, operation, scope, optimized: false);
            var current = Body(mapping, kind, operation, scope, optimized: true);
            var body = mapping.Legacy
                ? legacy
                : current;

            // WHY: Both revisions protect the same barrier. Existing databases remain eligible
            // while their host schedules the migration, but no other body is trusted.
            var fingerprints = ownershipDigest is null
                ? $"'{Fingerprint(legacy)}', '{Fingerprint(current)}'"
                : $"'{Fingerprint(body)}'";

            install.Add($"CREATE TRIGGER {name} AFTER {operation} ON `{table}` FOR EACH ROW {body}");
            remove.Add($"DROP TRIGGER {name}");
            checks.Add(
                $"""
                (BINARY TRIGGER_NAME = '{name}' AND BINARY EVENT_OBJECT_TABLE = '{table}'
                    AND EVENT_MANIPULATION = '{operation}' AND SHA2(ACTION_STATEMENT, 256) IN ({fingerprints}))
                """);
        }
    }

    internal IReadOnlyList<string> Install { get; }
    internal IReadOnlyList<string> Remove { get; }
    internal string TriggerProof { get; }
    internal IReadOnlyList<string>? TriggerNames { get; }

    /// <summary>Shares the durable column projection and isolates the event sequence on this session.</summary>
    internal static string TemporaryEvents(
        MySqlGraphJournalDefinition mapping,
        string marker
    ) => EventDeclaration(mapping, $"`{marker}` TINYINT NOT NULL DEFAULT 0");

    // WHY: The temporary role has one owner. Its primary key preserves first-touch order without
    // the shared owner index whose next-key locks survive both a read and a cascading delete.
    private static string EventDeclaration(
        MySqlGraphJournalDefinition mapping,
        string role,
        string comment = ""
    ) => $"""
         (
            id BIGINT UNSIGNED NOT NULL AUTO_INCREMENT PRIMARY KEY,
            owner_id BIGINT UNSIGNED NOT NULL,
            kind CHAR(1) CHARACTER SET ascii NOT NULL,
            {role}
        ) ENGINE=InnoDB{comment} AS SELECT
            0 AS owner_id, 'E' AS kind,
            n.`{mapping.NodeKey}` AS old_source, n.`{mapping.NodeKey}` AS old_target,
            n.`{mapping.NodeKey}` AS new_source, n.`{mapping.NodeKey}` AS new_target
        FROM (SELECT 1) AS seed LEFT JOIN `{mapping.NodeTable}` AS n ON 0 WHERE 0
        """;

    /// <summary>Requires the private operation column even when no events were recorded.</summary>
    internal static string DropTemporaryEvents(
        string marker
    ) => $"""
        DO (SELECT COUNT(`{marker}`) FROM doka_graph_changes WHERE 0);
        DROP TEMPORARY TABLE doka_graph_changes
        """;

    private static string Fingerprint(
        string body
    ) => Convert.ToHexStringLower(SHA256.HashData(Encoding.ASCII.GetBytes(body)));

    private static string Body(
        MySqlGraphJournalDefinition mapping,
        string kind,
        string operation,
        string scope,
        bool optimized
    )
    {
        var before = operation is not "INSERT";
        var after = operation is not "DELETE";
        var oldMatch = before
            ? $"c.inventory = OLD.`{scope}`"
            : "0";

        var newMatch = after
            ? $"c.inventory = NEW.`{scope}`"
            : "0";

        var insert = EventInsert(
            mapping,
            kind,
            before,
            after,
            optimized,
            oldMatch,
            newMatch);

        var registration = optimized
            ? " DECLARE dg_old_match INT; DECLARE dg_new_match INT;"
            : string.Empty;

        // WHY: Evaluate each side in the native collation. A move can leave or enter the
        // registered scope, and an unrelated write must contribute neither image.
        var matches = $"COUNT(IF({oldMatch}, 1, NULL)), COUNT(IF({newMatch}, 1, NULL))";
        var guard = LockGuard(
            mapping,
            kind,
            scope,
            optimized,
            matches,
            "NEW",
            after);

        if (optimized)
        {
            if (kind == "I")
            {
                guard = $"""
                    SELECT {matches} INTO dg_old_match, dg_new_match FROM doka_graph_capture AS c
                    WHERE c.owner_id = CONNECTION_ID() LOCK IN SHARE MODE;
                    """;
            }
            else if (before && after)
            {
                // WHY: Native equality includes the instance collation. A move requires both
                // anchors, but a payload-only update already holds the old anchor lock.
                guard = $"IF OLD.`{scope}` <> NEW.`{scope}` THEN {guard} END IF;";
            }
        }

        var body = $"""
            BEGIN DECLARE dg_locked INT;{registration}
            IF @@session.foreign_key_checks = 0 OR @@session.unique_checks = 0 THEN
            SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Graph journal requires key checks'; END IF;
            {LockGuard(mapping, kind, scope, optimized, matches, "OLD", before)} {guard}
            {insert} END
            """;

        // WHY: Migration indentation and OS line endings must not change the trigger fingerprint.
        return body.ReplaceLineEndings(" ");
    }

    /// <summary>Builds the statement that appends one event row with the old and new endpoint images.</summary>
    private static string EventInsert(
        MySqlGraphJournalDefinition mapping,
        string kind,
        bool before,
        bool after,
        bool optimized,
        string oldMatch,
        string newMatch
    )
    {
        // WHY: Instance keys and node keys need not share a storage type. Only edge and
        // node events have endpoint images. The registration already identifies the instance.
        var source = kind == "N"
            ? mapping.NodeKey
            : mapping.Source;

        const string append = """
            INSERT INTO doka_graph_changes (owner_id, kind, old_source, old_target, new_source, new_target)
            """;

        var oldImage = optimized
            ? "dg_old_match"
            : oldMatch;

        var newImage = optimized
            ? "dg_new_match"
            : newMatch;

        var coordinates = $"""
            {Coordinate("OLD", oldImage, source, before && kind != "I")},
            {Coordinate("OLD", oldImage, mapping.Target, before && kind == "E")},
            {Coordinate("NEW", newImage, source, after && kind != "I")},
            {Coordinate("NEW", newImage, mapping.Target, after && kind == "E")}
            """;

        // WHY: INSERT ... SELECT can hold the InnoDB AUTO_INC table lock while waiting for an
        // owner-index gap. Reuse the locked comparison results for one VALUES row so independent
        // writers do not queue behind a bulk allocation. Keep the original snapshot SQL exact.
        return optimized
            ? $"""
            IF dg_old_match OR dg_new_match THEN
            {append} VALUES (CONNECTION_ID(), '{kind}', {coordinates}); END IF;
            """
            : $"""
            {append}
            SELECT c.owner_id, '{kind}',
            {coordinates}
            FROM doka_graph_capture AS c WHERE c.owner_id = CONNECTION_ID() AND ({oldMatch} OR {newMatch});
            """;
    }

    private static string LockGuard(
        MySqlGraphJournalDefinition mapping,
        string kind,
        string scope,
        bool optimized,
        string matches,
        string side,
        bool present
    )
    {
        // WHY: Instance DML already owns its row. Other writers take a shared current
        // lock that conflicts with the journal group's exclusive instance barrier.
        if (!present
            || kind == "I")
        {
            return string.Empty;
        }

        // WHY: Join the owner by its unique connection key without filtering the anchor.
        // Every writer must take the same current lock, even without an active registration.
        var lookup = optimized
            ? $"""
            SELECT COUNT(*), {matches} INTO dg_locked, dg_old_match, dg_new_match
            FROM `{mapping.InstanceTable}` AS anchor
            LEFT JOIN doka_graph_capture AS c ON c.owner_id = CONNECTION_ID()
            """
            : $"SELECT COUNT(*) INTO dg_locked FROM `{mapping.InstanceTable}` AS anchor";

        return $"""
            {lookup}
            WHERE anchor.`{mapping.InstanceKey}` = {side}.`{scope}` LOCK IN SHARE MODE;
            IF dg_locked <> 1 THEN SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'Missing graph instance'; END IF;
            """;
    }

    private static string Coordinate(
        string side,
        string matches,
        string key,
        bool present
    ) => present
        ? $"CASE WHEN {matches} THEN {side}.`{key}` ELSE NULL END"
        : "NULL";
}
