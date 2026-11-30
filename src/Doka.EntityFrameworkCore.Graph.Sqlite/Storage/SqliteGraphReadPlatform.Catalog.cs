namespace Doka.EntityFrameworkCore.Graph.Sqlite;

internal sealed partial class SqliteGraphReadPlatform
{
    private sealed partial class Session
    {
        private HashSet<string>? _tables;

        /// <summary>Checks actual SQLite table kind and rejects an unqualified temporary name shadow.</summary>
        private async ValueTask RequireTablesAsync(
            IReadOnlyList<IEntityType> consumedEntities,
            CancellationToken cancellationToken
        )
        {
            // WHY: Visit the indexed mapped-entity list while proving each physical relation once.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < consumedEntities.Count; index++)
            {
                var entity = consumedEntities[index];
                var table = entity.GetTableName()
                    ?? throw UnsupportedTable();

                _tables ??= new HashSet<string>(StringComparer.Ordinal);

                if (_tables.Contains(table))
                {
                    continue;
                }

                const string sql = """
                    SELECT schema, type FROM pragma_table_list
                    WHERE name = @name
                    AND schema IN ('main', 'temp')
                    """;

                var command = Lease.CreateCommand(sql, cancellationToken);
                await using var commandDisposal = command.ConfigureAwait(false);
                var parameter = command.CreateParameter();
                parameter.ParameterName = "name";
                parameter.Value = table;
                command.Parameters.Add(parameter);
                var reader = await command
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);

                await using var readerDisposal = reader.ConfigureAwait(false);

                var found = false;

                while (await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    if (found
                        || reader.GetString(0) != "main"
                        || reader.GetString(1) != "table")
                    {
                        throw UnsupportedTable();
                    }

                    found = true;
                }

                if (!found)
                {
                    throw UnsupportedTable();
                }

                // WHY: sqlite_schema alone labels virtual tables as tables. table_list supplies their
                // actual kind and exposes both the permanent object and an identically named temp shadow.
                Validate(Lease.Execution, cancellationToken);
                _tables.Add(table);
            }
        }

        private static GraphQueryException UnsupportedTable() => new(
            GraphQueryFailureReason.UnsupportedCombination,
            "The actual SQLite source must resolve to an ordinary main table without a temporary name shadow.");
    }
}
