namespace Doka.EntityFrameworkCore.Graph.SqlServer;

internal sealed partial class SqlServerGraphMutationDialect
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

        // WHY: Existing SERIALIZABLE update/range protection was acquired before any effect marker.
        return ValueTask.CompletedTask;
    }

    internal override string ImageColumnType(
        GraphNativeValueFacts facts
    ) => OutputType(facts.ColumnType);

    internal override string ExactImageValueSql(
        string first,
        string second
    ) =>
        "(("
        + first
        + " IS NULL AND "
        + second
        + " IS NULL) OR ("
        + first
        + " IS NOT NULL AND "
        + second
        + " IS NOT NULL AND CONVERT(varbinary(max), "
        + first
        + ") = CONVERT(varbinary(max), "
        + second
        + ")))";
}
