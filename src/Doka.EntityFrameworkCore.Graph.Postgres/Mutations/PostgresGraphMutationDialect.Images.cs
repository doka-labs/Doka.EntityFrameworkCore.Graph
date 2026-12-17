namespace Doka.EntityFrameworkCore.Graph.Postgres;

internal sealed partial class PostgresGraphMutationDialect
{
    // WHY: A trigger on any table can write an edge while the save changes that table. Rules, inherited rows and row
    // security can change or hide edges without a trigger. Hold the relation lock of the edge writes before the check.
    internal override string DerivedWriteCheckSql(
        DbCommand command,
        IReadOnlyList<GraphRelationalMutationTable> tables
    )
    {
        var names = BindNames(command, tables, static table => table.Address);

        return $$"""
            LOCK TABLE {{tables[^1].Address}} IN ROW EXCLUSIVE MODE;
            WITH dg_tables (id) AS (
                SELECT pg_catalog.to_regclass(name)::oid FROM (VALUES {{
                    string.Join(", ", names.Select(name => $"({name}::text)"))
                }}) AS dg_names (name))
            SELECT CASE WHEN NOT EXISTS (
                    SELECT 1 FROM pg_catalog.pg_trigger WHERE NOT tgisinternal AND tgenabled <> 'D')
                AND NOT EXISTS (
                    SELECT 1 FROM dg_tables AS t LEFT JOIN pg_catalog.pg_class AS c ON c.oid = t.id
                    WHERE c.oid IS NULL OR c.relkind <> 'r' OR c.relhassubclass OR c.relhasrules OR c.relrowsecurity)
                AND NOT EXISTS (
                    SELECT 1 FROM dg_tables AS t JOIN pg_catalog.pg_constraint AS f ON f.conrelid = t.id
                    WHERE f.contype = 'f' AND (f.confdeltype NOT IN ('a', 'r') OR f.confupdtype NOT IN ('a', 'r')))
                THEN 1 ELSE 0 END
            """;
    }

    // WHY: The native binary record codec preserves NULL, scalar bytes and type identity without
    // depending on collation, timezone or session-controlled floating-point text precision.
    internal override string ExactImageValueSql(
        string first,
        string second
    ) => $$"""(pg_catalog.record_send(ROW({{first}})) = pg_catalog.record_send(ROW({{second}})))""";
}
