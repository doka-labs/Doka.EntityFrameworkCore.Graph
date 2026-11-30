namespace Doka.EntityFrameworkCore.Graph.SqlServer;

internal sealed partial class SqlServerGraphWorkspaceDialect
{
    /// <inheritdoc />
    internal override async ValueTask RequireLookupIndexesAsync(
        GraphRelationalReadSession session,
        IEntityType row,
        CancellationToken cancellationToken
    )
    {
        session.Validate(session.Execution, cancellationToken);
        var sql = session.Context.GetService<ISqlGenerationHelper>();
        var table = sql.DelimitIdentifier(row.GetTableName()!, row.GetSchema());
        var command = session
            .Context
            .Database
            .GetDbConnection()
            .CreateCommand();

        await using var commandDisposal = command.ConfigureAwait(false);

        command.Transaction = session.Context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        SELECT i.name, ic.key_ordinal - 1, c.name, CONVERT(bit, CASE WHEN i.type = 2
        AND i.is_unique = 0
        AND i.is_disabled = 0
        AND i.is_hypothetical = 0
        AND i.has_filter = 0
        AND i.filter_definition IS NULL
        AND ic.is_descending_key = 0
        AND ic.is_included_column = 0
        AND c.is_computed = 0
        THEN 1
        ELSE 0 END)
        FROM sys.indexes i
        LEFT
        JOIN sys.index_columns ic
        ON ic.object_id = i.object_id
        AND ic.index_id = i.index_id
        LEFT
        JOIN sys.columns c
        ON c.object_id = ic.object_id
        AND c.column_id = ic.column_id
        WHERE i.object_id = OBJECT_ID(@table, 'U')
        AND i.is_primary_key = 0
        AND i.index_id > 0
        ORDER BY i.name, ic.key_ordinal
        """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "table";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        List<(string Name, int Ordinal, string Column, bool Qualified)> observed = [];
        var expectedParts = row
            .GetIndexes()
            .Sum(index => index.Properties.Count);

        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using (reader.ConfigureAwait(false))
        {
            while (await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                if (observed.Count >= expectedParts)
                {
                    throw GraphRelationalLookupInventory.Invalid();
                }

                // WHY: SQL Server ordinary indexes inherit their actual columns' collations;
                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                // computed replacements are excluded and coordinate qualification checks the columns.
                observed.Add(
                    (reader.GetString(0), reader.IsDBNull(1)
                            ? -1
                            : Convert.ToInt32(reader.GetValue(1), CultureInfo.InvariantCulture),
                        reader.IsDBNull(2)
                            ? string.Empty
                            : reader.GetString(2), reader.GetBoolean(3)));
            }
        }

        GraphRelationalLookupInventory.Require(row, observed);
        session.Validate(session.Execution, cancellationToken);
    }
}
