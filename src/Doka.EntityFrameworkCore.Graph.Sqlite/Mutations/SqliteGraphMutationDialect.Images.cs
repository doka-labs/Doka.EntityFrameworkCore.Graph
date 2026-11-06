namespace Doka.EntityFrameworkCore.Graph.Sqlite;

internal sealed partial class SqliteGraphMutationDialect
{
    internal override ValueTask ProtectDatabaseImagesAsync(
        GraphRelationalSessionLease lease,
        GraphModelDescriptor definition,
        object graphKey,
        CancellationToken cancellationToken,
        GraphRelationalNativeGraphDomains? domains = null
    )
    {
        lease.Validate(lease.Execution, cancellationToken);

        // WHY: Initial protection has already acquired SQLite's sole native writer before a marker.
        return ValueTask.CompletedTask;
    }

    internal override string ExactImageValueSql(
        string first,
        string second
    ) =>
        "(typeof("
        + first
        + ") = typeof("
        + second
        + ") AND CASE WHEN typeof("
        + first
        + ") IN ('text', 'blob') THEN CAST("
        + first
        + " AS BLOB) IS CAST("
        + second
        + " AS BLOB) ELSE "
        + first
        + " IS "
        + second
        + " END)";
}
