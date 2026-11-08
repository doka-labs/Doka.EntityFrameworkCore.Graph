namespace Doka.EntityFrameworkCore.Graph.Postgres;

internal sealed partial class PostgresGraphWorkspaceDialect
{
    /// <inheritdoc />
    internal override async ValueTask RequireLookupIndexesAsync(
        GraphRelationalReadSession session,
        IEntityType row,
        CancellationToken cancellationToken
    )
    {
        session.Validate(session.Execution, cancellationToken);

        // WHY: Keep fail-fast qualification of each declared index before physical catalog I/O begins.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var index in row.GetIndexes())
        {
            if (!CanIndexLookup(
                index
                    .Properties
                    .Select(property =>
                        GraphRelationalResultLookupLayout.Value(
                            property.GetRelationalTypeMapping(),
                            null,
                            property.GetMaxLength()))
                    .ToArray(),
                session))
            {
                throw GraphRelationalLookupInventory.Invalid();
            }
        }

        var sql = session.Context.GetService<ISqlGenerationHelper>();
        var table = sql.DelimitIdentifier(row.GetTableName()!, row.GetSchema());
        await using var command = session
            .Context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = session.Context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        SELECT i.relname::text, k.ordinality::integer - 1, a.attname::text, NOT ix.indisunique
        AND ix.indisvalid
        AND ix.indisready
        AND ix.indislive
        AND ix.indpred IS NULL
        AND ix.indexprs IS NULL
        AND am.amname = 'btree'
        AND ix.indnatts = ix.indnkeyatts
        AND k.ordinality <= ix.indnkeyatts
        AND ix.indoption[k.ordinality::integer - 1] = 0
        AND ix.indcollation[k.ordinality::integer - 1] = a.attcollation
        AND oc.opcdefault
        AND oc.opcnamespace = 'pg_catalog'::regnamespace
        FROM pg_catalog.pg_index ix
        JOIN pg_catalog.pg_class i
        ON i.oid = ix.indexrelid
        JOIN pg_catalog.pg_am am
        ON am.oid = i.relam
        LEFT
        JOIN LATERAL unnest(ix.indkey) WITH ORDINALITY k(attnum, ordinality)
        ON true
        LEFT
        JOIN pg_catalog.pg_attribute a
        ON a.attrelid = ix.indrelid
        AND a.attnum = k.attnum
        LEFT
        JOIN pg_catalog.pg_opclass oc
        ON oc.oid = ix.indclass[k.ordinality::integer - 1]
        WHERE ix.indrelid = pg_catalog.to_regclass(@table)
        AND NOT ix.indisprimary
        ORDER BY i.relname, k.ordinality
        """;

        var parameter = command.CreateParameter();
        parameter.ParameterName = "table";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        var observed = new List<(string Name, int Ordinal, string Column, bool Qualified)>();
        var expectedParts = row
            .GetIndexes()
            .Sum(index => index.Properties.Count);

        await using (var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            while (await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                if (observed.Count >= expectedParts)
                {
                    throw GraphRelationalLookupInventory.Invalid();
                }

                observed.Add(
                    (reader.GetString(0), reader.IsDBNull(1)
                            ? -1
                            : reader.GetInt32(1),
                        reader.IsDBNull(2)
                            ? string.Empty
                            : reader.GetString(2),
                        !reader.IsDBNull(3) && reader.GetBoolean(3)));
            }
        }

        GraphRelationalLookupInventory.Require(row, observed);
        session.Validate(session.Execution, cancellationToken);
    }
}
