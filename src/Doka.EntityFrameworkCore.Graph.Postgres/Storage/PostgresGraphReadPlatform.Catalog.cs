namespace Doka.EntityFrameworkCore.Graph.Postgres;

internal sealed partial class PostgresGraphReadPlatform
{
    private sealed partial class Session
    {
        private HashSet<(string? Schema, string Table)>? _tables;

        /// <summary>Checks the actual resolved source relations inside the existing native read view.</summary>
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
                    SELECT c.relkind::text, c.relpersistence::text
                    FROM pg_catalog.pg_class AS c
                    WHERE c.oid = pg_catalog.to_regclass(@address)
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
                    || reader.GetString(0) is not ("r" or "p")
                    || reader.GetString(1) is not ("p" or "u"))
                {
                    throw UnsupportedTable();
                }

                if (await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw UnsupportedTable();
                }

                // WHY: to_regclass resolves the same quoted mapping and search path as the real EF source.
                // A session temporary shadow therefore cannot be mistaken for a permanent base relation.
                Validate(Lease.Execution, cancellationToken);
                _tables.Add((schema, table));
            }
        }

        private static string Quote(
            string identifier
        ) => $$"""
            "{{identifier.Replace("\"", "\"\"")}}"
            """;

        private static GraphQueryException UnsupportedTable() => new(
            GraphQueryFailureReason.UnsupportedCombination,
            "The actual PostgreSQL source must resolve to a permanent base or partitioned table.");
    }
}
