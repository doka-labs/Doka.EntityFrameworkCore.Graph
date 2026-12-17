namespace Doka.EntityFrameworkCore.Graph.SqlServer;

internal sealed partial class SqlServerGraphMutationDialect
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

        // WHY: Existing SERIALIZABLE update/range protection was acquired before any effect marker.
        return Task.CompletedTask;
    }

    // WHY: A trigger on any table can write an edge while the save changes that table. An account without the
    // permission to view definitions does not see every trigger, so its catalog view is not a proof.
    internal override string DerivedWriteCheckSql(
        DbCommand command,
        IReadOnlyList<GraphRelationalMutationTable> tables
    )
    {
        var names = BindNames(command, tables, static table => table.Address);

        return $$"""
            SELECT CASE WHEN HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION') = 1
                AND NOT EXISTS (SELECT 1 FROM sys.triggers WHERE parent_class = 1 AND is_disabled = 0)
                AND NOT EXISTS (
                    SELECT 1 FROM (VALUES {{string.Join(", ", names.Select(name => $"({name})"))}}) AS n (name)
                    LEFT JOIN sys.foreign_keys AS f ON f.parent_object_id = OBJECT_ID(n.name, 'U')
                    WHERE OBJECT_ID(n.name, 'U') IS NULL
                        OR f.delete_referential_action <> 0 OR f.update_referential_action <> 0)
                THEN 1 ELSE 0 END
            """;
    }

    internal override string ImageColumnType(
        GraphNativeValueFacts facts
    ) => OutputType(facts.ColumnType);

    internal override string ExactImageValueSql(
        string first,
        string second
    ) => $$"""
        (({{first}} IS NULL AND {{second}} IS NULL)
        OR ({{first}} IS NOT NULL
        AND {{second}} IS NOT NULL
        AND CONVERT(varbinary(max), {{first}}) = CONVERT(varbinary(max), {{second}})))
        """;
}
