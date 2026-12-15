namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphNativeColumnFacts
{
    private static async ValueTask<Column[]> ReadCoreAsync(
        MySqlGraphNativeMetadataReader owner,
        IReadOnlyList<Address> addresses,
        CancellationToken cancellationToken,
        MySqlGraphMutationScope? finiteStorage = null
    )
    {
        // WHY: Only source reads carrying the original mutation owner can use its post-lock inventory.
        // Finite domains still require the independent, fresh catalog read below.
        var columns = finiteStorage
            ?.GetNativeTableFactsCache()
            .SourceColumns(addresses, cancellationToken);

        columns ??= await ReadCatalogAsync(owner, addresses, cancellationToken)
            .ConfigureAwait(false);

        var finite = FiniteIndexes(columns);

        if (finite is null)
        {
            return columns;
        }

        owner.RequireTransaction();
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        var tables = new HashSet<(string? Schema, string Table)>();

        // WHY: ReadCoreAsync walks finite in stored order, completing each native operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < finite.Count; index++)
        {
            var address = addresses[finite[index]];

            if (tables.Add((address.Schema, address.Table)))
            {
                await ProtectMetadataAsync(owner, address, facts.IsMariaDb, cancellationToken)
                    .ConfigureAwait(false);

                await MySqlGraphNativeTableFacts
                    .RequirePermanentTableAsync(
                        owner,
                        StoreObjectIdentifier.Table(address.Table, address.Schema),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        // WHY: The first catalog read discovers which tables need metadata protection. A
        // concurrent ALTER may have changed a finite count before that protection was obtained.
        columns = await ReadCatalogAsync(owner, addresses, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            for (var index = 0; index < columns.Length; index++)
            {
                var column = columns[index];

                if (!IsFinite(column))
                {
                    continue;
                }

                var address = addresses[index];

                if (!tables.Contains((address.Schema, address.Table)))
                {
                    throw Unsupported("A finite column appeared outside the protected metadata inventory.");
                }

                var observed = await ReadFiniteAsync(owner, address, column, finiteStorage, cancellationToken)
                    .ConfigureAwait(false);

                columns[index] = WithFiniteMembers(column, observed);
            }

            return columns;
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(ReleaseFiniteStorage(columns, primary));

            throw;
        }
    }

    /// <summary>Attaches the observed finite members; a failure releases their native storage.</summary>
    private static Column WithFiniteMembers(
        Column column,
        (string[] Members, NativeFiniteHex? NativeHex) observed
    )
    {
        try
        {
            return column with
            {
                FiniteMembers = Array.AsReadOnly(observed.Members),
                NativeFiniteMemberHex = observed.NativeHex,
            };
        }
        catch (Exception primary)
        {
            GraphReadCleanup.Throw(observed.NativeHex?.Release(primary) ?? primary);

            throw;
        }
    }

    private static async ValueTask<Column[]> ReadCatalogAsync(
        MySqlGraphNativeMetadataReader owner,
        IReadOnlyList<Address> addresses,
        CancellationToken cancellationToken
    )
    {
        owner.Validate(cancellationToken);
        var mapping = owner
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unsupported("Installed column qualification requires a mapped text parameter.");

        var columns = new Column?[addresses.Count];

        for (var offset = 0; offset < addresses.Count; offset += MaximumBatch)
        {
            var count = Math.Min(MaximumBatch, addresses.Count - offset);
            var (sql, parameters) = CatalogBatch(addresses, mapping, offset, count);

            RelationalDataReader? reader = null;
            Exception? failure = null;

            try
            {
                var dispatched = await owner
                    .ReadAsync(sql, parameters, cancellationToken)
                    .ConfigureAwait(false);

                reader = dispatched.Reader;
                var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

                while (await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    var position = data.GetInt32(0);

                    if (position < offset
                        || position >= offset + count
                        || columns[position] is not null)
                    {
                        throw Unsupported("Installed column qualification returned an ambiguous physical address.");
                    }

                    columns[position] = ReadColumn(data);
                }

                for (var position = offset; position < offset + count; position++)
                {
                    if (columns[position] is null)
                    {
                        throw Unsupported(
                            "An installed identity or source column is missing from the physical schema.");
                    }
                }

                owner.Validate(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }
            finally
            {
                // WHY: A failed read/validation and a failed actual disposal are independent
                // facts. An await-using finally would replace the originating exception.
                failure = await owner
                    .DisposeAsync(reader, failure)
                    .ConfigureAwait(false);
            }

            GraphReadCleanup.Throw(failure);

            owner.Validate(cancellationToken);
        }

        var result = new Column[columns.Length];

        for (var index = 0; index < result.Length; index++)
        {
            result[index] = columns[index]
                ?? throw Unsupported("An installed identity or source column is missing from the physical schema.");
        }

        return result;
    }

    private static List<int>? FiniteIndexes(
        Column[] columns
    )
    {
        List<int>? finite = null;

        for (var index = 0; index < columns.Length; index++)
        {
            if (IsFinite(columns[index]))
            {
                (finite ??= []).Add(index);
            }
        }

        return finite;
    }

    private static (string Sql, List<MySqlGraphParameter> Parameters) CatalogBatch(
        IReadOnlyList<Address> addresses,
        RelationalTypeMapping mapping,
        int offset,
        int count
    )
    {
        var parameters = new List<MySqlGraphParameter>(count * 3);
        var requests = new string[count];
        var first = addresses[offset];
        var singleTable = true;

        for (var index = 0; index < count; index++)
        {
            var position = offset + index;
            var suffix = position.ToString(CultureInfo.InvariantCulture);
            var address = addresses[position];
            singleTable &= address.Schema == first.Schema && address.Table == first.Table;
            parameters.Add(new MySqlGraphParameter("schema" + suffix, mapping, address.Schema, true));
            parameters.Add(new MySqlGraphParameter("table" + suffix, mapping, address.Table, false));
            parameters.Add(new MySqlGraphParameter("column" + suffix, mapping, address.ColumnName, false));
            requests[index] = $$"""
                SELECT {{suffix}} AS positionId, COALESCE(@schema{{suffix}}, DATABASE()) AS schemaName,
                 @table{{suffix}} AS tableName, @column{{suffix}} AS columnName
                """;
        }

        // WHY: MariaDB can restrict INFORMATION_SCHEMA to one physical table before the ordinal
        // join only when the schema and table are constants. Keep the join for exact correlation.
        var start = offset.ToString(CultureInfo.InvariantCulture);
        var restriction = singleTable
            ? $$"""WHERE c.TABLE_SCHEMA = COALESCE(@schema{{start}}, DATABASE()) AND c.TABLE_NAME = @table{{start}}"""
            : string.Empty;

        var sql = $$"""
            SELECT r.positionId, c.COLUMN_TYPE, c.DATA_TYPE, c.IS_NULLABLE, c.CHARACTER_SET_NAME,
             c.COLLATION_NAME, c.CHARACTER_MAXIMUM_LENGTH, c.NUMERIC_PRECISION, c.NUMERIC_SCALE,
             c.DATETIME_PRECISION FROM ({{string.Join(" UNION ALL ", requests)}}) AS r
             INNER JOIN information_schema.COLUMNS AS c ON c.TABLE_SCHEMA = r.schemaName AND c.TABLE_NAME
             = r.tableName AND c.COLUMN_NAME = r.columnName {{restriction}} ORDER BY r.positionId
            """;

        return (sql, parameters);
    }

    // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter
    // does not block; the async overload would only add a state machine per cell.
    // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
    internal static Column ReadColumn(
        DbDataReader data
    ) => new(
        data.GetString(1),
        data.GetString(2),
        data.GetString(3) == "YES",
        data.IsDBNull(4)
            ? null
            : data.GetString(4),
        data.IsDBNull(5)
            ? null
            : data.GetString(5),
        data.IsDBNull(6)
            ? null
            : Convert.ToInt64(data.GetValue(6), CultureInfo.InvariantCulture),
        data.IsDBNull(7)
            ? null
            : Convert.ToInt32(data.GetValue(7), CultureInfo.InvariantCulture),
        data.IsDBNull(8)
            ? null
            : Convert.ToInt32(data.GetValue(8), CultureInfo.InvariantCulture),
        data.IsDBNull(9)
            ? null
            : Convert.ToInt32(data.GetValue(9), CultureInfo.InvariantCulture));

    private static async Task ProtectMetadataAsync(
        MySqlGraphNativeMetadataReader owner,
        Address address,
        bool mariaDb,
        CancellationToken cancellationToken
    )
    {
        var helper = owner.Context.GetService<ISqlGenerationHelper>();
        var table = helper.DelimitIdentifier(address.Table, address.Schema);
        RelationalDataReader? reader = null;
        Exception? primary = null;

        try
        {
            // WHY: Bypassing the native query cache ensures the actual table is opened before
            // zero-limit optimization. Its retained MDL is not row participation or engine enlistment.
            var dispatched = await owner
                .ReadAsync(
                    $$"""
                    {{
                        (mariaDb
                            ? "SELECT SQL_NO_CACHE"
                            : "SELECT")
                    }} 1 FROM {{table}} LIMIT 0
                    """,
                    [],
                    cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

            if (data.FieldCount != 1
                || await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unsupported("The actual metadata guard returned an unexpected result shape.");
            }

            owner.Validate(cancellationToken);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await owner
            .DisposeAsync(reader, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        owner.Validate(cancellationToken);
    }
}
