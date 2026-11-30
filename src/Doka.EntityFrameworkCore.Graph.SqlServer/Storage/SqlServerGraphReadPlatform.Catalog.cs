namespace Doka.EntityFrameworkCore.Graph.SqlServer;

internal sealed partial class SqlServerGraphReadPlatform
{
    private sealed partial class Session
    {
        private HashSet<(string? Schema, string Table)>? _tables;

        /// <summary>Checks SQL Server sources without accepting synonyms or unqualified table engines.</summary>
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

                var schema = entity.GetSchema();
                _tables ??= [];

                if (_tables.Contains((schema, table)))
                {
                    continue;
                }

                var address = Quote(table);

                if (schema is not null)
                {
                    address = $$"""{{Quote(schema)}}.{{address}}""";
                }

                const string sql = """
                    SELECT t.is_memory_optimized, t.is_external
                    FROM sys.tables AS t
                    WHERE t.object_id = OBJECT_ID(@address, 'U')
                    """;

                var command = Lease.CreateCommand(sql, cancellationToken);
                await using var commandDisposal = command.ConfigureAwait(false);
                var parameter = command.CreateParameter();
                parameter.ParameterName = "address";
                parameter.Value = address;
                command.Parameters.Add(parameter);
                var reader = await command
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);

                await using var readerDisposal = reader.ConfigureAwait(false);

                if (!await reader
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false)
                    || reader.GetBoolean(0)
                    || reader.GetBoolean(1))
                {
                    throw UnsupportedTable();
                }

                if (await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw UnsupportedTable();
                }

                // WHY: Ordinary snapshot/serializable facts do not certify remote external tables or
                // memory-optimized access that needs an additional independently qualified native profile.
                Validate(Lease.Execution, cancellationToken);
                _tables.Add((schema, table));
            }
        }

        private static string Quote(
            string identifier
        ) => $$"""[{{identifier.Replace("]", "]]")}}]""";

        private static GraphQueryException UnsupportedTable() => new(
            GraphQueryFailureReason.UnsupportedCombination,
            "The actual SQL Server source must be a qualified ordinary local table.");
    }
}
