namespace Doka.EntityFrameworkCore.Graph.Postgres;

internal sealed partial class PostgresGraphMutationDialect
{
    // WHY: The native binary record codec preserves NULL, scalar bytes and type identity without
    // depending on collation, timezone or session-controlled floating-point text precision.
    internal override string ExactImageValueSql(
        string first,
        string second
    ) =>
        "(pg_catalog.record_send(ROW(" + first + ")) = pg_catalog.record_send(ROW(" + second + ")))";
}
