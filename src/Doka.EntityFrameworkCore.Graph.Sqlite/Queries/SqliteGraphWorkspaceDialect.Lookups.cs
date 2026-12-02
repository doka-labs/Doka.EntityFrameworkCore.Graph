namespace Doka.EntityFrameworkCore.Graph.Sqlite;

internal sealed partial class SqliteGraphWorkspaceDialect
{
    /// <inheritdoc />
    internal override async Task RequireLookupIndexesAsync(
        GraphRelationalReadSession session,
        IEntityType row,
        CancellationToken cancellationToken
    )
    {
        session.Validate(session.Execution, cancellationToken);
        var native = (SqliteConnection)session.Context.Database.GetDbConnection();
        var handle = native.Handle ?? throw GraphRelationalLookupInventory.Invalid();
        var table = row.GetTableName()!;

        RequireIndexable(session, row);

        var command = native.CreateCommand();
        await using var commandDisposal = command.ConfigureAwait(false);
        ConfigureCatalog(session, command, table);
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

                observed.Add(IndexPart(reader, handle, table));
            }
        }

        GraphRelationalLookupInventory.Require(row, observed);
        session.Validate(session.Execution, cancellationToken);
    }

    private void RequireIndexable(
        GraphRelationalReadSession session,
        IEntityType row
    )
    {
        // WHY: Qualify each declared index before comparing the provider's physical lookup inventory.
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
    }

    /// <summary>Binds the native index pragma read for the actual lookup table to the current transaction.</summary>
    private static void ConfigureCatalog(
        GraphRelationalReadSession session,
        SqliteCommand command,
        string table
    )
    {
        command.Transaction = session.Context.Database.CurrentTransaction?.GetDbTransaction()
            as SqliteTransaction;

        command.CommandText = """
        SELECT il.name, ix.seqno, ix.name, il."unique" = 0
        AND il.partial = 0
        AND ix."desc" = 0
        AND ix.cid >= 0, ix.coll
        FROM pragma_index_list(@table, 'main') il
        LEFT
        JOIN pragma_index_xinfo(il.name, 'main') ix
        ON ix."key" = 1
        WHERE il.origin <> 'pk'
        ORDER BY il.name, ix.seqno
        """;

        command.Parameters.AddWithValue("table", table);
    }

    /// <summary>Decodes one index key part and qualifies its collation against the actual column domain.</summary>
    private static (string Name, int Ordinal, string Column, bool Qualified) IndexPart(
        DbDataReader reader,
        sqlite3 handle,
        string table
    )
    {
        // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does not
        // block; the async overload would only add a state machine per cell.
        // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
        var column = reader.IsDBNull(2)
            ? string.Empty
            : reader.GetString(2);

        var qualified = !reader.IsDBNull(3) && reader.GetBoolean(3);

        // WHY: Reuse SQLite's native column-domain authority, as coordinate qualification
        // does. Index pragmas expose actual index collations; no CREATE SQL is parsed.
        var code = raw.sqlite3_table_column_metadata(
            handle,
            "main",
            table,
            column,
            out _,
            out var collation,
            out _,
            out _,
            out _);

        qualified &= code == raw.SQLITE_OK
            && !reader.IsDBNull(4)
            && SameAsciiIdentifier(collation, reader.GetString(4));

        return (reader.GetString(0), reader.IsDBNull(1)
            ? -1
            : reader.GetInt32(1), column, qualified);
    }

    private static bool SameAsciiIdentifier(
        string first,
        string second
    )
    {
        if (first.Length != second.Length)
        {
            return false;
        }

        for (var index = 0; index < first.Length; index++)
        {
            var left = first[index];
            var right = second[index];
            left = left is >= 'a' and <= 'z'
                ? (char)(left - ('a' - 'A'))
                : left;

            right = right is >= 'a' and <= 'z'
                ? (char)(right - ('a' - 'A'))
                : right;

            if (left != right)
            {
                return false;
            }
        }

        return true;
    }
}
