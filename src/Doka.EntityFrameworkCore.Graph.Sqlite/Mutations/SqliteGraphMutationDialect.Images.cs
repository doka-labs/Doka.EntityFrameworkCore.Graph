namespace Doka.EntityFrameworkCore.Graph.Sqlite;

internal sealed partial class SqliteGraphMutationDialect
{
    internal override Task ProtectDatabaseImagesAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken,
        GraphRelationalNativeGraphDomains? domains = null
    )
    {
        lease.Validate(lease.Execution, cancellationToken);

        // WHY: Initial protection has already acquired SQLite's sole native writer before a marker.
        return Task.CompletedTask;
    }

    // WHY: A trigger on any table, including a TEMP trigger, can write an edge while the save changes that table. A
    // conflict clause of a constraint can replace a row without an error. Whitespace or comments can separate its
    // words, so the single keyword decides; a name that contains it only selects the full comparison. The writer
    // reservation keeps the main catalog unchanged for the rest of the transaction.
    internal override string DerivedWriteCheckSql(
        DbCommand command,
        IReadOnlyList<GraphRelationalMutationTable> tables
    )
    {
        var names = BindNames(command, tables, static table => table.Store.Name);

        return $$"""
            WITH dg_names (name) AS (VALUES {{string.Join(", ", names.Select(name => $"({name})"))}})
            SELECT NOT EXISTS (SELECT 1 FROM main.sqlite_schema WHERE type = 'trigger')
                AND NOT EXISTS (SELECT 1 FROM temp.sqlite_schema WHERE type = 'trigger')
                AND NOT EXISTS (
                    SELECT 1 FROM dg_names AS n
                    LEFT JOIN main.sqlite_schema AS s ON s.type = 'table' AND s.name = n.name COLLATE NOCASE
                    WHERE s.name IS NULL OR instr(upper(s.sql), 'CONFLICT') <> 0)
                AND NOT EXISTS (
                    SELECT 1 FROM temp.sqlite_schema AS s JOIN dg_names AS n ON s.name = n.name COLLATE NOCASE)
                AND NOT EXISTS (
                    SELECT 1 FROM dg_names AS n JOIN pragma_foreign_key_list(n.name, 'main') AS f
                    WHERE f.on_delete NOT IN ('NO ACTION', 'RESTRICT') OR f.on_update NOT IN ('NO ACTION', 'RESTRICT'))
            """;
    }

    internal override string ExactImageValueSql(
        string first,
        string second
    ) => $$"""
        (typeof({{first}}) = typeof({{second}})
        AND CASE WHEN typeof({{first}}) IN ('text', 'blob')
        THEN CAST({{first}} AS BLOB) IS CAST({{second}} AS BLOB)
        ELSE {{first}} IS {{second}} END)
        """;
}
