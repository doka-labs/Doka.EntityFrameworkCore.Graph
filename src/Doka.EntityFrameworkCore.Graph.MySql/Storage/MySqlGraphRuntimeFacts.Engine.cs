namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphRuntimeFacts
{
    /// <summary>
    /// Checks only actually consumed host tables before a multistep answer relies on InnoDB isolation.
    /// </summary>
    internal Task EnsureTransactionalAsync(
        MySqlGraphSession session,
        IEnumerable<IEntityType> entities,
        CancellationToken cancellationToken
    ) => EnsureTransactionalAsync(new Access(session), entities, cancellationToken);

    /// <summary>Qualifies mutation-consumed tables through the same batch parser and operation-local cache.</summary>
    internal Task EnsureTransactionalAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        IEnumerable<IEntityType> entities,
        CancellationToken cancellationToken
    )
    {
        var access = new Access(lease, execution);
        access.Validate(cancellationToken);

        return EnsureTransactionalAsync(access, entities, cancellationToken);
    }

    private async Task EnsureTransactionalAsync(
        Access access,
        IEnumerable<IEntityType> entities,
        CancellationToken cancellationToken
    )
    {
        var requested = UnqualifiedTables(entities);

        if (requested is null)
        {
            return;
        }

        var text = access
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native provider has no text mapping for schema qualification.");

        // WHY: Qualification cost follows bounded table batches, rather than another round trip
        // for every source. The ordinal proves every requested table returned exactly once.
        for (var offset = 0; offset < requested.Count;)
        {
            var count = Math.Min(128, requested.Count - offset);
            var parameters = new MySqlGraphParameter[count * 2];
            var sql = EngineSql(requested, offset, count, text, parameters);

            var observed = 0;

            RelationalDataReader? reader = null;
            Exception? primary = null;

            try
            {
                var dispatched = await access
                    .ReadAsync(sql, parameters, cancellationToken)
                    .ConfigureAwait(false);

                reader = dispatched.Reader;
                var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

                while (await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter
                    // does not block; the async overload would only add a state machine per cell.
                    // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                    if (observed >= count
                        || data.GetInt32(0) != observed
                        || data.IsDBNull(1)
                        || !string.Equals(
                            data.GetString(1),
                            "InnoDB",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw UnqualifiedTable();
                    }

                    observed++;
                }

                if (observed != count)
                {
                    throw UnqualifiedTable();
                }

                access.Validate(cancellationToken);
            }
            catch (Exception failure)
            {
                primary = failure;
            }

            primary = await access
                .DisposeAsync(reader, primary)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(primary);
            access.Validate(cancellationToken);

            for (var index = 0; index < count; index++)
            {
                _transactionalTables.Add(requested[offset + index]);
            }

            offset += count;
        }
    }

    /// <summary>Collects distinct mapped tables whose transactional engine is not yet qualified.</summary>
    private List<(string? Schema, string Table)>? UnqualifiedTables(
        IEnumerable<IEntityType> entities
    )
    {
        List<(string? Schema, string Table)>? requested = null;
        HashSet<(string? Schema, string Table)>? distinct = null;

        foreach (var entity in entities)
        {
            foreach (var mapping in entity.GetTableMappings())
            {
                var table = mapping.Table;
                var address = (table.Schema ?? Database, table.Name);

                if (!_transactionalTables.Contains(address)
                    && (distinct ??= []).Add(address))
                {
                    (requested ??= []).Add(address);
                }
            }
        }

        return requested;
    }

    /// <summary>Renders one bounded engine inventory batch over the requested tables.</summary>
    private static string EngineSql(
        List<(string? Schema, string Table)> requested,
        int offset,
        int count,
        RelationalTypeMapping text,
        MySqlGraphParameter[] parameters
    )
    {
        var sql = new StringBuilder("SELECT requested.Ordinal, actual.ENGINE FROM (");
        for (var index = 0; index < count; index++)
        {
            var suffix = index.ToString(CultureInfo.InvariantCulture);
            var address = requested[offset + index];

            if (index != 0)
            {
                sql.Append(" UNION ALL ");
            }

            sql
                .Append("SELECT ")
                .Append(suffix)
                .Append(" AS Ordinal, @s")
                .Append(suffix)
                .Append(" AS RequestedSchema, @t")
                .Append(suffix)
                .Append(" AS RequestedTable");

            parameters[index * 2] = new MySqlGraphParameter("s" + suffix, text, address.Schema, true);
            parameters[index * 2 + 1] = new MySqlGraphParameter("t" + suffix, text, address.Table, false);
        }

        sql.Append(
            """
            ) AS requested LEFT JOIN information_schema.TABLES AS actual ON actual.TABLE_SCHEMA =
             COALESCE(requested.RequestedSchema, DATABASE()) AND actual.TABLE_NAME =
             requested.RequestedTable ORDER BY requested.Ordinal
            """);

        return sql.ToString();
    }

    private static GraphQueryException UnqualifiedTable() => new(
        GraphQueryFailureReason.IncompatibleReadView,
        "A consumed graph table has no qualified transactional InnoDB read view.");
}
