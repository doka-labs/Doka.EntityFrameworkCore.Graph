namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNativeTableFacts
{
    /// <summary>Identifies the six scalar coordinates eligible for a single locked catalog observation.</summary>
    private readonly record struct SourceLayout(
        string InstanceTable,
        string InstanceKey,
        string NodeTable,
        string NodeScope,
        string NodeKey,
        string EdgeTable,
        string EdgeScope,
        string Source,
        string Target
    )
    {
        internal static SourceLayout? Resolve(
            GraphModelDescriptor model,
            MySqlGraphJournalLease? journal
        )
        {
            if (journal?.Definition is { } mapping)
            {
                return new SourceLayout(
                    mapping.InstanceTable,
                    mapping.InstanceKey,
                    mapping.NodeTable,
                    mapping.NodeScope,
                    mapping.NodeKey,
                    mapping.EdgeTable,
                    mapping.EdgeScope,
                    mapping.Source,
                    mapping.Target);
            }

            if (!MySqlGraphJournalDefinition.Supports(model)
                || model.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Instance) is not { } instance
                || model.Sources.FirstOrDefault(source =>
                    source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode) is not { } node
                || model.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge) is not { } edge
                || !GraphRelationalFactLayout.Covers(node, edge)
                || Table(instance) is not { } instances
                || Table(node) is not { } nodes
                || Table(edge) is not { } edges
                || instances == nodes
                || instances == edges
                || nodes == edges
                || MySqlGraphJournalDefinition.Column(instance.GraphKey) is not { } id
                || MySqlGraphJournalDefinition.Column(node.GraphKey) is not { } nodeScope
                || MySqlGraphJournalDefinition.Column(node.Key) is not { } key
                || MySqlGraphJournalDefinition.Column(edge.GraphKey) is not { } edgeScope
                || MySqlGraphJournalDefinition.Column(edge.SourceKey) is not { } from
                || MySqlGraphJournalDefinition.Column(edge.TargetKey) is not { } to
                || nodeScope == key
                || edgeScope == from
                || edgeScope == to
                || from == to)
            {
                return null;
            }

            return new SourceLayout(
                instances,
                id,
                nodes,
                nodeScope,
                key,
                edges,
                edgeScope,
                from,
                to);
        }

        private static string? Table(
            GraphSourceDescriptor source
        ) => source.Metadata.GetSchema() is null && MySqlGraphIdentityFacts.IsPlainHostSource(source)
            ? source.Metadata.GetTableName()
            : null;

        internal MySqlGraphParameter[] Parameters(
            RelationalTypeMapping text
        ) =>
        [
            new("instanceTable", text, InstanceTable, false),
            new("nodeTable", text, NodeTable, false),
            new("edgeTable", text, EdgeTable, false),
            new("instanceKey", text, InstanceKey, false),
            new("nodeScope", text, NodeScope, false),
            new("nodeKey", text, NodeKey, false),
            new("edgeScope", text, EdgeScope, false),
            new("source", text, Source, false),
            new("target", text, Target, false),
        ];

        internal string Inventory(
            MySqlGraphRuntimeFacts facts,
            bool protectedSources,
            ISqlGenerationHelper helper
        )
        {
            var temporary = facts.Capabilities.HasTemporaryStatusColumn
                ? "TEMPORARY"
                : "NULL AS TEMPORARY";

            var visibility = facts.IsMariaDb
                ? "IGNORED"
                : "IS_VISIBLE";

            // WHY: Resolve all three tables before consuming catalog rows. Observe every matching
            // object, including shadows. Filtering by engine or kind could hide an ambiguous address.
            var sql = $$"""
                SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, {{temporary}}, ENGINE
                FROM information_schema.TABLES
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN (@instanceTable, @nodeTable, @edgeTable);
                SELECT INDEX_NAME,SEQ_IN_INDEX,COLUMN_NAME,SUB_PART,NON_UNIQUE,INDEX_TYPE,COLLATION,
                    {{visibility}}, TABLE_NAME FROM information_schema.STATISTICS
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN (@instanceTable, @nodeTable, @edgeTable)
                ORDER BY TABLE_NAME, INDEX_NAME, SEQ_IN_INDEX;
                SELECT TABLE_NAME, COLUMN_TYPE, DATA_TYPE, IS_NULLABLE, CHARACTER_SET_NAME, COLLATION_NAME,
                    CHARACTER_MAXIMUM_LENGTH, NUMERIC_PRECISION, NUMERIC_SCALE, DATETIME_PRECISION, COLUMN_NAME,
                    (SELECT cs.MAXLEN FROM information_schema.CHARACTER_SETS AS cs
                        WHERE cs.CHARACTER_SET_NAME = c.CHARACTER_SET_NAME) AS width_bytes
                FROM information_schema.COLUMNS AS c
                WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN (@instanceTable, @nodeTable, @edgeTable)
                    AND ((TABLE_NAME = @instanceTable AND COLUMN_NAME = @instanceKey)
                    OR (TABLE_NAME = @nodeTable AND COLUMN_NAME IN (@nodeScope, @nodeKey))
                    OR (TABLE_NAME = @edgeTable AND COLUMN_NAME IN (@edgeScope, @source, @target)))
                """;

            return protectedSources
                ? sql
                : Protect(sql, helper);
        }

        // WHY: Plain groups lack the journal admission locks. Resolve all three tables without
        // reading a row before inspecting their catalogs. The inventory never replaces the later
        // full range locks, current row reads or the initial and final protected edge relations.
        private string Protect(
            string inventory,
            ISqlGenerationHelper helper
        ) => $"""
            BEGIN NOT ATOMIC
                DECLARE dg_locked BIGINT;
                IF @@lower_case_table_names = 0 AND (SELECT COUNT(*) FROM information_schema.TABLES
                    WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME IN (@instanceTable, @nodeTable, @edgeTable)
                        AND ENGINE = 'InnoDB' AND TABLE_TYPE = 'BASE TABLE') = 3 THEN
                    SELECT COUNT(*) INTO dg_locked FROM {helper.DelimitIdentifier(InstanceTable)} i,
                        {helper.DelimitIdentifier(NodeTable)} n, {helper.DelimitIdentifier(EdgeTable)} e
                    WHERE 0 FOR UPDATE;
                    {inventory};
                ELSE
                    SELECT 0;
                END IF;
            END
            """;
    }
}
