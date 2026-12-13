namespace Doka.EntityFrameworkCore.Graph.Postgres;

internal sealed partial class PostgresGraphMutationDialect
{
    // WHY: EF projects the ordered mapped CLR values into a heterogeneous row, optionally prefixed by an ordinal.
    /// <inheritdoc />
    internal override async Task ProtectReadPageAsync(
        GraphRelationalSessionLease lease,
        GraphRelationalMutationTable table,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        if (rows.Count == 0)
        {
            return;
        }

        lease.Validate(lease.Execution, cancellationToken);
        var command = lease.CreateCommand(string.Empty, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        command.CommandText = ReadPageSql(command, table, properties, rows);
        var reader = await command
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);

        await using var readerDisposal = reader.ConfigureAwait(false);

        // WHY: An ordinal per input preserves duplicate probes. A count alone could accept a missing owner
        // compensated by an unexpected second match. Lock the whole bounded page before exposing any row.
        var expected = 0;

        while (await reader
            .ReadAsync(cancellationToken)
            .ConfigureAwait(false))
        {
            lease.Validate(lease.Execution, cancellationToken);

            if (reader.GetInt32(0) != expected++)
            {
                throw GraphRelationalAdjacencyState.Invalid("A protected page has an unexpected physical owner.");
            }
        }

        lease.Validate(lease.Execution, cancellationToken);

        if (expected != rows.Count)
        {
            throw GraphRelationalAdjacencyState.Invalid("A selected physical owner vanished before protection.");
        }
    }

    // WHY: The projected cells keep the individual EF property types, including converted key values.
    /// <summary>Locks the original table in input order using only its full physical primary locator.</summary>
    internal static string ReadPageSql(
        DbCommand command,
        GraphRelationalMutationTable table,
        IReadOnlyList<IProperty> properties,
        IReadOnlyList<object?[]> rows
    )
    {
        var fields = new int[table.Locator.Count];
        var comparisons = new string[fields.Length];

        for (var index = 0; index < fields.Length; index++)
        {
            var property = table.Locator[index];
            var slot = 0;

            while (slot < properties.Count
                && !ReferenceEquals(property, properties[slot]))
            {
                slot++;
            }

            if (slot == properties.Count)
            {
                throw GraphRelationalAdjacencyState.Invalid("The physical page omitted a primary locator component.");
            }

            fields[index] = slot;
            var column = (index + 2).ToString(CultureInfo.InvariantCulture);
            comparisons[index] = $$"""{{table.Column(property, "owner")}} = probe.column{{column}}""";
        }

        var values = new string[rows.Count];
        var tuple = new string[fields.Length + 1];

        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var row = rows[rowIndex];

            // WHY: A generated batch prepends its input attribution. Both projections end with the mapped fields.
            var offset = row.Length - properties.Count;
            tuple[0] = rowIndex.ToString(CultureInfo.InvariantCulture);

            for (var index = 0; index < fields.Length; index++)
            {
                tuple[index + 1] = table.Bind(
                    command,
                    table.Locator[index],
                    row[offset + fields[index]],
                    exactComparison: true);
            }

            values[rowIndex] = $$"""({{string.Join(", ", tuple)}})""";
        }

        return $$"""
            SELECT probe.column1
            FROM (VALUES {{string.Join(", ", values)}}) AS probe
            JOIN {{table.Address}} AS "owner" ON {{string.Join(" AND ", comparisons)}}
            ORDER BY probe.column1 FOR KEY SHARE OF "owner"
            """;
    }
}
