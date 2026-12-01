namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphRuntimeFacts
{
    /// <summary>Requires actual materialized Host columns before a bounded source SELECT can be repeated.</summary>
    internal async ValueTask<bool> HasMaterializedHostColumnsAsync(
        MySqlGraphSession session,
        IReadOnlyList<IEntityType> entities,
        CancellationToken cancellationToken
    )
    {
        if (RequestedTables(entities) is not { } requested)
        {
            return false;
        }

        var access = new Access(session);
        var text = session
            .Context
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(string))!;

        var qualified = true;

        for (var offset = 0; offset < requested.Count; offset += 128)
        {
            access.Validate(cancellationToken);
            var count = Math.Min(128, requested.Count - offset);
            var parameters = new MySqlGraphParameter[count * 2];
            var sql = InventorySql(requested, offset, count, text, parameters);

            RelationalDataReader? reader = null;
            Exception? failure = null;
            var observed = 0;

            try
            {
                var dispatched = await access
                    .ReadAsync(sql, parameters, cancellationToken)
                    .ConfigureAwait(false);

                reader = dispatched.Reader;
                var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

                if (data.FieldCount != 3)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "Native result-basis column qualification returned an unknown inventory shape.");
                }

                while (await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    access.Validate(cancellationToken);

                    if (observed >= count
                        || data.GetInt32(0) != observed)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.QualificationUndetermined,
                            "Native result-basis column qualification lost a requested table.");
                    }

                    // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter
                    // does not block; the async overload would only add a state machine per cell.
                    // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                    qualified &= data.GetInt64(1) > 0 && !data.IsDBNull(2) && data.GetInt32(2) == 0;
                    observed++;
                }

                if (observed != count)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "Native result-basis column qualification omitted a requested table.");
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await access
                .DisposeAsync(reader, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
        }

        access.Validate(cancellationToken);

        return qualified;
    }

    /// <summary>
    /// Collects the distinct physical tables of the entities; null when any entity is not table-mapped.
    /// </summary>
    private List<(string? Schema, string Table)>? RequestedTables(
        IReadOnlyList<IEntityType> entities
    )
    {
        List<(string? Schema, string Table)> requested = [];
        var distinct = new HashSet<(string? Schema, string Table)>();

        // WHY: HasMaterializedHostColumnsAsync keeps the existing first-match or first-failure exit while walking
        // entities.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < entities.Count; index++)
        {
            var entity = entities[index];

            if (entity
                .GetViewMappings()
                .Any())
            {
                return null;
            }

            var found = false;

            foreach (var mapping in entity.GetTableMappings())
            {
                found = true;
                var address = (mapping.Table.Schema ?? Database, mapping.Table.Name);

                if (distinct.Add(address))
                {
                    requested.Add(address);
                }
            }

            if (!found)
            {
                return null;
            }
        }

        return requested;
    }

    /// <summary>
    /// Renders one bounded inventory batch that counts stored and virtual columns per requested table.
    /// </summary>
    private static string InventorySql(
        List<(string? Schema, string Table)> requested,
        int offset,
        int count,
        RelationalTypeMapping text,
        MySqlGraphParameter[] parameters
    )
    {
        var sql = new StringBuilder(
            """
            SELECT requested.Ordinal,COUNT(actual.COLUMN_NAME),MAX(CASE WHEN actual.EXTRA LIKE
             '%VIRTUAL%' OR (COALESCE(actual.GENERATION_EXPRESSION,'') <> '' AND actual.EXTRA NOT LIKE
             '%STORED%' AND actual.EXTRA NOT LIKE '%PERSISTENT%') THEN 1 ELSE 0 END) FROM (
            """);

        for (var index = 0; index < count; index++)
        {
            if (index != 0)
            {
                sql.Append(" UNION ALL ");
            }

            var suffix = index.ToString(CultureInfo.InvariantCulture);
            var table = requested[offset + index];
            sql
                .Append("SELECT ")
                .Append(suffix)
                .Append(" AS Ordinal,@rs")
                .Append(suffix)
                .Append(" AS RequestedSchema,@rt")
                .Append(suffix)
                .Append(" AS RequestedTable");

            parameters[index * 2] = new MySqlGraphParameter("rs" + suffix, text, table.Schema, true);
            parameters[index * 2 + 1] = new MySqlGraphParameter("rt" + suffix, text, table.Table, false);
        }

        // WHY: The actual column inventory, not a ColumnExpression or model annotation, proves
        // stored values. MariaDB permits nondeterministic nonindexed VIRTUAL expressions.
        sql.Append(
            """
            ) AS requested LEFT JOIN information_schema.COLUMNS AS actual ON
             actual.TABLE_SCHEMA=COALESCE(requested.RequestedSchema,DATABASE()) AND
             actual.TABLE_NAME=requested.RequestedTable GROUP BY requested.Ordinal ORDER BY
             requested.Ordinal
            """);

        return sql.ToString();
    }
}
